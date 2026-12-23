import React, { useLayoutEffect, useRef, useState } from 'react';
import { useNow } from './use-now.js';
import { Button, CanvasToolbar, ConnectorLayer, EdgeLabel, NodeCard, ThoughtChain } from '../design/components.jsx';
import { memberRole } from './conversation-model.mjs';
import { fitView, zoomBy } from './crew/crew-model.mjs';
import { runSpendLabel } from './ledger-model.mjs';
import { agentDisplay, agentNames, crewDisplay } from './names.mjs';
import { ageSince } from './sidebar-model.mjs';
import { stageView, stageLayout } from './run-stage-model.mjs';
import { handoffTraceEvents } from './thread-model.mjs';
import { Handoff } from './Thread.jsx';
import { TraceDialog } from './HandoffTrace.jsx';
import './run-stage.css';

function wire(link, positions) {
  const a = positions.get(link.from), b = positions.get(link.to);
  const reverse = a.left > b.left;
  const from = [a.left + (reverse ? 0 : a.width), a.top + 28];
  const to = [b.left + (reverse ? b.width : 0), b.top + 28];
  // A member asks the owner directly. Bend around the lead rather than implying it requested the approval.
  if (link.to === null && a.left > 232) {
    const lead = positions.values().next().value;
    const y = a.top < lead.top ? lead.top - 26 : lead.top + 152;
    const route = `M508 ${from[1]} C468 ${from[1]} 466 ${y} 418 ${y} H232 C192 ${y} 200 ${to[1]} 160 ${to[1]}`;
    return { ...link, from, to, route, x: 325, y };
  }
  const owner = link.to === null || link.from === null;
  return { ...link, from, to, x: owner ? 196 : 462, y: owner ? positions.get(null).top - 4 : to[1] + (to[1] < from[1] ? 20 : 6) };
}

function Graph({ view, history, motion, toggle }) {
  const { nodes, owner, links, summary } = view;
  const { cards, height } = stageLayout(nodes.length);
  const positions = new Map(nodes.map((n, i) => [n.id, cards[i + 1]]));
  positions.set(null, cards[0]);
  // As on the board, draw the approval path under the static wire where they share the owner's port.
  const edges = links.map(link => wire(link, positions)).sort((a, b) => Number(!!b.flow) - Number(!!a.flow));
  const viewport = useRef(null);
  const [fit, setFit] = useState(1);
  const [zoom, setZoom] = useState(1);
  useLayoutEffect(() => {
    const observer = new ResizeObserver(([entry]) => {
      setFit(fitView({ width: 699, height: height - 1 }, entry.contentRect).scale);
    });
    observer.observe(viewport.current.parentElement);
    return () => observer.disconnect();
  }, [height]);
  const scale = fit * zoom;
  const message = history.visible('All').findLast(row => row.kind === 'message' && row.actor === nodes[0].id && row.complete);
  const body = nodes[0].state === 'done' && message?.text.split(/(?<=[.?!])\s/)[0];
  return <div className="run-graph rc-grid" data-paused={!motion}>
    <div ref={viewport} className="stage-viewport" tabIndex={zoom > 1 ? 0 : undefined}>
      <div className="stage-drawing" role="img" aria-label={summary} aria-live="polite" aria-atomic="true" style={{ height: height - 1, zoom: scale }}>
        <ConnectorLayer width={700} height={height} edges={edges} />
        {edges.map(({ x, y, label, tone }, i) => <EdgeLabel key={i} x={x} y={y} tone={tone}>{label}</EdgeLabel>)}
        <NodeCard role="you" name="You" type="Approver" style={cards[0]} state={owner.state} status={owner.status} />
        {nodes.map(({ id, member, name, state, status }, i) =>
          <NodeCard key={id} role={memberRole(member, id)} name={name} style={cards[i + 1]} body={i === 0 && body}
            type={[i === 0 && 'Lead', member.model].filter(Boolean).join(' · ')}
            state={state === 'thinking' ? 'working' : state} status={status} />)}
      </div>
    </div>
    <CanvasToolbar motion={motion} onToggleMotion={toggle} onZoomOut={() => setZoom(zoomBy(zoom, -1))}
      onZoomIn={() => setZoom(zoomBy(zoom, 1))} onFit={() => { setZoom(1); viewport.current.scrollTo(0, 0); }} />
  </div>;
}

