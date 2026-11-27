export function parsePatch(patch) {
  const lines = patch.split('\n');
  if (lines.at(-1) === '') lines.pop();
  let left = null, right = null, inHunk = false;
  return lines.map(raw => {
    const line = raw.endsWith('\r') ? raw.slice(0, -1) : raw;
    if (line.startsWith('@@')) {
      const match = /^@@ -(\d+)(?:,\d+)? \+(\d+)(?:,\d+)? @@/.exec(line);
      left = match ? Number(match[1]) : null;
      right = match ? Number(match[2]) : null;
      inHunk = true;
      return { kind: 'meta', text: line };
    }
    if (!inHunk && (line.startsWith('--- ') || line.startsWith('+++ '))) return { kind: 'meta', text: line };
    const kind = ({ '+': 'add', '-': 'del', ' ': 'context' })[line[0]];
    if (!kind) return { kind: 'meta', text: line };
    return { kind, text: line.slice(1), left: kind !== 'add' && left != null ? left++ : null,
      right: kind !== 'del' && right != null ? right++ : null };
  });
}

export function splitLines(rows) {
  const result = [];
  let removed = [], added = [];
  function flush() {
    for (let i = 0; i < Math.max(removed.length, added.length); i++) result.push({ before: removed[i], after: added[i] });
    removed = []; added = [];
  }
  for (const row of rows) {
    if (row.kind === 'del') { if (added.length) flush(); removed.push(row); }
    else if (row.kind === 'add') added.push(row);
    else { flush(); result.push(row.kind === 'meta' ? { meta: row } : { before: row, after: row }); }
  }
  flush();
  return result;
}
