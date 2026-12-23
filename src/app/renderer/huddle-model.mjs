// Match HuddleReply in the engine. A single period or exclamation mark can be
// inside or outside the formatting. Never remove a sentence that mentions a marker.
function documentText(text, strategy) {
  const trimmed = text.trimEnd();
  const start = trimmed.lastIndexOf('\n') + 1;
  const formatting = ' \t*_`#>';
  let left = start, right = trimmed.length;
  while (left < right && formatting.includes(trimmed[left])) left++;
  while (right > left && formatting.includes(trimmed[right - 1])) right--;
  if (right > left && '.!'.includes(trimmed[right - 1])) {
    right--;
    while (right > left && formatting.includes(trimmed[right - 1])) right--;
  }
  const line = trimmed.slice(left, right);
  if (/^huddle complete$/i.test(line) ||
      (strategy === 'model-selected' && /^next speaker: [a-z0-9][a-z0-9-]{0,63}$/i.test(line)))
    return trimmed.slice(0, start).trimEnd();
  return text;
}

// The engine considers the whole turn, which can contain several messages.
// Only its last nonblank agent message can carry a marker. Preserve the raw rows for replay.
export function huddleRows({ rows, huddleStrategy, successfulTurns }) {
  const last = new Map();
  for (const row of rows) {
    if (row.kind === 'message' && row.actorKind === 'agent' && row.complete && successfulTurns.has(row.turnId) && row.text.trim())
      last.set(row.turnId, row);
  }
  const visible = [];
  for (const row of rows) {
    if (last.get(row.turnId) !== row) visible.push(row);
    else {
      const text = documentText(row.text, huddleStrategy);
      if (text) visible.push(text === row.text ? row : { ...row, text });
    }
  }
  return visible;
}
