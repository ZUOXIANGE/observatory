export type FormulaSeries = {
  name: string;
  points: Array<{
    timestamp: number;
    label: string;
    value: number;
  }>;
};

type FormulaNode =
  | { type: "number"; value: number }
  | { type: "reference"; name: string }
  | { type: "unary"; operator: "+" | "-"; operand: FormulaNode }
  | {
      type: "binary";
      operator: "+" | "-" | "*" | "/";
      left: FormulaNode;
      right: FormulaNode;
    };

type Token =
  | { type: "number"; value: number }
  | { type: "reference"; value: string }
  | { type: "operator"; value: string }
  | { type: "left" }
  | { type: "right" };

export function evaluateMetricFormula(
  formula: string,
  series: Record<string, FormulaSeries>
): { result: FormulaSeries | null; error: string | null; references: string[] } {
  if (!formula.trim()) {
    return { result: null, error: null, references: [] };
  }
  if (formula.length > 200) {
    return { result: null, error: "公式不能超过 200 个字符。", references: [] };
  }

  try {
    const tokens = tokenize(formula);
    const parser = new FormulaParser(tokens);
    const root = parser.parse();
    const references = [...new Set(collectReferences(root))].sort();
    if (!references.length) {
      return { result: null, error: "公式至少需要引用一个查询（A-D）。", references: [] };
    }
    const invalid = references.find((reference) => !/^[A-D]$/.test(reference));
    if (invalid) {
      return {
        result: null,
        error: `不支持查询标识 ${invalid}，请使用 A-D。`,
        references
      };
    }

    const missing = references.find((reference) => !series[reference]?.points.length);
    if (missing) {
      return {
        result: null,
        error: `查询 ${missing} 没有可用于公式的数据。`,
        references
      };
    }

    const maps = new Map<string, Map<number, number>>();
    const labels = new Map<number, string>();
    for (const reference of references) {
      const values = new Map<number, number>();
      for (const point of series[reference].points) {
        if (Number.isFinite(point.value)) {
          values.set(point.timestamp, point.value);
          labels.set(point.timestamp, point.label);
        }
      }
      maps.set(reference, values);
    }
    const timestamps = [
      ...new Set(
        [...maps.values()].flatMap((values) => [...values.keys()])
      )
    ].sort((left, right) => left - right);
    const points = timestamps
      .map((timestamp) => ({
        timestamp,
        label: labels.get(timestamp) ?? new Date(timestamp).toISOString(),
        value: evaluate(root, timestamp, maps)
      }))
      .filter((point) => Number.isFinite(point.value));

    return {
      result: { name: formula.trim(), points },
      error: null,
      references
    };
  } catch (exception) {
    return {
      result: null,
      error: exception instanceof Error ? exception.message : "公式解析失败。",
      references: []
    };
  }
}

export function evaluateMetricScalarFormula(
  formula: string,
  values: Record<string, number | null | undefined>
): { value: number | null; error: string | null; references: string[] } {
  if (!formula.trim()) {
    return { value: null, error: null, references: [] };
  }
  if (formula.length > 200) {
    return {
      value: null,
      error: "公式不能超过 200 个字符。",
      references: []
    };
  }

  try {
    const tokens = tokenize(formula);
    const parser = new FormulaParser(tokens);
    const root = parser.parse();
    const references = [...new Set(collectReferences(root))].sort();
    if (!references.length) {
      return {
        value: null,
        error: "公式至少需要引用一个查询（A-D）。",
        references: []
      };
    }
    const invalid = references.find((reference) => !/^[A-D]$/.test(reference));
    if (invalid) {
      return {
        value: null,
        error: `不支持查询标识 ${invalid}，请使用 A-D。`,
        references
      };
    }
    const missing = references.find(
      (reference) => !Number.isFinite(values[reference])
    );
    if (missing) {
      return {
        value: null,
        error: `查询 ${missing} 没有可用于公式的数据。`,
        references
      };
    }

    const maps = new Map<string, Map<number, number>>();
    for (const reference of references) {
      maps.set(reference, new Map([[0, Number(values[reference])]]));
    }
    const value = evaluate(root, 0, maps);
    return {
      value: Number.isFinite(value) ? value : null,
      error: Number.isFinite(value) ? null : "公式结果无效。",
      references
    };
  } catch (exception) {
    return {
      value: null,
      error: exception instanceof Error ? exception.message : "公式解析失败。",
      references: []
    };
  }
}

