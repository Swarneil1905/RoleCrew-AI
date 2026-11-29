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
function usdUnits(amount) {
  const [whole, fraction = ''] = amount.split('.');
  return BigInt(whole) * usdScale + BigInt(fraction.padEnd(9, '0'));
}

export function spendLabel(total) {
  if (!total.priced) return 'Price unknown';
  const fraction = String(total.usd % usdScale).padStart(9, '0').replace(/0+$/, '').padEnd(2, '0');
  const label = '$' + String(total.usd / usdScale) + '.' + fraction;
  return total.unpriced ? label + ' + unpriced usage' : label;
}

// Mirrors LedgerService.StallLimit in the core: the run stops for the owner at the third stall in a row.
export const stallLimit = 3;
export const stallLabel = stalls => stalls + ' of ' + stallLimit;

export function summarySpendLabel(usd) {
  return usd == null ? 'Price unknown' : spendLabel({ priced: 1, usd: usdUnits(usd) });
}

export class LedgerModel {
  sections = new Map();
  plan = [];
  statuses = new Map();
  stalls = 0;
  spend = new Map();
  revision = 0;

  decisionRecords = [];

  get facts() { return this.sections.get('facts') || []; }
  get decisions() { return this.sections.get('decisions') || []; }

  update({section, op, value}, {actor, at} = {}) {
    if (!['plan', 'progress', 'facts', 'decisions'].includes(section)) return;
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
