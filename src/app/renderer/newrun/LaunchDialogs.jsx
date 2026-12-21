import React, { useEffect, useRef } from 'react';
import { Button } from '../../design/components.jsx';
import { AgentsSection } from './AgentsSection.jsx';
import { Workspace } from './Workspace.jsx';
import { CrewCards } from './CrewCards.jsx';
import { dataNote, recipients } from './new-run-model.mjs';
import { previewRows } from './launch-model.mjs';

function Panel({ title, close, children }) {
  const ref = useRef(null);
  useEffect(() => {
    const dialog = ref.current;
    dialog.showModal();
    return () => dialog.close();
  }, []);
  return <dialog ref={ref} className="launch-dialog nr" aria-label={title} onCancel={close}>
    <header><strong>{title}</strong><Button size={30} aria-label={'Close ' + title.toLowerCase()} onClick={close}>Close</Button></header>
    {children}
  </dialog>;
}

export function Preview({ goal, workspace, rows, providers, close }) {
  const to = recipients(rows, providers);
  return <Panel title="Preview what will be sent" close={close}>
    <p>{rows.length && rows.every(row => row.model) ? dataNote(rows, to) : 'Choose an available model for each agent.'}</p>
    <dl>{previewRows({ goal, workspace, rows }).map(([label, value], i) =>
      <div key={i}><dt>{label}</dt><dd>{value}</dd></div>)}</dl>
    <p>The goal and agent instructions go to the selected models.
      {workspace && ' Agents can also request file contents from this folder.'} Saved approval rules apply when you start.</p>
  </Panel>;
}

export function LaunchDialogs({ panel, close, values }) {
  const { cards, card, setCrewId, models, rows, providers, issues, openModels, fallback, setFallback, setPicked, touch,
    workspace, places, statuses, pickFolder, choose, recheck } = values;
  if (panel === 'preview') return <Preview {...values} close={close} />;
  if (panel === 'crews') return <Panel title="Crews" close={close}>
    <CrewCards cards={cards} selected={card.id} onSelect={id => { setCrewId(id); close(); }} />
  </Panel>;
  if (panel === 'workspace') return <Panel title="Workspace" close={close}>
    <Workspace value={workspace} recent={places} statuses={statuses} onChange={pickFolder} onRecheck={recheck}
      onChoose={window.rolecrewFolders ? choose : undefined} />
    <Button onClick={() => { pickFolder(''); close(); }}>Use no folder for a text-only goal</Button>
  </Panel>;
  if (panel !== 'models') return null;
  const lead = rows[0]?.model;
  return <Panel title="Models" close={close}>
    <AgentsSection {...{ card, rows, providers, models, fallback, issues }} onFallback={model => { setFallback(model); touch(); }}
      onPick={(agent, model) => { setPicked(current => ({ ...current, [agent]: model })); touch(); }}
      onSetUp={() => { close(); openModels(); }} />
    {lead && rows.length > 1 && <Button onClick={() => {
      setPicked(Object.fromEntries(rows.map(row => [row.agent, { connectionId: lead.connectionId, modelId: lead.modelId }])));
      touch();
    }}>Use lead model for everyone</Button>}
  </Panel>;
}
