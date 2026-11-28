// Source excerpts come from owner-authored journal events. Agent text can cite an
// excerpt, but it cannot create one by repeating its own claim.
const locators = /\[(row|file|query):([^\]\r\n]{1,240})\]|((?:'(?:[^'\r\n]|''){1,80}'|[A-Za-z_][\w.]{0,80})!\$?[A-Za-z]{1,3}\$?[1-9]\d{0,6})\b/gi;
const role = (actor, names) => actor.toLowerCase().split(/[-_ ]/).some(part => names.includes(part));

function rowKey(label) {
  const separator = label.lastIndexOf('!');
  const sheet = label.slice(0,separator+1).replace(/^'((?:[^']|'')+)'!$/, (_, name) => name.replaceAll("''", "'")+'!');
  return (sheet + label.slice(separator+1).replaceAll('$','')).toLowerCase();
}

function references(text) {
  return Array.from(text.matchAll(locators), match => {
    const type = match[1]?.toLowerCase() || 'row';
    const label = (match[2] || match[3]).trim();
    return {key:type + ':' + (type === 'row' ? rowKey(label) : label), type, label,
      end:match.index + match[0].length, tagged:!!match[1]};
  });
}

const sentences = new Intl.Segmenter('en', {granularity:'sentence'});

function splitClaims(line) {
  // Preserve quoted sheet names and punctuation inside a source label during sentence segmentation.
  const masked = line.replace(locators, match => 'x'.repeat(match.length));
  return Array.from(sentences.segment(masked), s => line.slice(s.index, s.index+s.segment.length).trim());
}

function documentText(text, strategy) {
  if (!strategy) return text;
  const lines = text.trimEnd().split(/\r?\n/);
  const tail = lines.at(-1).trim();
  if (tail === 'Huddle complete' || (strategy === 'model-selected' && /^Next speaker: [a-z0-9][a-z0-9-]{0,63}$/.test(tail))) lines.pop();
  return lines.join('\n').trimEnd();
}

export function briefingFor(history, selectedKey) {
  const replies = history.rows.filter(row => row.kind === 'message' && row.actorKind === 'agent' && row.complete && history.successfulTurns.has(row.turnId))
    .map(row => ({...row,text:documentText(row.text,history.huddleStrategy)})).filter(row => row.text.trim());
  const reply = replies.find(row => row.key === selectedKey) || replies.findLast(row => role(row.actor,['editor'])) || replies.at(-1);
  if (!reply) return null;
  const sources = new Map();
  for (const row of history.rows) {
    if (row.kind !== 'user' || row.actorKind !== 'user') continue;
    for (const line of row.text.split(/\r?\n/)) {
      for (const ref of references(line)) {
        const tail = line.slice(ref.end).trim();
        if (!tail || (!ref.tagged && !/^(?:=|:|\bis\b)\s*\S/i.test(tail))) continue;
        const quote = line.trim();
        const prior = sources.get(ref.key);
        if (prior === undefined) sources.set(ref.key,{type:ref.type,label:ref.label,quote,seq:row.seq});
        else if (prior && prior.quote !== quote) sources.set(ref.key,null);
      }
    }
  }
  // Resolve a shorthand cell only if the owner's excerpts establish one sheet for it.
  const cells = new Map();
  for (const key of sources.keys()) {
    if (!key.startsWith('row:') || !key.includes('!')) continue;
    const cell = key.slice(key.lastIndexOf('!') + 1);
    cells.set(cell,cells.has(cell) ? null : key);
  }
  function citations(text) {
    const refs = references(text);
    const masked = text.replace(locators, match => ' '.repeat(match.length));
    for (const match of masked.matchAll(/(?<![\w$])\$?([a-z]{1,3})\$?([1-9]\d{0,6})\b/gi)) {
      const id = (match[1]+match[2]).toLowerCase();
      // Q1–Q4 commonly denote reporting periods. Treat them as cells in a cell context.
      if (/^q[1-4]$/.test(id) && !cells.has(id) && !match[0].includes('$') && !/\bcells?\b/i.test(text)) continue;
      refs.push({key:cells.get(id) || 'unresolved:'+id,label:match[0]});
    }
    // Two endpoint excerpts cannot support a claim about every row in a range.
    const untagged = text.replace(/\[(?:row|file|query):[^\]\r\n]+\]/gi, '');
    for (const range of untagged.matchAll(/(?:'(?:[^'\r\n]|'')+'!|[\w.]+!)?\$?[a-z]{1,3}\$?[1-9]\d*:\$?[a-z]{1,3}\$?[1-9]\d*\b/gi)) {
      refs.push({key:'row:'+rowKey(range[0]),label:range[0]});
    }
    return refs;
  }
  const objections = replies.filter(row => row !== reply && role(row.actor,['skeptic','reviewer']))
    .map(row => ({author:row.actor,text:row.text,seq:row.seq,refs:new Set(citations(row.text).map(ref=>ref.key))}));
  const matchedObjections = new Set();
  const claims = reply.text.split(/\r?\n/).flatMap(splitClaims).filter(Boolean).map(text => {
    const refs = new Map(citations(text).map(ref=>[ref.key,ref]));
    const matches = [], missing = [];
    for (const ref of refs.values()) {
      const source = sources.get(ref.key);
      if (source) matches.push(source);
      else missing.push(ref.label);
    }
    const margin = objections.filter(obj => [...refs.keys()].some(key=>obj.refs.has(key)));
    margin.forEach(obj=>matchedObjections.add(obj));
    return {text,sources:matches,missing,objections:margin.map(({author,text,seq})=>({author,text,seq}))};
  });
  return {key:reply.key,author:reply.actor,choices:replies.map(row=>({key:row.key,author:row.actor,seq:row.seq})),claims,
    objections:objections.filter(o=>!matchedObjections.has(o)).map(({author,text,seq})=>({author,text,seq})),
    unsupported:claims.filter(c=>!c.sources.length || c.missing.length).length};
}

export async function reviewDigest({key,author,claims,objections}) {
  const bytes = new TextEncoder().encode(JSON.stringify([key,author,claims,objections]));
  const digest = new Uint8Array(await crypto.subtle.digest('SHA-256',bytes));
  return Array.from(digest,b=>b.toString(16).padStart(2,'0')).join('');
}
