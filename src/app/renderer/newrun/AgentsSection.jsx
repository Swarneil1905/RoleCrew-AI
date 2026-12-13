import React from 'react';
import { ModelPicker } from '../../design/ModelPicker.jsx';
import { agentCost, agentKind } from './new-run-model.mjs';

// Each member with its model. Choosing one here changes this run only; the crew file is not touched.
export function AgentsSection({ card, rows, models, providers, fallback, onFallback, onPick, onSetUp, issues, onEditCrew }) {
  const single = card.members.length === 1 && card.id === '';
  return <section aria-labelledby="nr-agents"><div className="nr-agents-head"><h2 id="nr-agents">{single ? 'Model' : 'Agents in this run'}</h2>
    {onEditCrew && <button type="button" className="link" onClick={onEditCrew}>Edit crew</button>}</div>
    {(single || rows.some(row => !row.value)) && <ModelPicker label={single ? 'Model' : 'Default model'} models={models} providers={providers} showProvider
      value={fallback && { connectionId: fallback.connectionId, modelId: fallback.modelId }} onChange={onFallback} onSetUp={onSetUp} />}
    {single && issues.map(issue => <p role="alert" className="error" key={issue.text}>{issue.text}</p>)}
    {!single && <ul className="nr-agents">{rows.map(row => <li key={row.agent}>
      <span className="nr-agent-name"><strong>{row.agent}</strong><small>{agentKind(row)}</small></span>
      <ModelPicker label={`Model for ${row.agent}`} models={models} providers={providers} value={row.value} onSetUp={onSetUp} showProvider
        onChange={model => onPick(row.agent, model)} />
      <span className="nr-agent-cost">{agentCost(row, card.maxTokens, rows.length)}</span>
      {issues.filter(issue => issue.agent === row.agent).map(issue => <p role="alert" className="error" key={issue.text}>{issue.text}
        {issue.provider && <> <button type="button" onClick={() => onSetUp(issue.provider)}>Set it up</button></>}</p>)}
    </li>)}</ul>}
  </section>;
}
