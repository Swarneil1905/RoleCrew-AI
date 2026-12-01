export function traceRows(spans) {
  const ids = new Set(spans.map(span => span.spanId));
  const children = new Map();
  for (const span of [...spans].sort((a,b) => Date.parse(a.startedAt) - Date.parse(b.startedAt))) {
    const parent = ids.has(span.parentSpanId) ? span.parentSpanId : null;
    if (!children.has(parent)) children.set(parent, []);
    children.get(parent).push(span);
  }
  const rows = [];
  const stack = (children.get(null) || []).map(span => ({span, depth:0})).reverse();
  while (stack.length) {
    const row = stack.pop();
    rows.push(row);
    const nested = children.get(row.span.spanId) || [];
    for (let i=nested.length-1; i>=0; i--) stack.push({span:nested[i], depth:row.depth+1});
  }
  return rows;
}

export function spanTiming(span, first, last) {
  const start = Date.parse(span.startedAt);
  const duration = span.endedAt ? Math.max(0, Date.parse(span.endedAt) - start) : null;
  const scale = Math.max(1, last - first);
  return {offset:100 * (start-first) / scale, width:100 * (duration ?? (last-start)) / scale, duration};
}

export async function readTrace(client, runId, signal) {
  const spans = new Map();
  let afterSeq = 0;
  do {
    const page = await client.request('inspector.spans', afterSeq ? {runId, afterSeq} : {runId});
    if (signal.aborted) return [];
    for (const span of page.spans) {
      const prior = spans.get(span.spanId);
      spans.set(span.spanId, prior
        ? {...span, events:[...(prior.events || []), ...(span.events || []).filter(e => e.seq > afterSeq)]}
        : span);
    }
    if (page.nextSeq == null) break;
    if (!Number.isSafeInteger(page.nextSeq) || page.nextSeq <= afterSeq) throw new Error('The trace cursor did not advance.');
    afterSeq = page.nextSeq;
  } while (!signal.aborted);
  return [...spans.values()];
}

export function traceRange(spans) {
  let first = Infinity;
  let last = -Infinity;
  for (const span of spans) {
    const start = Date.parse(span.startedAt);
    first = Math.min(first, start);
    last = Math.max(last, span.endedAt ? Date.parse(span.endedAt) : start);
    for (const event of span.events || []) last = Math.max(last, Date.parse(event.at));
  }
  return [first,last];
}

export function traceRefresh(client, runId, publish, reportError) {
  const controller = new AbortController();
  let loading = false;
  let pending = false;
  async function request() {
    if (controller.signal.aborted) return;
    if (loading) { pending = true; return; }
    loading = true;
    do {
      pending = false;
      try {
        const spans = await readTrace(client, runId, controller.signal);
        if (!controller.signal.aborted) publish(spans);
      } catch (error) {
        if (!controller.signal.aborted) reportError(error);
      }
    } while (pending && !controller.signal.aborted);
    loading = false;
  }
  return {request, stop: () => controller.abort()};
}

// Rows to show when some spans are collapsed: traceRows order, skipping every descendant of a collapsed span.
export function visibleRows(rows, collapsed) {
  const result = [];
  let hideBelow = Infinity;
  for (const row of rows) {
    if (row.depth > hideBelow) continue;
    hideBelow = collapsed.has(row.span.spanId) ? row.depth : Infinity;
    result.push(row);
  }
  return result;
}

export function parentsOf(rows) {
  const children = new Set(), parent = new Map(), stack = [];
  for (const row of rows) {
    stack.length = row.depth;
    if (row.depth) { parent.set(row.span.spanId, stack[row.depth - 1]); children.add(stack[row.depth - 1]); }
    stack[row.depth] = row.span.spanId;
  }
  return { children, parent };
}

const attrs = span => Object.fromEntries((span.attributes || []).map(({ key, value }) => [key, value]));
const scale = 1_000_000_000n;
const units = amount => {
  const [whole, fraction = ''] = String(amount).split('.');
  return BigInt(whole) * scale + BigInt(fraction.padEnd(9, '0').slice(0, 9));
};

// The six header stats. Usage and cost come from model calls (chat spans) so a turn's totals are not counted twice.
export function traceStats(spans, run) {
  const [first, last] = traceRange(spans);
  const turns = spans.filter(span => span.name === 'invoke_agent');
  const agents = new Set(turns.map(span => attrs(span)['gen_ai.agent.name'] || attrs(span)['gen_ai.agent.id']).filter(Boolean));
  const metered = spans.filter(span => span.name === 'chat');
  const usage = metered.length ? metered : spans;
  const tokens = usage.reduce((sum, span) => sum + (Number(attrs(span)['gen_ai.usage.input_tokens']) || 0)
    + (Number(attrs(span)['gen_ai.usage.output_tokens']) || 0), 0);
  const priced = usage.map(span => attrs(span)['rolecrew.cost.usd']).filter(value => value != null);
  let cost = null;
  if (priced.length) {
    const total = priced.reduce((sum, value) => sum + units(value), 0n);
    const fraction = String(total % scale).padStart(9, '0').replace(/0+$/, '').padEnd(2, '0');
    cost = '$' + (total / scale) + '.' + fraction + (priced.length < usage.length ? ' + unpriced' : '');
  }
  return { duration: Number.isFinite(first) && spans.length ? last - first : null, turns: turns.length, agents: agents.size, tokens,
    cost, approvals: run?.pendingApprovals ?? 0 };
}
