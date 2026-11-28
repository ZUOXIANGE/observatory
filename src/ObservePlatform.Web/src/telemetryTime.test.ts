import { describe, expect, it } from "vitest";
import { parseTelemetryTime } from "./telemetryTime";

describe("parseTelemetryTime", () => {
  it("normalizes GreptimeDB millisecond values returned as strings", () => {
    expect(parseTelemetryTime("1795869344696")).toBe(1795869344696);
  });

  it("normalizes seconds, microseconds and nanoseconds", () => {
    expect(parseTelemetryTime("1795869344")).toBe(1795869344000);
    expect(parseTelemetryTime("1795869344696000")).toBe(1795869344696);
    expect(parseTelemetryTime("1795869344696000000")).toBe(1795869344696);
  });

  it("keeps ISO timestamps intact", () => {
    expect(parseTelemetryTime("2026-11-28T14:00:00Z")).toBe(
      Date.parse("2026-11-28T14:00:00Z")
    );
  });
});
