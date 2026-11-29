const assert = require('node:assert/strict');

// Per-run sub-tabs: counts, split view, Ctrl+Tab and Ctrl+\, state kept per run, and deep links from thread rows.
module.exports = async function runTabsWalkthrough({ js, until, emit }) {
  const press = (key, { shift = false } = {}) => js(`(document.activeElement || document.body).dispatchEvent(new KeyboardEvent('keydown',
    { key: ${JSON.stringify(key)}, ctrlKey: true, shiftKey: ${shift}, bubbles: true, cancelable: true }))`);
  const selected = "document.querySelector('.run-subtabs [role=tab][aria-selected=true]').textContent";
  const panes = "[...document.querySelectorAll('.run-pane')].map(pane => pane.getAttribute('aria-label')).join(' + ')";
  const at = new Date().toISOString();
  const event = (seq, type, payload, actor = { kind: 'agent', id: 'lead' }) => ({ seq, type, payload, actor, at, runId: 'second-run' });
  await until(`document.querySelector('.run-heading h1')?.textContent === 'Second independent run' && ${selected} === 'Thread'`);
  emit({ runId: 'second-run', events: [
    event(20, 'rolecrew.handoff.started', { handoffId: 'h1', fromAgent: 'lead', toAgent: 'analyst', task: 'Find every header read', inputs: [] }),
    event(21, 'rolecrew.workspace.diff_updated', { proposalId: 'p1', state: 'proposed', files: [
      { path: 'src/A.cs', added: 1, removed: 1, patch: '@@ -1 +1 @@\n-old\n+new' },
      { path: 'src/B.cs', added: 2, removed: 0, patch: '@@ -0,0 +1,2 @@\n+one\n+two' }] }),
    event(22, 'rolecrew.approval.requested', { approvalId: 'write-1', kind: 'write', agentId: 'lead', turnId: 't2', proposalId: 'p1',
      detail: 'Lead wants to write 2 files', files: ['src/B.cs'] })] });
  await until(`document.querySelector('#Run-diff')?.textContent === 'Diff · 2 files'`);

  await until(`[...document.querySelectorAll('.row-link')].some(b => b.textContent === 'Open in Inspector')`);
  await js(`[...document.querySelectorAll('.row-link')].find(b => b.textContent === 'Open in Inspector').click()`);
  await until(`${selected} === 'Inspector'`);
  await until(`document.querySelectorAll('.span-list button').length === 3`);
  await until(`document.activeElement.dataset.spanId === 'handoff-span' && document.activeElement.getAttribute('aria-pressed') === 'true' && document.activeElement.textContent.startsWith('Handoff')`);
  assert.equal(await js(`document.querySelector('.split-toggle').disabled`), true, 'Inspector is always a full view');
  await js(`document.querySelector('#Run-thread').click()`);
  await until(`${selected} === 'Thread'`);
  await js(`document.querySelector('.approval-card [data-changes]').click()`);
  await until(`${selected} === 'Diff · 2 files' && document.querySelector('.diff-toolbar [role=status]')?.textContent.startsWith('src/B.cs')`);
  assert.equal(await js(`!!document.querySelector('.diff-review [aria-label="Close file changes"]')`), false, 'Diff is a tab, not an overlay');
  // Choosing a file from the list replaces the approval's link with that file's latest revision.
  await js(`document.querySelector('.diff-file').click()`);
  await until(`document.querySelector('.diff-toolbar [role=status]')?.textContent.startsWith('src/A.cs')`);

  await press('\\');
  await until(`${panes} === 'Thread + Diff'`);
  await press('Tab');
  await until(`${selected} === 'Ledger' && ${panes} === 'Thread + Ledger'`);

  await js(`document.querySelector('[data-run-id="test-run"]').click()`);
  await until(`document.querySelector('.run-heading h1')?.textContent === 'owner-entered test prompt' && ${selected} === 'Thread'`);
  assert.equal(await js(panes), 'Thread', 'Split is remembered per run');
  await press('Tab');
  await until(`${selected} === 'Diff' && document.querySelector('.diff-review').textContent.includes('No file changes recorded')`);
  await press('Tab', { shift: true });
  await until(`${selected} === 'Thread'`);

  await js(`document.querySelector('[data-run-id="second-run"]').click()`);
  await until(`document.querySelector('.run-heading h1')?.textContent === 'Second independent run' && ${selected} === 'Ledger'`);
  await until(`${panes} === 'Thread + Ledger'`);
  await press('\\');
  await until(`${panes} === 'Ledger'`);

};
