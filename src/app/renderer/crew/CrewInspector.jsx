import React from 'react';

export function CrewInspector({ data, member, path, members, setValue, change }) {
  return <section className="crew-inspector" aria-label="Inspector"><h2>Inspector</h2>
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
    <label>Crew token budget<input aria-label="Crew token budget" type="number" min="1" step="1" placeholder="16000"
      value={data.maxTokens ?? ''} onChange={e => setValue(['maxTokens'], e.target.value === '' ? '' : Number(e.target.value))} /></label>
    {member && <><h3>{member.agent}{path[0] === 'main' && <span className="crew-kind">main agent</span>}</h3>
      <label>Runtime<select aria-label="Runtime" value={member.runtime || ''} onChange={e => setValue([...path, 'runtime'], e.target.value)}>
        <option value="">Default (Ollama)</option><option value="ollama">Ollama</option>
        <option value="codex">Codex app-server</option><option value="acp">ACP</option></select></label>
      {['acp', 'codex'].includes(member.runtime)
        && <small>The local run launcher currently supports Ollama. You can rehearse this configuration with fake agents.</small>}
      <label>Write access<select aria-label="Write access" value={member.access || 'read'}
        onChange={e => setValue([...path, 'access'], e.target.value)}>
        <option value="read">Read only</option><option value="write">Writer</option></select></label>
      <label>Worktree<input aria-label="Worktree" placeholder="main" value={member.worktree ?? ''}
        onChange={e => setValue([...path, 'worktree'], e.target.value)} /></label>
      <label>Instructions<textarea aria-label="Instructions" rows={6} className="crew-instructions" value={member.instructions || ''}
        onChange={e => setValue([...path, 'instructions'], e.target.value)} /></label>
    </>}
  </section>;
}