function TurnTime({ run, turns, history }) {
  const ended = ['completed', 'failed', 'cancelled'].includes(history.stage.runState ?? run.state);
  const now = useNow(1000, !ended);
  if (!turns) return null;
  const end = ended ? Date.parse(history.events.at(-1)?.at) : now;
  const seconds = Math.max(0, Math.round((end - Date.parse(run.createdAt)) / 1000));
  const elapsed = seconds >= 3600 ? ageSince(run.createdAt, end) : `${Math.floor(seconds / 60)}m ${seconds % 60}s`;
  return <span>{Number.isFinite(seconds) ? `Turn ${turns} · ${elapsed}` : 'Turn ' + turns}</span>;
}

function ActivityHandoff({ row, history, readArtifact, openSpan }) {
  const [expanded, setExpanded] = useState(false);
  const [dialog, setDialog] = useState(null);
  return <div className="activity-handoff">
    <strong>{row.actor}</strong> {row.state}
    <div><Handoff row={row} expanded={expanded} toggle={() => setExpanded(!expanded)} openSpan={openSpan}
      artifact={history.artifacts.get(row.artifact)} readArtifact={readArtifact}
      openTrace={(trace, trigger) => setDialog({ trace, trigger, events: handoffTraceEvents(row.trace, trace) })} /></div>
    {dialog && <TraceDialog {...dialog} close={() => { setDialog(null); requestAnimationFrame(() => dialog.trigger.focus()); }} />}
  </div>;
}

function requestDetail(row, history, names) {
  const request = row.request;
  const actor = names[row.actor] || row.actor;
  if (request?.kind !== 'write' || request.files?.length !== 1) return actor;
  const [path] = request.files;
  const file = history.diffs.get(request.proposalId)?.files.get(path);
  return <>{actor + ' asked to edit '}<span className="rc-mono">{path}</span>{file && ` (+${file.added} −${file.removed})`}</>;
}

export function RunStage({ run, history, error, retry, readArtifact, openSpan, motion, toggleMotion }) {
  if (error) return <p role="alert">Couldn’t load crew activity. <Button onClick={retry}>Retry</Button></p>;
  if (!history.lastSeq && run.lastSeq) return <p role="status">Loading crew activity…</p>;
  const view = stageView(history, run);
  const { nodes, handoffs, reads, tests, turns } = view;
  const names = agentNames(run);
  const steps = view.steps.map(step => step.request ? { ...step, items: [requestDetail(step.request, history, names)] } : step);
  return <div className="run-stage">
    {!!run.agents?.length && <div className="sr-only stage-roster">
      Crew · {crewDisplay(run)}
      <ul>{run.agents.map(agent => <li key={agent.agentId}>
        {agentDisplay(agent, run)} · {agent.model || 'Model unknown'} · {agent.runtime} · {agent.kind}
        {agent.writes && ' · Writer'}
      </li>)}</ul>
    </div>}
    {nodes.length > 0 && <Graph view={view} history={history} motion={motion} toggle={toggleMotion} />}
    <section className="run-activity" aria-label="Activity">
      <header><h2>Activity</h2><TurnTime run={run} history={history} turns={turns} /></header>
      {steps.length > 0 && <ThoughtChain label="Run activity" steps={steps} />}
      {handoffs.map(row => <ActivityHandoff key={row.key} row={row} history={history} readArtifact={readArtifact} openSpan={openSpan} />)}
      {!steps.length && !handoffs.length && <p>Activity appears when the crew starts a turn or posts a plan.</p>}
    </section>
    <footer>
      <span><b>{nodes.length}</b>{nodes.length === 1 ? ' agent' : ' agents'}</span>
      <span><b>{reads}</b>{reads === 1 ? ' file read' : ' files read'}</span>
      <span><b>{tests}</b>{tests === 1 ? ' test run' : ' tests run'}</span>
      <span>{runSpendLabel(run).replace('Free, local', 'Free · local')}</span>
    </footer>
  </div>;
}
