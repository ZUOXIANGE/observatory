export function createConcurrencyLimiter(limit: number) {
  if (!Number.isInteger(limit) || limit < 1) {
    throw new Error("并发上限必须是正整数。");
  }

  let active = 0;
  const waiters: Array<() => void> = [];

  return async function run<T>(task: () => Promise<T>): Promise<T> {
    if (active >= limit) {
      await new Promise<void>((resolve) => waiters.push(resolve));
    } else {
      active += 1;
    }

    try {
      return await task();
    } finally {
      const next = waiters.shift();
      if (next) {
        next();
      } else {
        active -= 1;
      }
    }
  };
}

export const runDashboardPanelQuery = createConcurrencyLimiter(4);
