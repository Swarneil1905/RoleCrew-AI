'use strict';
// Real-run smoke test (#270). Drives the installed core over its pipe, the same way the desktop app does:
// a seeded git repo, the smallest local Ollama model that can use tools, every approval granted.
// Start it through scripts/smoke-real-run.ps1, which finds the installed core.
const { spawn, execFileSync } = require('node:child_process');
const { randomUUID, randomBytes } = require('node:crypto');
const { once } = require('node:events');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');

const LIMIT_MS = 10 * 60 * 1000;
const ENDED = new Set(['completed', 'failed', 'cancelled']);

function size(model) {
  const match = /(\d+(?:\.\d+)?)\s*b\b/i.exec(model.modelId);
  return match ? Number(match[1]) : Number.POSITIVE_INFINITY;
}

function pickModel(models, wanted) {
  if (wanted) {
    const named = models.find(model => model.modelId === wanted);
    if (!named) throw new Error(`Ollama has no model named ${wanted}.`);
    if (named.supportsTools !== true) throw new Error(`${wanted} cannot use tools, so it cannot fix a bug. Pick a model with the Tools badge.`);
    return named;
  }
  return models.filter(model => model.location === 'local' && model.supportsTools === true).sort((a, b) => size(a) - size(b))[0];
}

function approveParams(approval, previews) {
  const params = { approvalId: approval.approvalId, decision: 'approve' };
  if (previews.has(approval.approvalId)) params.consentScope = previews.get(approval.approvalId);
  return params;
}

const minutes = ms => `${Math.floor(ms / 60000)}m ${Math.round((ms % 60000) / 1000)}s`;

function assess(events, run, elapsedMs, crewFile, messages = []) {
  const tools = events.filter(event => event.type === 'tool.completed');
  const done = tools.filter(event => /^true$/i.test(event.attributes?.ok ?? ''));
  const diffs = events.filter(event => event.type === 'rolecrew.workspace.diff_updated');
  const names = [...new Set(done.map(event => event.attributes?.name).filter(Boolean))].join(', ');
  const checks = [
    { check: 'Tool call finished', ok: done.length > 0, detail: done.length ? `${done.length} ok (${names})` : `${tools.length} tried, none ok` },
    { check: 'Changes proposed', ok: diffs.length > 0, detail: diffs.length ? `${diffs.length} diff update(s)` : 'no diff' },
    { check: 'Ended with a reason', ok: ENDED.has(run.state) && !!run.endReason,
      detail: ENDED.has(run.state) ? `${run.state}: ${run.endReason ?? 'no reason'}` : `still ${run.state.replace(/_/g, ' ')}` },
    { check: 'Under 10 minutes', ok: elapsedMs <= LIMIT_MS, detail: minutes(elapsedMs) }
  ];
  if (crewFile === 'bug-fix') {
    const replied = messages.some(message => message.actor === 'patch-reviewer' && message.text?.trim());
    checks.push({ check: 'Review finished', ok: run.state === 'completed' && run.endReason !== 'budget' && replied,
      detail: run.endReason === 'budget' ? 'budget reached' : replied ? 'patch-reviewer replied' : 'no reply from patch-reviewer' });
  }
  return checks;
}

function table(results) {
  const rows = results.flatMap(result => result.checks.map(check => [result.run, check.check, check.ok ? 'PASS' : 'FAIL', check.detail]));
  const all = [['Run', 'Check', 'Result', 'Detail'], ...rows];
  const widths = [0, 1, 2].map(column => Math.max(...all.map(row => row[column].length)));
  const lines = all.map(row => row.map((cell, column) => column < 3 ? cell.padEnd(widths[column]) : cell).join('  ').trimEnd());
  const pass = rows.length > 0 && rows.every(row => row[2] === 'PASS');
  return [...lines, `Smoke run: ${pass ? 'PASS' : 'FAIL'}`].join('\n');
}

function seedRepo(root) {
  fs.mkdirSync(path.join(root, 'src'), { recursive: true });
  fs.writeFileSync(path.join(root, 'src', 'sum.js'),
    'function sum(list) {\n  let total = 0;\n  for (let i = 1; i < list.length; i++) total += list[i];\n  return total;\n}\n\nmodule.exports = { sum };\n');
  fs.writeFileSync(path.join(root, 'README.md'), '# Sum\n\n`sum([1, 2, 3])` should return 6.\n');
  const git = (...args) => execFileSync('git', args, { cwd: root, stdio: 'ignore' });
  git('init', '-q', '-b', 'main');
  git('-c', 'user.name=RoleCrew smoke', '-c', 'user.email=smoke@rolecrew.invalid', 'add', '.');
  git('-c', 'user.name=RoleCrew smoke', '-c', 'user.email=smoke@rolecrew.invalid', 'commit', '-q', '-m', 'Seed a sum bug');
}

const GOAL = 'sum([1, 2, 3]) in src/sum.js returns 5 instead of 6. Find the bug and propose the fix.';

