import React, {useEffect, useMemo, useState} from 'react';
import {briefingFor, reviewDigest} from './briefing-model.mjs';
import './briefing.css';

function Objections({items}) {
  return items.map(o => <blockquote key={o.seq}><strong>{o.author}</strong><p>{o.text}</p></blockquote>);
}

export function Briefing({history, revision, runId, ready, close}) {
  const [choice, choose] = useState('');
  const doc = useMemo(()=>briefingFor(history,choice),[history,choice,revision]);
  const [fingerprint,setFingerprint] = useState(null);
  useEffect(() => {
    let active = true;
    if (doc) reviewDigest(doc).then(hash=>{if(active) setFingerprint({doc,hash});},()=>{if(active) setFingerprint(null);});
    return () => {active=false;};
  }, [doc]);
  const hash = fingerprint?.doc === doc ? fingerprint.hash : null;
  return <section className="briefing" aria-label="Briefing document">
    <header><h2>Briefing</h2><button onClick={close}>Back to conversation</button></header>
    {!doc ? <p>No completed agent reply yet.</p> : <>
      <label>Draft <select value={doc.key} onChange={e=>choose(e.target.value)}>
        {doc.choices.map(c=><option key={c.key} value={c.key}>{c.author} · event {c.seq}</option>)}
      </select></label>
      <BriefingReview key={hash || doc.key} doc={doc} runId={runId} hash={hash} ready={ready}/>
    </>}
  </section>;
}

function BriefingReview({doc,runId,hash,ready}) {
  const [current,select] = useState(0);
  const [checked,setChecked] = useState(new Set());
  const [ack,acknowledge] = useState(false);
  const [problem,setProblem] = useState('');
  const storageKey = 'rolecrew.briefing.' + runId + '.' + doc.key;
  const [accepted,setAccepted] = useState(() => {
    try { return !!hash && localStorage.getItem(storageKey) === hash; } catch { return false; }
  });
  const claim = doc.claims[current] || doc.claims[0];
  const eligible = ready && hash && !doc.unsupported && checked.size === doc.claims.length && (!doc.objections.length || ack);
  function accept() {
    if (!eligible) return;
    try { localStorage.setItem(storageKey,hash); setAccepted(true); }
    catch { setProblem('Could not save this review on this device.'); }
  }
  return <><div className="briefing-grid">
    <article aria-label="Claims">{doc.claims.map((c,i)=><div className="briefing-claim" key={i}>
      <button type="button" aria-pressed={current===i} onClick={()=>select(i)}>
        <span>{c.text}</span>
          <small>{!c.sources.length || c.missing.length ? 'Evidence needed' : c.sources.length + (c.sources.length === 1 ? ' source' : ' sources')}</small>
      </button>
      <Objections items={c.objections}/>
    </div>)}</article>
    <aside aria-label="Evidence panel"><h3>Evidence</h3>
      {claim.sources.map(source=><details open key={source.type+source.label}><summary>{source.type} · {source.label}</summary>
        <p>{source.quote}</p><small>Owner’s recorded excerpt · event {source.seq}</small></details>)}
      {!!claim.missing.length && <p role="status">Missing or conflicting source: {claim.missing.join(', ')}</p>}
      {!claim.sources.length && <p>No matching owner-supplied evidence for this claim.</p>}
      {!claim.sources.length && <details><summary>How to cite a source</summary>
        <p>In the run instructions, include an excerpt such as <code>Sales!D7 = 120</code>, <code>[file: returns.csv] two refunds</code>,
          or <code>[query: March totals] net 100</code>. Ask the crew to cite that same source in its findings.</p>
      </details>}
      {!accepted && !!claim.sources.length && !claim.missing.length && <label><input type="checkbox" checked={checked.has(current)} onChange={e=>{
        const next=new Set(checked); if(e.target.checked) next.add(current); else next.delete(current); setChecked(next);
      }}/> I checked this claim against its evidence and objections.</label>}
    </aside></div>
    {!!doc.objections.length && <section aria-label="Document objections"><h3>Document objections</h3><Objections items={doc.objections}/>
      {!accepted && <label><input type="checkbox" checked={ack} onChange={e=>acknowledge(e.target.checked)}/> I reviewed these objections.</label>}</section>}
    <footer>{doc.unsupported > 0 && <span>{doc.unsupported} {doc.unsupported===1?'claim needs':'claims need'} evidence.</span>}
      {accepted ? <strong>Accepted on this device</strong> : <button disabled={!eligible} onClick={accept}>Accept briefing</button>}
      {problem && <span role="alert">{problem}</span>}</footer>
  </>;
}
