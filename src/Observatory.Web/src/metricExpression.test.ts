import { describe, expect, it } from "vitest";
import { evaluateMetricFormula } from "./metricExpression";

const series = {
  A: {
    name: "A",
    points: [
      { timestamp: 1000, label: "t1", value: 10 },
      { timestamp: 2000, label: "t2", value: 20 }
    ]
  },
  B: {
    name: "B",
    points: [
      { timestamp: 1000, label: "t1", value: 2 },
      { timestamp: 2000, label: "t2", value: 5 }
    ]
  },
  C: {
    name: "C",
    points: [
      { timestamp: 1000, label: "t1", value: 4 },
      { timestamp: 2000, label: "t2", value: 10 }
    ]
  }
};

describe("evaluateMetricFormula", () => {
  it("applies arithmetic precedence and references", () => {
    const evaluation = evaluateMetricFormula("A / B + C - 1", series);

    expect(evaluation.error).toBeNull();
    expect(evaluation.references).toEqual(["A", "B", "C"]);
    expect(evaluation.result?.points.map((point) => point.value)).toEqual([8, 13]);
  });

  it("supports grouping and unary operators", () => {
    const evaluation = evaluateMetricFormula("-(A - B) * 2", series);

    expect(evaluation.result?.points.map((point) => point.value)).toEqual([-16, -30]);
  });

  it("drops points where a referenced series or divisor is missing", () => {
    const partial = {
      ...series,
      B: {
        name: "B",
        points: [{ timestamp: 1000, label: "t1", value: 0 }]
      }
    };
    const evaluation = evaluateMetricFormula("A / B", partial);

    expect(evaluation.result?.points).toEqual([]);
  });

  it("rejects references outside A-D", () => {
    const evaluation = evaluateMetricFormula("Z + 1", series);

    expect(evaluation.error).toContain("A-D");
    expect(evaluation.result).toBeNull();
  });
});