async function startCore(corePath, profilePath) {
  const pipeName = 'rolecrew-smoke-' + randomUUID();
  const launchToken = randomBytes(32).toString('hex');
  const child = spawn(corePath, [], { stdio: ['pipe', 'pipe', 'pipe'], windowsHide: true });
  let errors = '';
  child.stderr.on('data', chunk => { errors += chunk; });
  child.stdin.write(JSON.stringify({ pipeName, launchToken, profilePath }) + '\n');
  await Promise.race([once(child.stdout, 'data'), once(child, 'exit').then(() => { throw new Error(errors.trim() || 'The core exited before it was ready.'); })]);
  const { PipeClient } = require('../src/app/main/pipe-client.cjs');
  return { child, client: await PipeClient.connect('\\\\.\\pipe\\' + pipeName, launchToken) };
}

async function ollamaConnection(client, endpoint) {
  const { connections } = await client.request('connections.list', {});
  return connections.find(connection => connection.provider === 'ollama')
    ?? client.request('connections.add', { provider: 'ollama', endpoint, label: 'Ollama' });
}

const wait = ms => new Promise(resolve => setTimeout(resolve, ms));

async function runOnce(client, { label, crewFile, connectionId, model, workspace, outDir }) {
  const started = Date.now();
  const previews = new Map();
  let run = await client.request('runs.start', { crewId: `${connectionId}:${model}`, ...(crewFile && { crewFile }), workspaceId: workspace,
    goal: GOAL, connectionId, model });
  const onBatch = batch => {
    for (const event of batch.params?.events ?? []) {
      const payload = event.payload ?? {};
      if (event.type === 'rolecrew.dispatch.previewed' && payload.consentScope) previews.set(payload.previewId, payload.consentScope);
    }
  };
  client.on('batch', onBatch);
  const subscription = await client.request('events.subscribe', { runId: run.runId, afterSeq: 0 });
  try {
    while (!ENDED.has(run.state) && Date.now() - started < LIMIT_MS) {
      const { approvals } = await client.request('approvals.list', { runId: run.runId });
      for (const approval of approvals) {
        // A dispatch approval shares its id with the preview; wait for the preview event that carries its consent scope.
        if (approval.previewId === approval.approvalId && !previews.has(approval.approvalId)) continue;
        await client.request('approvals.decide', approveParams(approval, previews)).catch(error => console.warn(`  approval ${approval.approvalId}: ${error.message}`));
      }
      await wait(2000);
      run = await client.request('runs.get', { runId: run.runId });
      process.stdout.write(`\r  ${label}: ${run.state.replace(/_/g, ' ')}, ${minutes(Date.now() - started)}   `);
    }
    process.stdout.write('\n');
    if (!ENDED.has(run.state)) {
      await client.request('runs.stop', { runId: run.runId }).catch(() => {});
      run = await client.request('runs.get', { runId: run.runId });
    }
  } finally {
    client.off('batch', onBatch);
    await client.request('events.unsubscribe', subscription).catch(() => {});
  }
  const elapsed = Date.now() - started;
  const { artifactId } = await client.request('runs.export', { runId: run.runId });
  const transcript = path.join(outDir, `${label.toLowerCase().replace(/\s+/g, '-')}.transcript.json`);
  fs.copyFileSync(artifactId, transcript);
  const { events, messages } = JSON.parse(fs.readFileSync(transcript, 'utf8'));
  return { run: label, transcript, checks: assess(events, run, elapsed, crewFile, messages) };
}

async function main() {
  const [corePath, outDir, wanted, endpoint = 'http://localhost:11434'] = process.argv.slice(2);
  fs.mkdirSync(outDir, { recursive: true });
  const scratch = fs.mkdtempSync(path.join(os.tmpdir(), 'rolecrew-smoke-'));
  const { child, client } = await startCore(corePath, path.join(scratch, 'profile'));
  const results = [];
  try {
    const connection = await ollamaConnection(client, endpoint);
    const { models } = await client.request('models.list', { connectionId: connection.connectionId, refresh: true });
    const model = pickModel(models, wanted || undefined);
    if (!model) throw new Error('No installed Ollama model can use tools. Pull one first, for example: ollama pull qwen3:4b');
    console.log(`Model: ${model.modelId}. Output: ${outDir}`);
    for (const [label, crewFile] of [['Single agent', null], ['Bug fix', 'bug-fix']]) {
      const repo = path.join(scratch, label.replace(/\s+/g, '-').toLowerCase());
      seedRepo(repo);
      try {
        await client.request('workspaces.open', { path: repo });
        // Like New run, the run names its workspace by folder path.
        results.push(await runOnce(client, { label, crewFile, connectionId: connection.connectionId, model: model.modelId, workspace: repo, outDir }));
      } catch (error) {
        results.push({ run: label, checks: [{ check: 'Run started and exported', ok: false, detail: error.message }] });
      }
    }
  } finally {
    client.close();
    child.kill();
  }
  const report = table(results);
  fs.writeFileSync(path.join(outDir, 'smoke-result.txt'), report + '\n');
  console.log('\n' + report);
  process.exitCode = report.endsWith('PASS') ? 0 : 1;
}

if (require.main === module) main().catch(error => { console.error(`Smoke run could not finish: ${error.message}`); process.exitCode = 2; });

module.exports = { pickModel, assess, approveParams, table, seedRepo, GOAL };
