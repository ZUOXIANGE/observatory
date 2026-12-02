import { describe, expect, it } from "vitest";
import { isJsonLike, prettyJsonText, tokenizeJson } from "./jsonHighlight";

describe("tokenizeJson", () => {
  it("classifies keys, strings, numbers, booleans and null", () => {
    const tokens = tokenizeJson('{"name": "checkout", "count": 12, "ok": true, "none": null}');
    const ofType = (type: string) =>
      tokens.filter((token) => token.type === type).map((token) => token.text);

    expect(ofType("key")).toEqual(['"name"', '"count"', '"ok"', '"none"']);
    expect(ofType("string")).toEqual(['"checkout"']);
    expect(ofType("number")).toEqual(["12"]);
    expect(ofType("boolean")).toEqual(["true"]);
    expect(ofType("null")).toEqual(["null"]);
  });

  it("keeps the original text intact", () => {
    const text = '{\n  "nested": ["a", {"b": 2}]\n}';
    expect(
      tokenizeJson(text)
        .map((token) => token.text)
        .join(""),
    ).toBe(text);
  });
});

describe("isJsonLike", () => {
  it("recognizes objects and serialized JSON strings", () => {
    expect(isJsonLike({ a: 1 })).toBe(true);
    expect(isJsonLike("[1,2,3]")).toBe(true);
    expect(isJsonLike('{"a":1}')).toBe(true);
    expect(isJsonLike("plain text")).toBe(false);
    expect(isJsonLike(null)).toBe(false);
    expect(isJsonLike(12)).toBe(false);
  });
});

describe("prettyJsonText", () => {
  it("pretty prints objects and JSON strings, and rejects plain text", () => {
    expect(prettyJsonText({ a: 1 })).toBe('{\n  "a": 1\n}');
    expect(prettyJsonText('{"a":1}')).toBe('{\n  "a": 1\n}');
    expect(prettyJsonText("plain text")).toBeNull();
  });
});
