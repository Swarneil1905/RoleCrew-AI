import React, { useCallback, useEffect, useReducer, useRef, useState } from 'react';
import { RpcClient } from '../protocol/generated/client.ts';
import { clampLayout, readLayout, selectLayout } from './workbench-state.js';
import { rerunSeed } from './run-end-model.mjs';
import { runTitle } from './layouts/native-model.mjs';
import { navigate, restoreNavigation } from './navigation.js';
import { useSettings } from './settings/use-settings.js';
import { TitleBar } from './frame/TitleBar.jsx';
import { ActivityBar, Rail, railCurrent, railSelect } from './frame/ActivityBar.jsx';
import { EditorArea, openApproval } from './frame/EditorArea.jsx';
import { StatusBar, useConnectionHealth } from './frame/StatusBar.jsx';
import { workbenchLayout } from './layouts/WorkbenchLayout.jsx';
import { CommandPalette } from './frame/CommandPalette.jsx';
import { commandForKey, commands } from './commands.js';
import { available as canRun, commandContext } from './command-context.js';
import { nativeLayout } from './layouts/NativeLayout.jsx';
import './workbench.css';
import './analyst.css';

const client = new RpcClient(window.rolecrew);
const layoutKey = 'rolecrew.workbench.layout.v1';
const navigationKey = 'rolecrew.workbench.navigation.v1';

function stored(key) {
  try { return localStorage.getItem(key); } catch { return null; }
}

