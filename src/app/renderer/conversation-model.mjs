import { roleOf } from './crew/crew-model.mjs';

// The v0.3 Workbench conversation (RD-05 part 3). To you: what asks for the owner's answer.
export const conversationFilters = ['All', 'To you'];

// What the owner and the agents said, and the approvals. A turn's tool calls ride on that turn's last message.
// Speaker picks, state sentences and handoffs are crew activity (Crew and Trace > Events), so they are left out.
// A dispatch approval (the instruction a member is sent) is kept only while it waits; settled, it is crew activity.
export function conversationItems(history, filter) {
  const tools = new Map(history.rows.filter(row => row.kind === 'tools').map(row => [row.key.slice('tools:'.length), row]));
  const lastMessage = new Map(history.rows.filter(row => row.kind === 'message').map(row => [row.turnId, row]));
  const items = [];
  for (const row of history.rows) {
    if (row.approvalId) { if (row.pending || (row.request && !row.request.previewId)) items.push(row); }
    else if (row.kind === 'user') items.push(row);
    else if (row.kind === 'message') items.push(lastMessage.get(row.turnId) === row && tools.has(row.turnId) ? { ...row, tools: tools.get(row.turnId) } : row);
    else if (row.kind === 'tools' && !lastMessage.has(row.key.slice('tools:'.length))) items.push(row);
  }
  return filter === 'To you' ? items.filter(item => item.approvalId) : items;
}

// A member's tile (AgentTile role) from its role as the crew editor reads it (QA-11): a writer is an author, and so on.
const tiles = { write: 'author', review: 'reviewer', critique: 'skeptic', analysis: 'analyst' };
export const memberRole = (member, agentId) => tiles[roleOf({ agent: agentId, instructions: member?.instructions })] || 'agent';

// "Read 2 files · ran 1 test": a turn's tool calls in words. Failures and calls still running are counted after.
const toolWords = [
  [name => name === 'read_file', 'read', 'file', 'files'],
  [name => name === 'list_files', 'listed', 'folder', 'folders'],
  [name => name === 'search', 'ran', 'search', 'searches'],
  [name => name === 'propose_write', 'proposed', 'edit', 'edits'],
  [name => /test/i.test(name), 'ran', 'test', 'tests']];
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
