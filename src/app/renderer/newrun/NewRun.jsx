import React, { useEffect, useMemo, useRef, useState } from 'react';
import { useChatCatalog } from '../use-chat-catalog.js';
import { providersFor } from '../crew/crew-fields.mjs';
import { CrewCards } from './CrewCards.jsx';
import { AgentsSection } from './AgentsSection.jsx';
import { Workspace } from './Workspace.jsx';
import { blockers, cloudApproval, costRange, crewCard, launchBudget, effective, money, readRecent, recentKey, recipients, remember, singleCard,
  submitRun, dataNote, defaultModel, folderNote } from './new-run-model.mjs';
import { Launch } from './Launch.jsx';
import { Preview } from './LaunchDialogs.jsx';
import './new-run.css';

const errorText = error => error?.message || 'The request could not be completed.';

function Footer({ rows, card, providers, busy, ready, error, consent, approved, onApprove }) {
  const cost = costRange(rows, card.maxTokens), to = recipients(rows, providers);
  return <footer className="nr-footer">
    {consent && <label className="nr-consent">
      <input type="checkbox" checked={approved} onChange={event => onApprove(event.target.checked)} /> {consent}</label>}
    <p>{{ local: 'No charge. ', account: 'Billed by the CLI account. ', unknown: 'Price unknown. ' }[cost.kind]
      ?? `About ${money(cost.low)}–${money(cost.high)}. `}
      {dataNote(rows, to)}</p>
    {error && <p className="error" role="alert">{error}</p>}
    <button className="primary" disabled={!ready || busy} aria-busy={busy}>Start run <span aria-hidden="true">→</span></button>
  </footer>;
}