export function Workbench({ renderThread, renderRunControls }) {
  const [showEmptyList, setShowEmptyList] = useState(false);
  const [creating, setCreating] = useState(false), [draftOpen, setDraftOpen] = useState(false);
  const [layout, setLayout] = useState(() => clampLayout(readLayout(stored(layoutKey)), innerHeight));
  const [settings, updateSettings] = useSettings();
  const [navigation, dispatch] = useReducer(navigate, null, () => restoreNavigation(stored(navigationKey), settings.startView));
  const { activeRunId, panelTab } = navigation, section = navigation.section;
  const active = activeRunId ?? (creating ? 'new' : 'welcome'); // draftOpen keeps the New run tab and its draft while another tab is in front.
  const [runs, setRuns] = useState([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState('');
  const [connected, setConnected] = useState(false);
  const health = useConnectionHealth(client, connected);
  const [draft, setDraft] = useState({});
  const [crewOpened, setCrewOpened] = useState(section === 'crews');
  const [query, setQuery] = useState('');
  const [height, setHeight] = useState(innerHeight);
  const [palette, setPalette] = useState(null);
  const [exporting, setExporting] = useState(false);
  const [notice, setNotice] = useState('');
  const [catalog, setCatalog] = useState({ crewIds: [], agentIds: [] });
  const [crewTarget, setCrewTarget] = useState(null); // The crew or agent last chosen from the palette.
  const [agentTarget, setAgentTarget] = useState(null); // A run participant chosen from the palette: { runId, agentId }.
  useEffect(() => {
    try { localStorage.setItem(navigationKey, JSON.stringify(navigation)); } catch { /* Storage may be unavailable in this profile. */ }
  }, [navigation]);
  const refreshId = useRef(0);
  const refresh = useCallback(async () => {
    const id = ++refreshId.current;
    try {
      const result = await client.request('runs.list', {});
      if (id !== refreshId.current) return;
      setRuns(result.runs); setConnected(true); setError('');
    } catch (error) { if (id === refreshId.current) { setError(error?.message || 'Could not reach the core.'); setConnected(false); } }
    finally { if (id === refreshId.current) setLoading(false); }
  }, []);
  useEffect(() => {
    let stopped = false; let timer;
    async function poll() { await refresh(); if (!stopped) timer = setTimeout(poll, 2500); }
    poll(); return () => { stopped = true; ++refreshId.current; clearTimeout(timer); };
  }, [refresh]);
  // Polling keeps every run current; recorded state changes of a subscribed run refresh the groups at once.
  useEffect(() => window.rolecrew.subscribe(batch => {
    // Ignore batches that are not run events; the listener must never throw inside the renderer.
    if (batch?.params?.events?.some?.(event => /^(run\.state_changed|rolecrew\.approval\.|rolecrew\.dispatch\.previewed)/.test(event.type))) refresh();
  }), [refresh]);
  useEffect(() => {
    document.documentElement.dataset.theme = layout.theme;
    try { localStorage.setItem(layoutKey, JSON.stringify(layout)); } catch { /* Layout remains usable when profile storage is unavailable. */ }
  }, [layout]);
  useEffect(() => {
    function resize() { setHeight(innerHeight); setLayout(previous => clampLayout(previous, innerHeight)); }
    window.addEventListener('resize', resize); return () => window.removeEventListener('resize', resize);
  }, []);
  const updateLayout = patch => setLayout(previous => ({ ...previous, ...patch }));
  function changeLayout(value) {
    setLayout(previous => selectLayout(previous, value));
  }
  function setSection(section) {
    if (section === 'crews') setCrewOpened(true);
    if (native && section === 'runs') setCreating(false);
    dispatch({ type: 'setSection', section });
  }
  const openCrew = crewId => { setCrewTarget({ crewId }); setSection('crews'); }; // New run's Edit crew.
  function close(runId) {
    if (runId === 'new') { setDraftOpen(false); setCreating(false); setDraft({}); } else dispatch({ type: 'closeRun', runId });
    requestAnimationFrame(() => {
      const next = document.querySelector('.runs-list-head .rc-btn, .analyst-runs [aria-current=true]')
        || document.querySelector('.analyst-runs input');
      next?.focus();
    });
  }
  function open(run, summary = false) {
    setCreating(false);
    dispatch({ type: 'openRun', runId: run.runId, summary });
  }
  function openStatus(target) {
    if (target === 'connections') return setSection('connections');
    if (!run) return;
    open(run);
    dispatch({ type: 'selectTab', tab: target, ...(target === 'ledger' ? { ledgerSection: 'spend-by-agent' } : {}) });
  }
  async function runAction(run, action) {
    if (action === 'inspector') { open(run); dispatch({ type: 'selectTab', tab: 'inspector' }); }
    else if (action === 'again') newRun(rerunSeed(run, false));
    else if (!['export', 'pause', 'resume'].includes(action)) {
      open(run);
      // Open approval waits for the run's history to bring the card; the header owns Stop's confirmation.
      if (action === 'approval') return openApproval(run, native, openRunAt);
      const action$ = `[data-action="${action}"]:not(:disabled)`;
      const press = () => document.querySelector(`.run-frame-title ${action$}, .run-heading ${action$}, .native-summary ${action$}`)?.click();
      requestAnimationFrame(() => requestAnimationFrame(press));
    } else {
      const label = runTitle(run.goal);
      try {
        if (action === 'export') {
          const { artifactId } = await client.request('runs.export', { runId: run.runId });
          setNotice('Transcript for “' + label + '” saved to ' + artifactId);
        } else {
          await client.request(run.state === 'paused' ? 'runs.resume' : 'runs.pause', { runId: run.runId });
          setNotice((run.state === 'paused' ? 'Resumed “' : 'Paused “') + label + '”.');
          refresh();
        }
      } catch (reason) { setNotice('Couldn’t complete that for “' + label + '”. ' + (reason?.message || '')); }
    }
  }
  async function exportRuns(list) {
    setExporting(true);
    try {
      if (list.length === 1) return await runAction(list[0], 'export');
      setNotice('Exporting transcripts…');
      const failed = [];
      for (const item of list) {
        try { await client.request('runs.export', { runId: item.runId }); }
        catch { failed.push(runTitle(item.goal)); }
      }
      setNotice(failed.length ? 'Saved ' + (list.length - failed.length) + ' of ' + list.length + ' transcripts. Couldn’t export ' + failed.join(', ') + '.'
        : 'Saved ' + list.length + ' transcripts.');
    } finally { setExporting(false); }
  }
  function newRun(crew) {
    if (crew || !draftOpen) setDraft(typeof crew === 'string' ? { crew } : crew?.goal ? crew : {}); // A plain New run keeps the open draft.
    setCreating(true); setDraftOpen(true);
    dispatch({ type: 'welcome' });
  }
  const rail = { active, navigation, runs, setSection, dispatch, setCreating, newRun };
  const api = { activeRunId, newRun, draftOpen, discardDraft: () => close('new'),
    openPalette, toggleSidebar: () => setLayout(previous => ({ ...previous, sidebarOpen: !previous.sidebarOpen })),
    setLayout: changeLayout, setTheme: theme => updateLayout({ theme }),
    runView: section === 'runs' && activeRunId ? navigation.openRuns.find(item => item.runId === activeRunId) : null,
    navigateRun: dispatch, goTo: id => native ? setSection(id) : railSelect(id, rail) };
  const latest = useRef(api);
  latest.current = api;
  const runCommand = (command, target = document.activeElement) => {
    const context = commandContext(latest.current, target);
    if (canRun(command, context)) command.run(context);
  };
  function openPalette(query = '') {
    setPalette({ query, target: document.activeElement });
    client.request('crews.catalog', {}).then(setCatalog, () => {});
  }
  // The page is inert while the modal is open; the palette calls back once its dialog has closed.
  const afterClose = useRef(null);
  function closePalette(then) {
    const target = palette?.target;
    afterClose.current = () => {
      if (target?.isConnected && target !== document.body) target.focus();
      else document.querySelector('.editor-main')?.focus();
      then?.(target);
    };
    setPalette(null);
  }
  function paletteClosed() {
    const next = afterClose.current;
    afterClose.current = null;
    next?.();
  }
  function choose(item) {
    const participant = item.agentId && !catalog.agentIds.includes(item.agentId) && runs.find(run => run.runId === item.runId);
    if (item.run) open(item.run);
    else if (participant) {
      // Not a saved agent: show that participant by name in the run it came from (both layouts).
      open(participant);
      setAgentTarget({ runId: participant.runId, agentId: item.agentId });
    } else if (item.crewId || item.agentId) {
      // A new object each time, so choosing the same crew or agent again still opens and focuses it.
      setCrewTarget(item.crewId ? { crewId: item.crewId } : { agentId: item.agentId });
      setSection('crews');
    }
    closePalette(target => {
      if (item.command) runCommand(item.command, target);
      else if (participant) document.querySelector('.run-participant')?.focus();
      else if (item.agentId) document.querySelector(`.crew-library-row[data-agent-id="${CSS.escape(item.agentId)}"]`)?.focus();
      else if (item.crewId) document.querySelector('.crew-setup select[aria-label="Saved crew"]:not(:disabled)')?.focus();
    });
  }
  useEffect(() => {
    function keyboard(event) {
      if (event.key === 'F6') {
        event.preventDefault();
        const regions = [...document.querySelectorAll('[data-focus-region]')];
        const index = regions.findLastIndex(region => region.contains(document.activeElement)); // innermost, for nested regions
        const next = regions[(index + (event.shiftKey ? -1 : 1) + regions.length) % regions.length];
        const controls = next?.querySelectorAll('button, [tabindex="0"], input, select, textarea') || [];
        const first = [...controls].find(control => !control.matches(':disabled') && control.getClientRects().length);
        (first || next)?.focus();
        return;
      }
      if (event.defaultPrevented || document.querySelector('dialog[open]')) return;
      const command = commandForKey(event, { typing: !!event.target.closest('input, textarea, select, [contenteditable=true]') });
      if (!command) return;
      event.preventDefault();
      runCommand(command, document.activeElement);
    }
    window.addEventListener('keydown', keyboard); return () => window.removeEventListener('keydown', keyboard);
  }, []);
  const run = runs.find(item => item.runId === activeRunId);
  const visibleRuns = runs.filter(item => `${item.goal} ${item.runId}`.toLowerCase().includes(query.toLowerCase()));
  const native = layout.layout === 'native';
  const compose = native ? nativeLayout : workbenchLayout;
  const regions = compose({ showEmptyList, layout, updateLayout, active, navigation, section, visibleRuns, runs, open, newRun,
    refresh, loading, error, query, setQuery, close, runAction, exportRuns, exporting, notice, agentTarget, draftOpen,
    selectEditor: id => { setCreating(id === 'new'); dispatch(id === 'welcome' || id === 'new' ? { type: 'welcome' } : { type: 'openRun', runId: id }); } });
  // Review badge and inbox follow the run summaries, which refresh on every approval event.
  const waiting = runs.reduce((sum, item) => sum + (item.pendingApprovals || 0), 0);
  const inboxVersion = runs.map(item => item.runId + ':' + item.pendingApprovals + ':' + item.lastSeq).join();
  const openRunAt = (runId, target) => { setCreating(false); dispatch({ type: 'openRun', runId }); dispatch({ type: 'selectTab', ...target }); };
  function onCreated(created) {
    setRuns(previous => [...previous.filter(item => item.runId !== created.runId), created]);
    open(created); setDraft({}); setDraftOpen(false);
    refresh();
  }
  const appearance = { layout, updateLayout, changeLayout, settings, updateSettings, resetLayout: () => setLayout(clampLayout({}, height)) };
  return <div className={native ? 'workbench analyst' : 'workbench'} data-connected={connected}>
    {!regions.compact && <TitleBar layout={layout} changeLayout={changeLayout} openPalette={openPalette} />}
    {palette && <CommandPalette initialQuery={palette.query} onClose={() => closePalette()} onChoose={choose} onClosed={paletteClosed}
      available={command => canRun(command, commandContext(api, palette.target))}
      data={{ runs, crews: catalog.crewIds, agents: catalog.agentIds, commands }} />}
    <div className="workspace-grid">
      {native ? <ActivityBar native expanded={layout.sidebarOpen} section={section} setSection={setSection} waiting={waiting}
        onToggle={() => updateLayout({ sidebarOpen: !layout.sidebarOpen })} />
        : <Rail waiting={waiting} current={railCurrent(section, active)}
          select={id => railSelect(id, rail)} />}
      {regions.sidebar}
      <div className="editor-column">
        <EditorArea showList={() => setShowEmptyList(true)} regions={regions} section={section} active={active} run={run} client={client}
          refresh={refresh} renderThread={renderThread} renderRunControls={renderRunControls}
          crewOpened={crewOpened} crewTarget={crewTarget} openCrew={openCrew} appearance={appearance} connected={connected} loading={loading} error={error}
          draftOpen={draftOpen} onCreated={onCreated} agentTarget={agentTarget} clearAgentTarget={() => setAgentTarget(null)}
          runs={runs} inboxVersion={inboxVersion} openRunAt={openRunAt} draftCrew={draft.crew || ''} draft={draft} onNewRun={newRun}
          runView={navigation.openRuns.find(item => item.runId === activeRunId)} navigateRun={dispatch}
          panelTab={panelTab} />
      </div>
    </div>
    {!regions.compact && <StatusBar run={run} connected={connected} loading={loading} health={health} open={openStatus} runItems={native} />}
  </div>;
}
