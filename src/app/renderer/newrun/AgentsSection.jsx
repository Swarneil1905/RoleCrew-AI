import React from 'react';
import { ModelPicker } from '../../design/ModelPicker.jsx';

// Each member with its model. Choosing one here changes this run only; the crew file is not touched.
export function AgentsSection({ card, rows, models, providers, fallback, onFallback, onPick, onSetUp, issues }) {
  const single = card.members.length === 1 && card.id === '';
  return <section aria-labelledby="nr-agents"><h2 id="nr-agents">{single ? 'Model' : 'Agents'}</h2>
    {(single || rows.some(row => !row.value)) && <ModelPicker label={single ? 'Model' : 'Default model'} models={models} providers={providers}
      value={fallback && { connectionId: fallback.connectionId, modelId: fallback.modelId }} onChange={onFallback} onSetUp={onSetUp} />}
    {!single && <ul className="nr-agents">{rows.map(row => <li key={row.agent}>
      <span><strong>{row.agent}</strong> <small>{row.main ? 'main agent' : row.writer ? 'writes' : 'read only'}</small></span>
      <ModelPicker label={`Model for ${row.agent}`} models={models} providers={providers} value={row.value} onSetUp={onSetUp}
        onChange={model => onPick(row.agent, model)} />
      {issues.filter(issue => issue.agent === row.agent).map(issue => <p role="alert" className="error" key={issue.text}>{issue.text}
        {issue.provider && <> <button type="button" onClick={() => onSetUp(issue.provider)}>Set it up</button></>}</p>)}
    </li>)}</ul>}
  </section>;
}
