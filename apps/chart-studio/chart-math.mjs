const format = new Intl.NumberFormat("en-US", { maximumFractionDigits: 2 });

// Compare decimal strings without first losing precision through a binary float.
export function decimalKey(value) {
  const match = String(value).trim().match(/^([+-]?)(\d+)(?:\.(\d*))?(?:e([+-]?\d+))?$/i);
  if (!match) return null;
  let digits = (match[2] + (match[3] || "")).replace(/^0+/, "");
  if (!digits) return "0";
  let exponent = Number(match[4] || 0) - (match[3] || "").length;
  while (digits.endsWith("0")) { digits = digits.slice(0, -1); exponent++; }
  return (match[1] === "-" ? "-" : "") + digits + "e" + exponent;
}

export function displayValue(point) {
  const text = format.format(point.value);
  const rounded = decimalKey(point.exact) !== decimalKey(text.replaceAll(",", ""));
  return (rounded ? "≈ " : "") + text;
}

export function chartRange(points) {
  // Normalize before subtracting, so finite values near ±Double.MaxValue cannot overflow the span.
  let magnitude = 1, low = 0, high = 0;
  for (const point of points) magnitude = Math.max(magnitude, Math.abs(point.value));
  for (const point of points) { low = Math.min(low, point.value / magnitude); high = Math.max(high, point.value / magnitude); }
  return { magnitude, low, high, ticks: low === high ? [0] : Array.from({ length: 5 }, (_, i) => low + (high - low) * i / 4) };
}
