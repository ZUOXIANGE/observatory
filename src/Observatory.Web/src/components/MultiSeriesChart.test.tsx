import { render } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { MultiSeriesChart } from "./MultiSeriesChart";

describe("MultiSeriesChart", () => {
  it("renders a visible point for a single-value series", () => {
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

    expect(container.querySelectorAll("circle")).toHaveLength(1);
  });
});
