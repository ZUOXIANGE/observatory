import { describe, expect, it } from "vitest";
import { createConcurrencyLimiter } from "./queryConcurrency";

describe("createConcurrencyLimiter", () => {
  it("queues work above the configured concurrency limit", async () => {
    const run = createConcurrencyLimiter(2);
    const releases: Array<() => void> = [];
    let active = 0;
    let maximum = 0;

    const task = () =>
      new Promise<void>((resolve) => {
        active += 1;
        maximum = Math.max(maximum, active);
        releases.push(() => {
          active -= 1;
          resolve();
        });
      });

    const pending = Array.from({ length: 5 }, () => run(task));
    await Promise.resolve();

    expect(active).toBe(2);
    releases.shift()?.();
    await new Promise((resolve) => setTimeout(resolve, 0));
    expect(active).toBe(2);

    while (releases.length) {
      releases.shift()?.();
      await new Promise((resolve) => setTimeout(resolve, 0));
    }
    await Promise.all(pending);

    expect(maximum).toBe(2);
    expect(active).toBe(0);
  });

  it("releases a slot when a task fails", async () => {
    const run = createConcurrencyLimiter(1);

    await expect(run(async () => Promise.reject(new Error("failed")))).rejects.toThrow(
      "failed"
    );
    await expect(run(async () => "next")).resolves.toBe("next");
  });
});
