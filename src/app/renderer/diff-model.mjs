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

// Change sets arrive in order. Each file is listed once, in its first position, showing its latest change set;
// every change set that touched it stays reachable as a revision, oldest first.
export function diffFiles(proposals) {
  const files = new Map();
  for (const proposal of proposals.values()) for (const file of proposal.files.values()) {
    const revision = { ...file, state: file.state ?? proposal.state, actor: proposal.actor, branch: proposal.branch, proposalId: proposal.id };
    const revisions = [...(files.get(file.path)?.revisions ?? []), revision];
    files.set(file.path, { ...revision, revisions });
  }
  return [...files.values()];
}

// The revision a link asks for. An approval link names its proposal and the journal position of its request: it shows
// the file exactly as that proposal recorded it before the request, even if the runtime later updated the same proposal.
// null means the record cited no proposal; a proposal with no matching patch before the request is reported, never substituted.
export function resolveRevision(files, path, proposalId, proposals, beforeSeq) {
  const file = files.find(item => item.path === path);
  if (proposalId === undefined) return file ? { file, revision: file.revisions.at(-1) } : { missing: 'file' };
  if (proposalId === null) return { missing: 'citation' };
  const revision = file?.revisions.find(item => item.proposalId === proposalId);
  if (!revision) return { missing: 'revision' };
  if (!Number.isSafeInteger(beforeSeq)) return { file, revision };
  const recorded = proposals?.get(proposalId)?.history?.get(path)?.filter(entry => entry.seq < beforeSeq).at(-1);
  if (!recorded) return { missing: 'revision' };
  // Identity (proposal, author, branch) from the proposal; content only from the recorded event, so a field that event
  // omitted (a counts-only update has no patch) never inherits a later update's value.
  const { proposalId: id, actor, branch } = revision;
  return { file, revision: { proposalId: id, actor, branch, path: recorded.path, added: recorded.added, removed: recorded.removed,
    patch: recorded.patch ?? null, state: recorded.state, seq: recorded.seq, asRecorded: recorded.seq !== revision.seq } };
}

// Width for the scrolling area, so virtual rows can scroll sideways without measuring each one.
export function longestLine(rows) {
  return rows.reduce((longest, row) => Math.max(longest, row.text.length), 0);
}

// The pending write approval that asks about this file, so the diff can offer Approve write and Reject right where the change is read.
// An approval that names a proposal matches only that proposal; one that names none matches by path.
export function writeApproval(rows, shown) {
  if (!shown) return undefined;
  if (shown.asRecorded) return undefined; // an earlier version of the file: the decision would not be about what is on screen
  return rows.find(row => row.pending && row.request?.kind === 'write' && row.request.files?.includes(shown.path)
    && (row.request.proposalId == null || row.request.proposalId === shown.proposalId));
}

// The layout the owner chose last time; anything else is unified.
export const readMode = text => text === 'split' ? 'split' : 'unified';

