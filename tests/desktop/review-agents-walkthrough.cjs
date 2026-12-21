const assert = require('node:assert/strict');

// Review inbox and Agents destinations: activity order, cross-run approvals newest first through the thread's approval
// card, a live count badge, shared rejection drafts, patch-exact Show changes, and the agent library with its editor.
module.exports = async function reviewAgentsWalkthrough({ js, until, runs, faults, inbox, library, crewFiles, requests, emit, shot }) {
  // Agents left the rail in v0.3 (RD-04); it is one palette command away, as every section is.
  const command = async title => {
    await js(`document.querySelector('.rc-titlebar .rc-command').click()`);
    await until(`!!document.querySelector('dialog.command-palette[open] input')`);
    await js(`{ const input = document.querySelector('dialog.command-palette input');
      Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set.call(input, ${JSON.stringify(title)});
      input.dispatchEvent(new Event('input', { bubbles: true })); }`);
    await until(`[...document.querySelectorAll('.command-palette [role=option]')].some(o => o.textContent.startsWith(${JSON.stringify(title)}))`);
    await js(`[...document.querySelectorAll('.command-palette [role=option]')].find(o => o.textContent.startsWith(${JSON.stringify(title)})).click()`);
  };
  const go = section => section === 'agents' ? command('Go to Agents') : js(`document.querySelector('[data-section="${section}"]').click()`);
  const refresh = () => js(`window.dispatchEvent(new CustomEvent('rolecrew:command', { detail: { id: 'runs.refresh' } }))`);
  const heading = `document.querySelector('main h1')?.textContent`;
  const badge = `document.querySelector('[data-section="review"]').getAttribute('aria-label')`;
  const card = id => `document.querySelector('.review-list [data-approval-id="${id}"]')`;
  const fill = (selector, value) => js(`{ const el = ${selector};
    Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value').set.call(el, ${JSON.stringify(value)});
    el.dispatchEvent(new Event('input', { bubbles: true })); }`);

  // The v0.3 rail: Home, Runs, Review, Crews, Models, then Settings. Each reaches its own screen; Agents is a command.
  assert.deepEqual(await js(`[...document.querySelectorAll('.rc-rail [data-section]')].map(b => b.dataset.section + ':' + b.getAttribute('aria-label'))`),
    ['home:Home', 'runs:Runs', 'review:Review', 'crews:Crews', 'connections:Models', 'settings:Settings']);
  for (const [section, title] of [['review', 'Review'], ['crews', 'Crew setup'], ['agents', 'Agents'], ['connections', 'Models'], ['settings', 'Settings']]) {
    await go(section);
    await until(`${heading} === ${JSON.stringify(title)} && (${section === 'agents'} || document.querySelector('[data-section="${section}"]').getAttribute('aria-pressed') === 'true')`);
  }
  await go('runs');

  // Two runs wait for the owner; the newer request is listed first and the badge names the count.
  const second = runs.find(run => run.runId === 'second-run'), first = runs.find(run => run.runId === 'test-run');
  inbox.push({ approvalId: 'inbox-cmd', runId: 'test-run', kind: 'command', agentId: 'tester', detail: 'Run the test suite',
    rule: 'The runtime requires permission for this operation.', estUsd: null, files: [], previewId: 'preview-1', turnId: 't1',
    seq: 40, requestedAt: '2026-11-28T10:00:00Z' });
  inbox.push({ approvalId: 'inbox-write', runId: 'second-run', kind: 'write', agentId: 'lead', detail: 'Write src/Inbox.cs',
    rule: 'The runtime requires permission for this operation.', estUsd: '0.10', files: ['src/Inbox.cs'], previewId: 'preview-2',
    turnId: 't9', proposalId: 't9/p1', seq: 41, requestedAt: '2026-11-28T11:00:00Z' });
  Object.assign(first, { pendingApprovals: 1 }); Object.assign(second, { pendingApprovals: 1 });
  await refresh();
  await until(`${badge} === 'Review, 2 waiting'`);
  faults['second-run'] = { subscribe: 'fail' };
  await go('review');
  await until(`document.querySelectorAll('.review-list > li').length === 2`);
  assert.deepEqual(await js(`[...document.querySelectorAll('.review-list > li')].map(li => li.dataset.approvalId)`), ['inbox-write', 'inbox-cmd']);
  const detail = "document.querySelector('.review-detail')";
  assert.match(await js(`${card('inbox-write')}.textContent`), /Edit Inbox.cs.*Second independent run.*File edit/);
  assert.match(await js(`${detail}.textContent`), /lead.*Write src\/Inbox\.cs/);
  await until(`!!${detail}.querySelector('[role=alert]')`);
  assert.equal(await js(`${detail}.querySelector('[data-changes]').textContent`), 'src/Inbox.cs');
  assert.equal(await js(`${detail}.querySelector('[data-approve]').disabled`), true);
  delete faults['second-run'];
  await js(`${detail}.querySelector('[role=alert] button').click()`);
  await until(`${detail}.textContent.includes('Loading changes')`);
  assert.equal(await js(`${detail}.querySelector('[data-approve]').disabled`), true);
  emit({ runId: 'second-run', events: [{ seq: 41, type: 'rolecrew.approval.requested', at: '2026-11-28T11:00:00Z',
    actor: { kind: 'system' }, payload: inbox[1] }] });
  await until(`!!${detail}.querySelector('[data-approve]:enabled')`);
  await shot('review-inbox.png');

  // An unsent rejection follows the same request to the run's thread.
  await js(`${detail}.querySelector('[data-reject]').click()`);
  await until(`!!${detail}.querySelector('textarea')`);
  await fill(`${detail}.querySelector('textarea')`, 'Wait for the reviewer.');
  await js(`${detail}.querySelector('[data-open-run]').click()`);
  await until(`document.querySelector('.run-frame-title h1, .run-heading h1')?.textContent === 'Second independent run'`);
  await js(`document.querySelector('#Run-thread')?.click()`);
  emit({ runId: 'second-run', events: [{ seq: 41, type: 'rolecrew.approval.requested', at: '2026-11-28T11:00:00Z', actor: { kind: 'system' },
    payload: { approvalId: 'inbox-write', kind: 'write', agentId: 'lead', turnId: 't9', proposalId: 't9/p1', previewId: 'preview-2',
      detail: 'Write src/Inbox.cs', files: ['src/Inbox.cs'], estUsd: '0.10', rule: 'The runtime requires permission for this operation.' } }] });
  const threadCard = `document.querySelector('.thread-viewport .approval-card[aria-label="Write src/Inbox.cs"]')`;
  await until(`!!${threadCard}?.querySelector('textarea')`);
  assert.equal(await js(`${threadCard}.querySelector('textarea').value`), 'Wait for the reviewer.', 'the draft follows the approval');


  // Show changes from Review opens the run's Diff at the cited proposal.
  await go('review');
  await until(`!!${detail}?.querySelector('textarea')`);
  await js(`${detail}.querySelector('[data-changes]').click()`);
  await until(`document.querySelector('.run-frame-head [role=tab][aria-selected=true]')?.textContent.startsWith('Changes')
    && document.querySelector('.diff-main')?.textContent.includes('src/Inbox.cs')`);

  // Approving from Review sends the thread's decision, and the badge and list update.
  await go('review');
  await until(`!!${card('inbox-cmd')}`);
  await js(`${card('inbox-cmd')}.querySelector('button').click()`);
  await until(`${detail}?.textContent.includes('Run the test suite') && !!${detail}.querySelector('[data-approve]:enabled')`);
  await js(`${detail}.querySelector('[data-approve]').click()`);
  await until(`${badge} === 'Review, 1 waiting' && document.querySelectorAll('.review-list > li').length === 1`);
  assert.deepEqual(requests.filter(r => r.method === 'approvals.decide').at(-1).params, { approvalId: 'inbox-cmd', decision: 'approve' });
  // A new request elsewhere updates the badge live.
  inbox.push({ approvalId: 'inbox-late', runId: 'test-run', kind: 'write', agentId: 'tester', detail: 'Write notes.md', files: ['notes.md', 'src/Notes.cs'],
    rule: 'The runtime requires permission for this operation.', estUsd: null, previewId: 'preview-1', seq: 42, requestedAt: '2026-11-28T12:00:00Z' });
  first.pendingApprovals = 1;
  emit({ runId: 'test-run', events: [{ seq: 42, type: 'rolecrew.approval.requested', at: '2026-11-28T12:00:00Z', actor: { kind: 'system' },
    payload: inbox.at(-1) }] });
  await until(`${badge} === 'Review, 2 waiting' && document.querySelector('.review-list > li')?.dataset.approvalId === 'inbox-late'`);
  await js(`${card('inbox-late')}.querySelector('button').click()`);
  await until(`!!${detail}?.querySelector('[aria-expanded=false]')`);
  await js(`${detail}.querySelector('[aria-expanded=false]').click()`);
  await until(`!!${detail}.querySelector('[aria-expanded=true]')`);
  await js(`${detail}.querySelector('[data-reject]').click()`);
  await fill(`${detail}.querySelector('textarea')`, 'Keep the original.');
  await js(`${detail}.querySelector('form').requestSubmit()`);
  await until(`${badge} === 'Review, 1 waiting' && !${card('inbox-late')}`);
  assert.deepEqual(requests.filter(r => r.method === 'approvals.decide').at(-1).params,
    { approvalId: 'inbox-late', decision: 'reject', note: 'Keep the original.' });
  assert.equal(first.pendingApprovals, 0);
  inbox.splice(0);
  second.pendingApprovals = 0;
  inbox.push({ runId: 'test-run', approvalId: 'question', kind: 'ask_human', detail: 'Which month?' });
  first.pendingApprovals = 1;
  await refresh();
  await until(`!!${card('question')} && ${detail}?.textContent.includes('Your answer')`);
  await fill(`${detail}.querySelector('textarea')`, 'March');
  await js(`${detail}.querySelector('form').requestSubmit()`);
  await until(`${badge} === 'Review'`);
  assert.equal(requests.filter(r => r.method === 'approvals.decide').at(-1).params.note, 'March');
  await refresh();
  await until(`${badge} === 'Review' && !!document.querySelector('.review-inbox')?.textContent.includes('Nothing is waiting for you')`);

  inbox.push({ runId: 'test-run', approvalId: 'preview-1', kind: 'every_step', previewId: 'preview-1',
    detail: 'Send the instruction to local', savableRuleId: 'private-rule-key' });
  first.pendingApprovals = 1;
  await refresh();
  await until(`!!${detail}?.querySelector('[role=switch]')`);
  await js(`${detail}.querySelector('[role=switch]').click()`);
  assert.doesNotMatch(await js(`${detail}.textContent`), /private-rule-key/);
  assert.match(await js(`${detail}.textContent`), /prices and limits must match/);
  await js(`${detail}.querySelector('[data-approve]').click()`);
  await until(`${badge} === 'Review' && !${card('preview-1')}`);
  assert.deepEqual(requests.filter(r => r.method === 'approvals.decide').at(-1).params,
    { approvalId: 'preview-1', decision: 'approve', consentScope: 'exact-test-consent', alwaysAllowRuleId: 'private-rule-key' });

  // Agents: scope, provider, model, kind, runtime and where each is used; the editor validates before saving.
  library.push({ agentId: 'researcher', scope: 'repo', markdown: '---\nname: researcher\ndescription: Reads sources\nmodel: qwen3:14b\n---\nRead only.' },
    { agentId: 'writer', scope: 'user', markdown: '---\nname: writer\ndescription: Drafts text\nmodel: claude-sonnet-4\n---\nWrite clearly.' });
  crewFiles['review-crew'] = 'name: review-crew\nmode: delegation\nmain: {agent: researcher, access: write}\nsubagents: [{agent: writer, runtime: codex}]\n';
  await go('agents');
  await js(`[...document.querySelectorAll('.agents-switch button')].find(b => b.textContent === 'Library').click()`);
  await until(`document.querySelectorAll('.agents-table tbody tr').length === 2`);
  const row = id => `document.querySelector('.agents-table tr[data-agent-id="${id}"]').textContent`;
  assert.match(await js(row('researcher')), /researcher[\s\S]*Repository[\s\S]*Ollama[\s\S]*qwen3:14b[\s\S]*model[\s\S]*Ollama[\s\S]*review-crew \(main\)/);
  assert.match(await js(row('writer')), /writer[\s\S]*User[\s\S]*Anthropic[\s\S]*claude-sonnet-4[\s\S]*cli[\s\S]*Codex[\s\S]*review-crew \(subagent\)/);
  await js(`[...document.querySelectorAll('.agents-table .row-link')].find(b => b.textContent === 'researcher').click()`);
  const editor = `document.querySelector('[aria-label="Agent file researcher"]')`;
  await until(`!!${editor}`);
  await fill(editor, '---\nname: researcher\nmodel: qwen3:14b\n---\nRead only.');
  await js(`[...document.querySelectorAll('.agent-editor button')].find(b => b.textContent === 'Save agent').click()`);
  await until(`document.querySelector('.agent-issues')?.textContent.includes('An agent needs a description.')`);
  assert.equal(requests.some(r => r.method === 'agents.save'), false, 'an invalid file is never saved');
  await js(`[...document.querySelectorAll('.agents-table .row-link')].find(b => b.textContent === 'writer').click()`);
  await until(`document.querySelector('[aria-label="Unsaved changes"]')?.textContent.includes('Discard edits to researcher?')`);
  await js(`[...document.querySelectorAll('[aria-label="Unsaved changes"] button')].find(b => b.textContent === 'Keep editing').click()`);
  await fill(editor, '---\nname: researcher\ndescription: Reads sources\nmodel: qwen3:14b\n---\nRead only. Cite files.');
  await js(`[...document.querySelectorAll('.agent-editor button')].find(b => b.textContent === 'Validate').click()`);
  await until(`document.querySelector('.agent-editor [role=status]')?.textContent === 'No problems found.'`);
  await js(`[...document.querySelectorAll('.agent-editor button')].find(b => b.textContent === 'Save agent').click()`);
  await until(`document.querySelector('.agent-editor')?.textContent.includes('Saved researcher.md')`);
  assert.match(requests.filter(r => r.method === 'agents.save').at(-1).params.markdown, /Cite files\./);
  await shot('agents-view.png');
  library.length = 0; delete crewFiles['review-crew'];
  await go('runs');
};
