const assert = require('node:assert/strict');

// Per-run views (v0.3: Crew, Changes, Plan, Trace): counts, Ctrl+Tab, the view kept per run, and deep links from the conversation.
// RD-05 removed split view; the conversation is always beside the open view, so Ctrl+\ does nothing.
module.exports = async function runTabsWalkthrough({ js, until, emit }) {
  const press = (key, { shift = false } = {}) => js(`(document.activeElement || document.body).dispatchEvent(new KeyboardEvent('keydown',
    { key: ${JSON.stringify(key)}, ctrlKey: true, shiftKey: ${shift}, bubbles: true, cancelable: true }))`);
  const selected = "document.querySelector('.run-frame-head [role=tab][aria-selected=true]').textContent";
  // The view's name is the tab that labels the panel, without its count.
  const view = "document.getElementById(document.querySelector('#Run-body').getAttribute('aria-labelledby'))?.textContent.match(/^[A-Za-z]+/)[0]";
  const at = new Date().toISOString();
  const event = (seq, type, payload, actor = { kind: 'agent', id: 'lead' }) => ({ seq, type, payload, actor, at, runId: 'second-run' });
  await until(`document.querySelector('.run-frame-title h1, .run-heading h1')?.textContent === 'Second independent run' && ${selected} === 'Crew'`);
  emit({ runId: 'second-run', events: [
    event(20, 'rolecrew.handoff.started', { handoffId: 'h1', fromAgent: 'lead', toAgent: 'analyst', task: 'Find every header read', inputs: [] }),
    event(21, 'rolecrew.workspace.diff_updated', { proposalId: 'p1', state: 'proposed', files: [
      { path: 'src/A.cs', added: 1, removed: 1, patch: '@@ -1 +1 @@\n-old\n+new' },
      { path: 'src/B.cs', added: 2, removed: 0, patch: '@@ -0,0 +1,2 @@\n+one\n+two' }] }),
    event(22, 'rolecrew.approval.requested', { approvalId: 'write-1', kind: 'write', agentId: 'lead', turnId: 't2', proposalId: 'p1',
      detail: 'Lead wants to write 2 files', files: ['src/B.cs'] })] });
  await until(`document.querySelector('#Run-diff')?.textContent === 'Changes2'`);

  await until(`[...document.querySelectorAll('.row-link')].some(b => b.textContent === 'Open in Inspector')`);
  await js(`[...document.querySelectorAll('.row-link')].find(b => b.textContent === 'Open in Inspector').click()`);
  await until(`${selected} === 'Trace'`);
  await until(`document.querySelectorAll('.span-list button').length === 3`);
  await until(`document.activeElement.dataset.spanId === 'handoff-span' && document.activeElement.getAttribute('aria-selected') === 'true' && document.activeElement.textContent.includes('Handoff')`);
  await js(`document.querySelector('#Run-thread').click()`);
  await until(`${selected} === 'Crew'`);
  await js(`document.querySelector('.approval-card [data-changes]').click()`);
  await until(`${selected} === 'Changes2' && document.querySelector('.diff-toolbar [role=status]')?.textContent.startsWith('src/B.cs')`);
  assert.equal(await js(`!!document.querySelector('.diff-review [aria-label="Close file changes"]')`), false, 'Diff is a tab, not an overlay');
  // Choosing a file from the list replaces the approval's link with that file's latest revision.
  await js(`document.querySelector('.diff-file').click()`);
  await until(`document.querySelector('.diff-toolbar [role=status]')?.textContent.startsWith('src/A.cs')`);

  await press('\\');
  assert.equal(await js(`!!document.querySelector('.split-toggle, .run-panes.split')`), false, 'Ctrl+\\ splits nothing');
  assert.equal(await js(`!!document.querySelector('.run-frame-conversation .thread-row')`), true, 'the conversation stays beside Changes');
  await press('Tab');
  await until(`${selected}?.startsWith('Plan') && ${view} === 'Plan'`);

  await js(`document.querySelector('[data-run-id="test-run"]').click()`);
  await until(`document.querySelector('.run-frame-title h1, .run-heading h1')?.textContent === 'Owner-entered test prompt' && ${selected} === 'Crew'`);
  assert.equal(await js(view), 'Crew', 'each run keeps its own view');
  await press('Tab');
  await until(`${selected} === 'Changes' && document.querySelector('.diff-review').textContent.includes('No file changes recorded')`);
  await press('Tab', { shift: true });
  await until(`${selected} === 'Crew'`);

  await js(`document.querySelector('[data-run-id="second-run"]').click()`);
  await until(`document.querySelector('.run-frame-title h1, .run-heading h1')?.textContent === 'Second independent run' && ${selected}?.startsWith('Plan')`);
  await until(`${view} === 'Plan'`);

};