// A stable default, so an effect that depends on the seed runs only when a new seed arrives.
const NO_SEED = {};
export function NewRun({ client, connected, onCreated, defaultWorkspace = '', initialCrew = '', seed = NO_SEED, openModels, askCloud = true,
  modelApproval = 'cloudOnly', runBudget = null, openCrew, visible = true, surface = 'native', ...home }) {
  const [touched, setTouched] = useState({});
  const touch = (field = 'model') => setTouched(previous => ({ ...previous, [field]: true }));
  const chooseCrew = id => { setCrewId(id); touch('crew'); };
  const [submitted, setSubmitted] = useState(false);
  const [showPreview, setShowPreview] = useState(false);
  const [loadedSeed, setLoadedSeed] = useState(null);
  const initialized = useRef(null);
  const [cards, setCards] = useState([]);
  const { models, catalog, connections, catalogError } = useChatCatalog(client, connected);
  const [crewId, setCrewId] = useState(initialCrew), [goal, setGoal] = useState(''), [picked, setPicked] = useState({});
  const [fallback, setFallback] = useState(null), [approved, setApproved] = useState([]);
  const [recent, setRecent] = useState(() => readRecent(localStorage));
  const [workspace, setWorkspace] = useState(() => defaultWorkspace || readRecent(localStorage)[0] || '');
  const [busy, setBusy] = useState(false), [error, setError] = useState(''), [loadError, setLoadError] = useState('');
  const [rounds, setRounds] = useState();
  const [statuses, setStatuses] = useState({});
  useEffect(() => {
    setCrewId(initialCrew || seed.crew || ''); setTouched({}); setSubmitted(false); setPicked({}); setApproved([]);
  }, [initialCrew, seed]);
  useEffect(() => {
    setRounds(seed.rounds);
    if (seed.goal) { setGoal(seed.goal); if (seed.workspace != null) setWorkspace(seed.workspace); }
  }, [seed]);
  useEffect(() => { setPicked({}); }, [crewId]);
  // An error describes the form as it was sent; once the owner changes it, the old message no longer applies.
  useEffect(() => { setError(''); }, [crewId, workspace, goal, picked, fallback]);
  useEffect(() => { if (defaultWorkspace && seed.workspace == null) setWorkspace(current => current || defaultWorkspace); }, [defaultWorkspace, seed]);
  useEffect(() => {
    setLoadedSeed(null);
    if (!connected || !visible) return;
    let active = true;
    const ask = method => client.request(method, {});
    Promise.all([ask('crews.catalog'), ask('connections.list')]).then(async ([catalog, conns]) => {
      const agentModels = Object.fromEntries((catalog.agentModels || []).map(row => [row.agentId, row.model]));
      const ids = conns.connections.map(connection => connection.connectionId);
      const files = await Promise.all(catalog.crewIds.map(id => client.request('crews.get', { crewId: id })
        .then(file => crewCard(id, file, agentModels, ids), () => crewCard(id, { yaml: '' }))));
      if (!active) return;
      if (initialized.current !== seed && surface !== 'native' && !initialCrew && !seed.goal && !seed.crew &&
          files.some(item => item.id === 'bug-fix')) setCrewId('bug-fix');
      initialized.current = seed;
      setLoadedSeed(seed); setCards(files); setLoadError('');

    }, reason => { if (active) setLoadError(errorText(reason)); });
    return () => { active = false; };
  }, [client, connected, seed, visible]);
  useEffect(() => {
    setFallback(current => current ? models.find(m => m.modelId === current.modelId && m.connectionId === current.connectionId) || null : defaultModel(models));
  }, [models]);
  const providers = useMemo(() => providersFor(connections), [connections]);
  const selected = cards.find(item => item.id === crewId) || singleCard;
  const limits = launchBudget({ card: selected, goal, workspace }, seed, runBudget);
  const runLimit = limits.budget;
  const card = useMemo(() => runLimit ? { ...selected, maxTokens: runLimit.maxTokens } : selected, [selected, runLimit?.maxTokens]);
  const rows = useMemo(() => effective(card, picked, fallback, models), [card, picked, fallback, models]);
  const issues = blockers(rows, providers, fallback, !!workspace, card.mode === 'delegation' && rows.length > 1);
  const visibleIssues = submitted || touched.model || (surface === 'native' && touched.crew && card.id) ? issues : [];
  const to = recipients(rows, providers), gate = cloudApproval(to, askCloud, approved);
  // The settings default and the current pick stay listed with the recent ones, in a fixed order, so choosing a card never hides or moves one.
  const places = [...new Set([defaultWorkspace, ...recent, workspace].filter(Boolean))];
  // QA-09: check each folder as it appears, so a folder that is not a repository is caught on pick, not at Preview run.
  // QA-14: a folder whose result was cleared (Check again) is checked again; one already being checked is not asked twice.
  const checking = useRef(new Set());
  const unchecked = places.filter(item => !(item in statuses) && !checking.current.has(item)).join('\n');
  useEffect(() => {
    if (!connected || !unchecked) return;
    for (const path of unchecked.split('\n')) {
      checking.current.add(path);
      client.request('workspaces.open', { path }).then(status => status, reason => ({ error: errorText(reason) }))
        .then(status => { checking.current.delete(path); setStatuses(current => ({ ...current, [path]: status })); });
    }
  }, [client, connected, unchecked]);
  const recheck = path => setStatuses(({ [path]: _, ...rest }) => rest);
  const folderReady = !workspace || folderNote(statuses[workspace]).ready;
  const current = connected && visible && loadedSeed === seed;
  const ready = current && crewId === card.id && rows.length > 0 && !issues.length && !!goal.trim() && folderReady && !!models.length && !gate.required;
  // A chosen folder joins the recent list at once, so picking another card never drops it (QA-09).
  function pickFolder(path) {
    touch('workspace'); setWorkspace(path);
    if (recent.includes(path)) return;
    const next = remember(recent, path);
    localStorage.setItem(recentKey, JSON.stringify(next)); setRecent(next);
  }
  async function choose() {
    const path = await window.rolecrewFolders.choose();
    if (path) pickFolder(path);
  }
  async function start(event) {
    event.preventDefault();
    setSubmitted(true);
    if (busy || !ready) return;
    setBusy(true); setError('');
    try {
      const result = await submitRun(client, { card, rows, fallback, goal, workspace, rounds, ...limits, modelApproval });
      if (workspace) {
        const next = remember(recent, workspace.trim());
        localStorage.setItem(recentKey, JSON.stringify(next)); setRecent(next);
      }
      setApproved([]); onCreated(result);
    } catch (reason) { setError(errorText(reason)); } finally { setBusy(false); }
  }
  if (surface !== 'native') return <Launch {...home} catalog={catalog}
    modelApproval={modelApproval} client={client} connected={connected} home={surface === 'home'}
    goal={goal} setGoal={setGoal} card={card} cards={cards} setCrewId={chooseCrew} rows={rows} models={models} fallback={fallback}
    setFallback={setFallback} setPicked={setPicked} providers={providers} issues={visibleIssues} openModels={openModels} openCrew={openCrew}
    workspace={workspace} places={places} statuses={statuses} choose={choose} pickFolder={path => path ? pickFolder(path) : setWorkspace('')}
    recheck={recheck} start={start} ready={ready} busy={busy} error={error} loadError={loadError || catalogError}
    submitted={submitted} touched={touched} touch={touch}
    missing={current && crewId !== card.id ? crewId : ''} consent={askCloud ? gate.text : ''} approved={!gate.required}
    onApprove={on => setApproved(on ? to : [])} budget={runLimit} rounds={rounds} />;
  return <form className="new-run nr" onSubmit={start} aria-label="New run">
    <h1>New run</h1>
    <label className="nr-goal"><span className="nr-title">Goal</span>
      <textarea required rows={3} onBlur={() => touch('goal')} value={goal}
        onChange={event => setGoal(event.target.value)} placeholder="Describe the goal in a sentence or two." /></label>
    {current && crewId !== card.id && <p role="alert" className="error">Couldn’t find {crewId}. Choose a saved crew.</p>}
    {(loadError || catalogError) && <p role="alert" className="error">Couldn’t load crews and models. {loadError || catalogError}</p>}
    <section aria-labelledby="nr-crew"><h2 id="nr-crew">Crew</h2><CrewCards cards={cards} selected={crewId} onSelect={chooseCrew} /></section>
    <AgentsSection card={card} rows={rows} models={models} providers={providers} fallback={fallback} onFallback={model => { setFallback(model); touch(); }}
      onPick={(agent, model) => { setPicked(current => ({ ...current, [agent]: model })); touch(); }} onSetUp={() => openModels?.()}
      issues={visibleIssues}
      onEditCrew={card.id && openCrew ? () => openCrew(card.id) : undefined} />
    {rounds && <p className="muted">Round limit for this run: {rounds}</p>}
    {runLimit && <p className="muted">Budget for this run: {runLimit.maxTokens.toLocaleString('en-US')} tokens
      {Number(runLimit.maxUsd) > 0 && ` and $${runLimit.maxUsd}`}</p>}
    <Workspace value={workspace} recent={places} statuses={statuses} onChange={pickFolder} onRecheck={recheck}
      onChoose={window.rolecrewFolders ? choose : undefined} />
    <button type="button" onClick={() => setShowPreview(true)}>Preview what will be sent</button>
    {showPreview && <Preview {...{ rows, goal, workspace, providers }} close={() => setShowPreview(false)} />}
    <Footer rows={rows} card={card} providers={providers} busy={busy} ready={!!ready} error={error}
      consent={askCloud ? gate.text : ''} approved={!gate.required} onApprove={on => setApproved(on ? to : [])} />
  </form>;
}
