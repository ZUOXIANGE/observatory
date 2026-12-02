import type { TraceSpan } from "../../shared/types";

export type TimingHotspot = {
  span: TraceSpan;
  selfMs: number;
  share: number;
};

export type TraceTiming = {
  spanCount: number;
  elapsedMs: number;
  summedSelfMs: number;
  overlapExcessMs: number;
  uncoveredMs: number;
  coveredMs: number;
  coveragePercent: number;
  peakConcurrency: number;
  hotspots: TimingHotspot[];
};

type Interval = {
  start: number;
  end: number;
};

type SpanEntry = {
  span: TraceSpan;
  start: number;
  end: number;
  selfIntervals: Interval[];
  selfMs: number;
};

const EMPTY: TraceTiming = {
  spanCount: 0,
  elapsedMs: 0,
  summedSelfMs: 0,
  overlapExcessMs: 0,
  uncoveredMs: 0,
  coveredMs: 0,
  coveragePercent: 0,
  peakConcurrency: 0,
  hotspots: [],
};

/**
 * 时间戳口径的耗时分解，不代表 CPU 占用或因果关键路径。
 * 自耗时 = Span 时长减去其直接子 Span 覆盖的并集，父子不重复计算；
 * 兄弟 Span 并行时会重复计入自耗时，重复量由 overlapExcessMs 单独体现。
 */
export function computeTraceTiming(spans: TraceSpan[]): TraceTiming {
  const entries = spans
    .map<SpanEntry>((span) => {
      const start = new Date(span.timestamp).getTime();
      const end = spanEnd(span, start);
      return {
        span,
        start,
        end,
        selfIntervals: [],
        selfMs: 0,
      };
    })
    .filter((entry) => Number.isFinite(entry.start) && Number.isFinite(entry.end));

  if (entries.length === 0) {
    return { ...EMPTY };
  }

  const entryById = new Map(entries.map((entry) => [entry.span.spanId, entry]));
  const childrenByParent = new Map<string, SpanEntry[]>();
  for (const entry of entries) {
    const parentId = entry.span.parentSpanId;
    if (!parentId || !entryById.has(parentId)) {
      continue;
    }
    const siblings = childrenByParent.get(parentId) ?? [];
    siblings.push(entry);
    childrenByParent.set(parentId, siblings);
  }

  let minStart = Number.POSITIVE_INFINITY;
  let maxEnd = Number.NEGATIVE_INFINITY;
  let summedSelfMs = 0;
  for (const entry of entries) {
    entry.selfIntervals = subtractChildren(
      entry.start,
      entry.end,
      childrenByParent.get(entry.span.spanId) ?? [],
    );
    entry.selfMs = entry.selfIntervals.reduce((total, piece) => total + piece.end - piece.start, 0);
    summedSelfMs += entry.selfMs;
    minStart = Math.min(minStart, entry.start);
    maxEnd = Math.max(maxEnd, entry.end);
  }

  const elapsedMs = Math.max(maxEnd - minStart, 0);
  const sweep = sweepIntervals(entries, minStart);
  const uncoveredMs = sweep.uncoveredMs;
  const coveredMs = Math.max(elapsedMs - uncoveredMs, 0);
  const hotspots = entries
    .filter((entry) => entry.selfMs > 0)
    .sort((left, right) => right.selfMs - left.selfMs)
    .slice(0, 5)
    .map((entry) => ({
      span: entry.span,
      selfMs: entry.selfMs,
      share: summedSelfMs > 0 ? entry.selfMs / summedSelfMs : 0,
    }));

  return {
    spanCount: entries.length,
    elapsedMs,
    summedSelfMs,
    overlapExcessMs: sweep.overlapExcessMs,
    uncoveredMs,
    coveredMs,
    coveragePercent: elapsedMs > 0 ? (coveredMs / elapsedMs) * 100 : 0,
    peakConcurrency: sweep.peakConcurrency,
    hotspots,
  };
}

function subtractChildren(start: number, end: number, children: SpanEntry[]): Interval[] {
  if (end <= start) {
    return [];
  }
  const clipped = children
    .map((child) => ({
      start: Math.max(child.start, start),
      end: Math.min(child.end, end),
    }))
    .filter((child) => child.end > child.start)
    .sort((left, right) => left.start - right.start);

  const pieces: Interval[] = [];
  let cursor = start;
  for (const child of clipped) {
    if (child.start > cursor) {
      pieces.push({ start: cursor, end: child.start });
    }
    if (child.end > cursor) {
      cursor = child.end;
    }
  }
  if (cursor < end) {
    pieces.push({ start: cursor, end });
  }
  return pieces;
}

function sweepIntervals(entries: SpanEntry[], minStart: number) {
  const events: Array<{ at: number; delta: 1 | -1 }> = [];
  for (const entry of entries) {
    for (const piece of entry.selfIntervals) {
      events.push({ at: piece.start, delta: 1 }, { at: piece.end, delta: -1 });
    }
  }
  events.sort((left, right) => left.at - right.at);

  let uncoveredMs = 0;
  let overlapExcessMs = 0;
  let peakConcurrency = 0;
  let active = 0;
  let previous = minStart;

  for (let index = 0; index < events.length;) {
    const at = events[index].at;
    if (at > previous) {
      const duration = at - previous;
      if (active === 0) {
        uncoveredMs += duration;
      } else if (active > 1) {
        overlapExcessMs += (active - 1) * duration;
      }
      peakConcurrency = Math.max(peakConcurrency, active);
      previous = at;
    }
    while (index < events.length && events[index].at === at) {
      active += events[index].delta;
      index += 1;
    }
  }

  return { uncoveredMs, overlapExcessMs, peakConcurrency };
}

function spanEnd(span: TraceSpan, start: number) {
  const end = new Date(span.timestampEnd).getTime();
  if (Number.isFinite(end) && end >= start) {
    return end;
  }
  const durationMs = Number.isFinite(span.durationNano) ? span.durationNano / 1_000_000 : 0;
  return start + Math.max(durationMs, 0);
}
