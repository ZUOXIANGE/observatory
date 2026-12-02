import { render, waitFor } from "@testing-library/react";
import { beforeAll, describe, expect, it } from "vitest";
import { MultiSeriesChart } from "./MultiSeriesChart";

class ResizeObserverMock {
  private readonly callback: ResizeObserverCallback;

  constructor(callback: ResizeObserverCallback) {
    this.callback = callback;
  }

  observe(target: Element) {
    this.callback(
      [
        {
          target,
          contentRect: { width: 800, height: 360 },
        } as ResizeObserverEntry,
      ],
      this as unknown as ResizeObserver,
    );
  }

  unobserve() {}

  disconnect() {}
}

beforeAll(() => {
  globalThis.ResizeObserver = ResizeObserverMock as unknown as typeof ResizeObserver;
  Object.defineProperty(HTMLElement.prototype, "clientWidth", {
    configurable: true,
    value: 800,
  });
  Object.defineProperty(HTMLElement.prototype, "clientHeight", {
    configurable: true,
    value: 360,
  });
  Object.defineProperty(HTMLElement.prototype, "getBoundingClientRect", {
    configurable: true,
    value: () => ({
      width: 800,
      height: 360,
      top: 0,
      left: 0,
      right: 800,
      bottom: 360,
      x: 0,
      y: 0,
      toJSON: () => ({}),
    }),
  });
});

describe("MultiSeriesChart", () => {
  it("renders a visible point for a single-value series", async () => {
    const { container } = render(
      <MultiSeriesChart
        title="Single value"
        series={[
          {
            name: "A",
            points: [{ timestamp: 1_795_880_000_000, label: "now", value: 42 }],
          },
        ]}
      />,
    );

    await waitFor(() => {
      expect(container.querySelectorAll("circle").length).toBeGreaterThan(0);
    });
  });
});
