// The journal stores plan and progress records as JSON text alongside older free-text entries.
function record(value) {
  try { return JSON.parse(value); } catch { return null; }
}

const stepStates = new Set(['pending','working','done','blocked']);
function validProgress(p) {
  return Array.isArray(p?.steps) && p.steps.every(s => typeof s?.id === 'string' && stepStates.has(s.status)) &&
    Number.isInteger(p.stallCount) && p.stallCount >= 0 && Number.isInteger(p.replans) && p.replans >= 0;
}

const usdScale = 1_000_000_000n;
export function usdUnits(amount) {
  const [whole, fraction = ''] = amount.split('.');
  return BigInt(whole) * usdScale + BigInt(fraction.padEnd(9, '0'));
}

export function spendLabel(total) {
  if (!total.priced) return 'Price unknown';
  const fraction = String(total.usd % usdScale).padStart(9, '0').replace(/0+$/, '').padEnd(2, '0');
  const label = '$' + String(total.usd / usdScale) + '.' + fraction;
  return total.unpriced ? label + ' + unpriced usage' : label;
}

// Mirrors LedgerService.StallLimit and RecordRound in the core. The third stall in a row makes the lead re-plan and resets
// the count; the third stall after that re-plan asks the owner. `replans` (0 or 1) in the progress record says which is next.
export const stallLimit = 3;
export const nextStallAction = replans => replans > 0 ? 'ask' : 'replan';

// Who wrote a ledger entry, from its event actor. Agents' writes carry the authenticated agent; RoleCrew's own entries
// (stall decisions) carry system/rolecrew. Older journals stamped both as system/ledger, so those name no author.
export function ledgerAuthor(actor) {
  if (actor?.kind === 'agent' && actor.id) return actor.id;
  if (actor?.kind === 'user') return 'You';
  if (actor?.kind === 'system' && actor.id === 'rolecrew') return 'RoleCrew';
  return null;
}
export const stallLabel = stalls => stalls + ' of ' + stallLimit;

// A run's spend for headers and lists. A run with a $0 budget only uses local models (QA-07), so it is free even while a turn is still open.
export function runSpendLabel(run) {
  if (run.budgetUsd != null && Number(run.budgetUsd) === 0 && Number(run.spentUsd ?? 0) === 0) return 'Free, local';
  return summarySpendLabel(run.spentUsd);
}

export function summarySpendLabel(usd) {
  return usd == null ? 'Price unknown' : spendLabel({ priced: 1, usd: usdUnits(usd) });
}

export class LedgerModel {
  sections = new Map();
  plan = [];
  statuses = new Map();
  stalls = 0;
  replans = 0;
  goals = []; // Recorded goal revisions, oldest first: {text, actor, at}.
  spend = new Map();
  revision = 0;

  decisionRecords = [];

  get facts() { return this.sections.get('facts') || []; }
  get decisions() { return this.sections.get('decisions') || []; }
  get goal() { return this.goals.at(-1)?.text; }

  update({section, op, value}, {actor, at} = {}) {
    if (!['goal', 'plan', 'progress', 'facts', 'decisions'].includes(section)) return;
    if (section === 'goal') {
      if (op === 'set' && value) this.goals = [...this.goals, {text: value, actor, at}];
      this.revision++;
      return;
    }
    if (section === 'decisions') {
      // Who recorded a decision and when come from its event; the text alone is what the journal stores.
      if (op === 'set') this.decisionRecords = [{text: value, actor, at}];
      else if (op === 'remove') this.decisionRecords = this.decisionRecords.filter(record => record.text !== value);
      else this.decisionRecords = [...this.decisionRecords, {text: value, actor, at}];
    }
    const previous = this.sections.get(section) || [];
    const values = op === 'set' ? [value] : op === 'remove'
      ? previous.filter(entry => entry !== value) : [...previous, value];
    this.sections.set(section, values);
    if (section === 'plan') {
      this.plan = values.map(record).filter(item => typeof item?.id === 'string' && typeof item?.text === 'string' &&
        (item.owner == null || typeof item.owner === 'string'));
    }
    if (section === 'progress') {
      const current = values.map(record).findLast(validProgress);
      this.statuses = new Map((current?.steps || []).map(step => [step.id, step.status]));
      this.stalls = current?.stallCount || 0;
      this.replans = current?.replans || 0;
    }
    this.revision++;
  }

  receipt(agent, receipt) {
    const total = this.spend.get(agent) || {usd:0n, priced:0, unpriced:0, tokens:0n};
    total.tokens += BigInt(receipt.tokensIn) + BigInt(receipt.tokensOut);
    if (receipt.priceStatus === 'known' && receipt.usd != null) {
      total.usd += usdUnits(receipt.usd);
      total.priced++;
    } else {
      total.unpriced++;
    }
    this.spend.set(agent, total);
    this.revision++;
  }
}
