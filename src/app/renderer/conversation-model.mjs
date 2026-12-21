import { roleOf } from './crew/crew-model.mjs';

// The v0.3 Workbench conversation (RD-05 part 3). To you: the approvals still waiting for the owner.
export const conversationFilters = ['All', 'To you'];

// What the owner and the agents said, and the approvals. A turn's tool calls ride on that turn's last message.
// Speaker picks and state sentences are crew activity (Crew and Trace > Events), so they are left out. Handoffs stay
// until Crew activity lists them with their Inspector link (RD-05 part 4).
// A dispatch approval (the instruction a member is sent) is kept only while it waits; settled, it is crew activity.
// The core asks before each member's dispatch with kind every_step ("Send the instruction to ..."); writes and commands
// have their own kinds, even when they cite the turn's preview.
const isDispatch = request => request.kind === 'every_step';
export function conversationItems(history, filter) {
  const tools = new Map(history.rows.filter(row => row.kind === 'tools').map(row => [row.key.slice('tools:'.length), row]));
  const lastMessage = new Map(history.rows.filter(row => row.kind === 'message').map(row => [row.turnId, row]));
  const items = [];
  for (const row of history.rows) {
    if (row.approvalId) { if (row.pending || (row.request && !isDispatch(row.request))) items.push(row); }
    else if (row.kind === 'user' || row.kind === 'handoff') items.push(row);
    else if (row.kind === 'message') items.push(lastMessage.get(row.turnId) === row && tools.has(row.turnId) ? { ...row, tools: tools.get(row.turnId) } : row);
    else if (row.kind === 'tools' && !lastMessage.has(row.key.slice('tools:'.length))) items.push(row);
  }
  return filter === 'To you' ? items.filter(item => item.approvalId && item.pending) : items;
}

// A member's tile (AgentTile role) from its role as the crew editor reads it (QA-11): a writer is an author, and so on.
const tiles = { write: 'author', review: 'reviewer', critique: 'skeptic', analysis: 'analyst' };
export const memberRole = (member, agentId) => tiles[roleOf({ agent: agentId, instructions: member?.instructions })] || 'agent';

// "Read 2 files · ran 1 test": a turn's tool calls in words. Failures and calls still running are counted after.
// Names match without case, with the aliases other runtimes use (Codex and ACP agents name their own tools).
const toolWords = [
  [/^(read_file|read|view)$/, 'read', 'file', 'files'],
  [/^(list_files|list|ls|glob)$/, 'listed', 'folder', 'folders'],
  [/^(search|grep|find)$/, 'ran', 'search', 'searches'],
  [/^(propose_write|write|edit)$/, 'proposed', 'edit', 'edits'],
  [/test/, 'ran', 'test', 'tests']].map(([pattern, ...words]) => [name => pattern.test(name.toLowerCase()), ...words]);
export function toolSummary(row) {
  const calls = [...(row?.calls?.values() ?? [])];
  const parts = toolWords.map(([match, verb, one, many]) => {
    const count = calls.filter(call => match(String(call.name))).length;
    return count && `${verb} ${count} ${count === 1 ? one : many}`;
  }).filter(Boolean);
  const other = calls.filter(call => !toolWords.some(([match]) => match(String(call.name)))).length;
  if (other) parts.push(`used ${other} other ${other === 1 ? 'tool' : 'tools'}`);
  const failed = calls.filter(call => call.ok === false).length;
  if (failed) parts.push(failed + ' failed');
  if (calls.some(call => call.ok == null)) parts.push('running');
  const text = parts.join(' · ');
  return text.charAt(0).toUpperCase() + text.slice(1);
}
