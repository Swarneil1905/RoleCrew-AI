import React from 'react';
import { ModelPicker } from '../../design/ModelPicker.jsx';
import { fieldIssues, modelPatch, numberValue, pickerValue } from './crew-fields.mjs';

function Issues({ issues }) {
  return issues.map(issue => <p key={issue.path + issue.message} role="alert" className="error crew-issue">{issue.message} {issue.fix}</p>);
}

const NumberField = ({ label, member, path, field, issues, patch, integer, step, placeholder }) =>
  <label>{label}<input aria-label={label} type="number" min="0" step={step} placeholder={placeholder} value={member[field] ?? ''}
    aria-invalid={fieldIssues(issues, path, field).length > 0 || undefined}
    onChange={e => { const value = numberValue(e.target.value, integer); if (value !== null) patch(path, { [field]: value }); }} />
    <Issues issues={fieldIssues(issues, path, field)} /></label>;

export function MemberFields({ member, path, models, providers, issues, patch, onSetUp }) {
  const set = (field, value) => patch(path, { [field]: value === '' ? undefined : value });
  const at = field => fieldIssues(issues, path, field);
  const usesModel = !['acp', 'codex'].includes(member.runtime);
  return <>
    <label>Runtime<select aria-label="Runtime" value={member.runtime || ''} onChange={e => set('runtime', e.target.value)}>
      <option value="">Default (Ollama)</option><option value="ollama">Ollama</option><option value="model">Cloud model</option>
      <option value="codex">Codex app-server</option><option value="acp">ACP</option></select><Issues issues={at('runtime')} /></label>
    {usesModel ? <div className="crew-picker"><ModelPicker label="Model" models={models} providers={providers} onSetUp={onSetUp}
      value={pickerValue(member)} onChange={model => patch(path, modelPatch(model))} /><Issues issues={at('model')} /></div>
      : <small>The local run launcher currently supports Ollama. You can rehearse this configuration with fake agents.</small>}
    <label>Write access<select aria-label="Write access" value={member.access || 'read'} onChange={e => set('access', e.target.value)}>
      <option value="read">Read only</option><option value="write">Writer</option></select><Issues issues={at('access')} /></label>
    <label>Worktree<input aria-label="Worktree" placeholder="main" value={member.worktree ?? ''} onChange={e => set('worktree', e.target.value)} />
      <Issues issues={at('worktree')} /></label>
    <div className="crew-pair">
      <NumberField label="Budget per run (USD)" member={member} path={path} field="budgetUsd" issues={issues} patch={patch}
        step="0.01" placeholder="No limit" />
      <NumberField label="Budget per run (tokens)" member={member} path={path} field="budgetTokens" issues={issues} patch={patch}
        integer step="1000" placeholder="No limit" />
    </div>
    <NumberField label="Max turns" member={member} path={path} field="maxTurns" issues={issues} patch={patch} integer step="1" placeholder="No limit" />
    <label>Ask me before<select aria-label="Ask me before" value={member.askBefore || ''} onChange={e => set('askBefore', e.target.value)}>
      <option value="">Use the crew setting</option><option value="watch-only">Watch only</option>
      <option value="approve-key-steps">Key steps</option><option value="approve-everything">Everything</option></select></label>
    <small>Budgets, max turns and Ask me before are saved in the crew file. Runs do not apply them yet.</small>
    <label>Instructions<textarea aria-label="Instructions" rows={6} className="crew-instructions" value={member.instructions || ''}
      onChange={e => set('instructions', e.target.value)} /></label>
  </>;
}
