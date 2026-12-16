import React, { useEffect, useState } from 'react';
import { MemberFields } from './MemberFields.jsx';
import { checksFromText, fieldIssues, numberValue } from './crew-fields.mjs';

export function CrewInspector({ data, member, path, members, models, providers, issues, setValue, patch, onSetUp, onMakeMain, onRemove,
  fallback }) {
  const [checks, setChecks] = useState((data.checks || []).join('\n'));
  const saved = (data.checks || []).join('\n');
  useEffect(() => { if (checksFromText(checks).join('\n') !== saved) setChecks(saved); }, [saved]);
  const crewNumber = (field, text, integer) => { const value = numberValue(text, integer); if (value !== null) setValue([field], value ?? ''); };
  // One subject at a time: the selected agent, or the crew when nothing on the canvas is selected (UI-42).
  if (member) return <section className="crew-inspector" aria-label="Inspector">
    <h2>{member.agent}{path[0] === 'main' && <span className="crew-kind">main agent</span>}</h2>
    {path[0] !== 'main' && (onMakeMain || onRemove) && <div className="crew-inspector-actions">
      {onMakeMain && <button type="button" onClick={() => onMakeMain(member.agent)}>Make main agent</button>}
      {onRemove && <button type="button" onClick={() => onRemove(member.agent)}>Remove from crew</button>}</div>}
    <MemberFields member={member} path={path} models={models} providers={providers} issues={issues} patch={patch} onSetUp={onSetUp}
      fallback={fallback} /></section>;
  return <section className="crew-inspector" aria-label="Inspector"><h2>Crew settings</h2>
    {data.mode === 'huddle' && <>
      <label>Speaker selection<select aria-label="Speaker selection"
        value={data.speakerSelection ?? ''} onChange={e => setValue(['speakerSelection'], e.target.value)}>
        <option value="">Default (round robin)</option><option value="round-robin">Round robin</option>
        <option value="rule-based">Rule based (first mention)</option><option value="model-selected">Model selected</option>
      </select></label>
      <label>Who can complete the huddle<select aria-label="Who can complete the huddle"
        value={data.completionAgent ?? ''} onChange={e => setValue(['completionAgent'], e.target.value)}>
        <option value="">Any member</option>
        {data.completionAgent && !members.some(m => m.agent === data.completionAgent) && <option
          value={data.completionAgent}>{data.completionAgent} (removed from roster)</option>}
        {members.filter(m => m.agent).map(m => <option key={m.agent} value={m.agent}>{m.agent}</option>)}
      </select></label>
      <label>Maximum rounds<input aria-label="Maximum rounds" type="number" min="1" max="100" step="1"
        placeholder="1" value={data.maxRounds ?? ''}
        onChange={e => setValue(['maxRounds'], e.target.value === '' ? '' : Number(e.target.value))} /></label></>}
    <label>Autonomy<select aria-label="Autonomy" value={data.autonomy || 'approve-key-steps'} onChange={e => setValue(['autonomy'], e.target.value)}>
      <option value="watch-only">Watch only</option><option value="approve-key-steps">Approve key steps</option>
      <option value="approve-everything">Approve everything</option></select></label>
    <div className="crew-pair">
      <label>Crew token budget<input aria-label="Crew token budget" type="number" min="1" step="1" placeholder="16000"
        value={data.maxTokens ?? ''} onChange={e => setValue(['maxTokens'], e.target.value === '' ? '' : Number(e.target.value))} /></label>
      <label>Crew budget (USD)<input aria-label="Crew budget (USD)" type="number" min="0" step="0.01" placeholder="No limit"
        value={data.budgetUsd ?? ''} onChange={e => crewNumber('budgetUsd', e.target.value)} /></label></div>
    <label>Checks to run before accept<textarea aria-label="Checks to run before accept" rows={3} className="crew-instructions"
      placeholder="One command per line, like dotnet test" value={checks}
      onChange={e => { setChecks(e.target.value); const lines = checksFromText(e.target.value); setValue(['checks'], lines.length ? lines : ''); }} />
      {fieldIssues(issues, [], 'checks').map(issue => <p key={issue.message} role="alert" className="error crew-issue">{issue.message} {issue.fix}</p>)}</label>
  </section>;
}
