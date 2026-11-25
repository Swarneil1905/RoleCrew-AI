import { test } from "node:test";
import assert from "node:assert/strict";
import { chartRange, displayValue, decimalKey } from "./chart-math.mjs";

test("decimal display marks rounding and binary precision loss, preserving the exact string", () => {
  assert.equal(displayValue({ value: -4.125, exact: "-4.125" }), "≈ -4.13");
  assert.equal(displayValue({ value: 12.34, exact: "12.340000" }), "12.34");
  assert.equal(displayValue({ value: 9007199254740992, exact: "9007199254740993" }), "≈ 9,007,199,254,740,992");
  assert.equal(decimalKey("1.23e3"), decimalKey("1230.0000"));
  assert.equal(displayValue({ value: 0, exact: "-0.000" }), "0");
  assert.equal(displayValue({ value: .000001, exact: ".000001" }).startsWith("≈"), true);
});

test("signed global range covers every page, not just the currently rendered slice", () => {
  const points = Array.from({ length: 1000 }, (_, i) => ({ value: i === 999 ? -1000000 : i }));
  const range = chartRange(points);
  assert.equal(range.magnitude, 1000000);
  assert.equal(range.low, -1);
  assert.equal(range.high, 998 / 1000000);
  assert.equal(range.ticks.length, 5);
});

test("zero series has one zero tick and extreme finite values do not overflow", () => {
  assert.deepEqual(chartRange([{ value: 0 }, { value: 0 }]).ticks, [0]);
  const range = chartRange([{ value: -Number.MAX_VALUE }, { value: Number.MAX_VALUE }]);
  assert.equal(range.low, -1); assert.equal(range.high, 1);
  assert.ok(range.ticks.every(Number.isFinite));
});
