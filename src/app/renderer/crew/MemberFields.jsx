import React from 'react';
import { ModelPicker } from '../../design/ModelPicker.jsx';
import { fieldIssues, modelPatch, pickerValue } from './crew-fields.mjs';

function Issues({ issues }) {
  return issues.map(issue => <p key={issue.path + issue.message} role="alert" className="error crew-issue">{issue.message} {issue.fix}</p>);
}

export function MemberFields({ member, path, models, providers, issues, patch, onSetUp, fallback = '' }) {
  const set = (field, value) => patch(path, { [field]: value === '' ? undefined : value });
  const at = field => fieldIssues(issues, path, field);
  const usesModel = !['acp', 'codex'].includes(member.runtime);
  return <>
    <label>Runtime<select aria-label="Runtime" value={member.runtime || ''} onChange={e => set('runtime', e.target.value)}>
      <option value="">Default (Ollama)</option><option value="ollama">Ollama</option><option value="model">Cloud model</option>
      <option value="codex">Codex app-server</option><option value="acp">ACP</option></select><Issues issues={at('runtime')} /></label>
    {usesModel ? <div className="crew-picker"><ModelPicker label="Model" models={models} providers={providers} onSetUp={onSetUp}
      value={pickerValue(member)} onChange={model => patch(path, modelPatch(model))}
      placeholder={fallback ? 'Crew default: ' + fallback : 'Choose a model'} /><Issues issues={at('model')} /></div>
      : <small>The local run launcher currently supports Ollama. You can rehearse this configuration with fake agents.</small>}
    <label>Write access<select aria-label="Write access" value={member.access || 'read'} onChange={e => set('access', e.target.value)}>
      <option value="read">Read only</option><option value="write">Writer</option></select><Issues issues={at('access')} /></label>
    <label>Worktree<input aria-label="Worktree" placeholder="main" value={member.worktree ?? ''} onChange={e => set('worktree', e.target.value)} />
      <Issues issues={at('worktree')} /></label>
    <label>Instructions<textarea aria-label="Instructions" rows={6} className="crew-instructions" value={member.instructions || ''}
      onChange={e => set('instructions', e.target.value)} /></label>
  </>;
}