function tokenize(formula: string): Token[] {
  const tokens: Token[] = [];
  let index = 0;
  while (index < formula.length) {
    const character = formula[index];
    if (/\s/.test(character)) {
      index++;
      continue;
    }
    if (character === "(") {
      tokens.push({ type: "left" });
      index++;
      continue;
    }
    if (character === ")") {
      tokens.push({ type: "right" });
      index++;
      continue;
    }
    if ("+-*/".includes(character)) {
      tokens.push({ type: "operator", value: character });
      index++;
      continue;
    }
    const number = formula.slice(index).match(/^(?:\d+(?:\.\d*)?|\.\d+)/);
    if (number) {
      tokens.push({ type: "number", value: Number(number[0]) });
      index += number[0].length;
      continue;
    }
    const reference = formula.slice(index).match(/^[A-Za-z][A-Za-z0-9_]*/);
    if (reference) {
      tokens.push({ type: "reference", value: reference[0] });
      index += reference[0].length;
      continue;
    }
    throw new Error(`公式包含无法识别的字符：${character}`);
  }
  return tokens;
}

class FormulaParser {
  private index = 0;

  constructor(private readonly tokens: Token[]) {}

  parse() {
    const expression = this.parseExpression();
    if (this.index !== this.tokens.length) {
      throw new Error("公式末尾存在多余内容。");
    }
    return expression;
  }

  private parseExpression(): FormulaNode {
    let left = this.parseTerm();
    while (this.isOperator("+") || this.isOperator("-")) {
      const operator = (this.tokens[this.index++] as { value: string }).value as
        | "+"
        | "-";
      left = {
        type: "binary",
        operator,
        left,
        right: this.parseTerm()
      };
    }
    return left;
  }

  private parseTerm(): FormulaNode {
    let left = this.parseUnary();
    while (this.isOperator("*") || this.isOperator("/")) {
      const operator = (this.tokens[this.index++] as { value: string }).value as
        | "*"
        | "/";
      left = {
        type: "binary",
        operator,
        left,
        right: this.parseUnary()
      };
    }
    return left;
  }

  private parseUnary(): FormulaNode {
    if (this.isOperator("+") || this.isOperator("-")) {
      const operator = (this.tokens[this.index++] as { value: string }).value as
        | "+"
        | "-";
      return {
        type: "unary",
        operator,
        operand: this.parseUnary()
      };
    }
    return this.parsePrimary();
  }

  private parsePrimary(): FormulaNode {
    const token = this.tokens[this.index++];
    if (!token) {
      throw new Error("公式不完整。");
    }
    if (token.type === "number") {
      return { type: "number", value: token.value };
    }
    if (token.type === "reference") {
      if (!/^[A-Z]$/.test(token.value)) {
        throw new Error(`不支持查询标识 ${token.value}，请使用 A-D。`);
      }
      return { type: "reference", name: token.value };
    }
    if (token.type === "left") {
      const expression = this.parseExpression();
      const closing = this.tokens[this.index++];
      if (!closing || closing.type !== "right") {
        throw new Error("公式括号未闭合。");
      }
      return expression;
    }
    throw new Error("公式运算符位置无效。");
  }

  private isOperator(value: string) {
    const token = this.tokens[this.index];
    return token?.type === "operator" && token.value === value;
  }
}

function collectReferences(node: FormulaNode): string[] {
  if (node.type === "reference") {
    return [node.name];
  }
  if (node.type === "unary") {
    return collectReferences(node.operand);
  }
  if (node.type === "binary") {
    return [
      ...collectReferences(node.left),
      ...collectReferences(node.right)
    ];
  }
  return [];
}

function evaluate(
  node: FormulaNode,
  timestamp: number,
  series: Map<string, Map<number, number>>
): number {
  if (node.type === "number") {
    return node.value;
  }
  if (node.type === "reference") {
    return series.get(node.name)?.get(timestamp) ?? Number.NaN;
  }
  if (node.type === "unary") {
    const value: number = evaluate(node.operand, timestamp, series);
    return node.operator === "-" ? -value : value;
  }

  const left: number = evaluate(node.left, timestamp, series);
  const right: number = evaluate(node.right, timestamp, series);
  if (!Number.isFinite(left) || !Number.isFinite(right)) {
    return Number.NaN;
  }
  return node.operator === "+"
    ? left + right
    : node.operator === "-"
      ? left - right
      : node.operator === "*"
        ? left * right
        : right === 0
          ? Number.NaN
          : left / right;
}
