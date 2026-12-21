import { summarySpendLabel } from './ledger-model.mjs';

// Budget meter for the run header and Native status bar: warning from half the limit, danger from 90%.
export function budgetMeter(run) {
  if (!run || run.budgetUsd == null) return null;
  const limit = Number(run.budgetUsd);
  if (limit === 0 && run.spentUsd == null) return { label: 'Cost unknown', inFooter: true, level: 'ok', ratio: null };
  if (limit === 0 && Number(run.spentUsd) === 0) return { label: 'Local · no charge', inFooter: true, level: 'ok', ratio: null };
  if (run.spentUsd == null) return { label: 'Price unknown / ' + summarySpendLabel(run.budgetUsd), level: 'ok', ratio: null };
  const ratio = limit > 0 ? Number(run.spentUsd) / limit : 1;
  return { label: summarySpendLabel(run.spentUsd) + ' / ' + summarySpendLabel(run.budgetUsd), ratio,
    level: ratio >= 0.9 ? 'danger' : ratio >= 0.5 ? 'warning' : 'ok' };
}

export function crewCount(run) {
  const agents = run?.agents?.length || 0;
  const writers = run?.agents?.filter(agent => agent.writes).length || 0;
  return agents + (agents === 1 ? ' agent' : ' agents') + ' · ' + writers + (writers === 1 ? ' writer' : ' writers');
}

const providerNames = { ollama: 'Ollama', openai: 'OpenAI', anthropic: 'Anthropic', gemini: 'Gemini', google: 'Gemini', openrouter: 'OpenRouter',
  deepseek: 'DeepSeek', moonshot: 'Kimi', codex: 'Codex', 'claude-code': 'Claude Code', acp: 'ACP' };
export const providerName = provider => providerNames[provider] || provider;

// How many items fit, keeping order and dropping from the right; `more` is the width of the overflow button.
export function fitCount(widths, available, more) {
  const total = widths.reduce((sum, width) => sum + width, 0);
  if (total <= available) return widths.length;
  let used = more, count = 0;
  for (const width of widths) { if (used + width > available) break; used += width; count++; }
  return count;
}

const LOCAL = new Set(['ollama']);
// v0.3 (RD-04): a dot and a name per connection; a reachable local provider also says how many models it has.
export function healthLabel(item) {
  const name = providerName(item.provider);
  if (!LOCAL.has(item.provider) || !item.reachable || !(item.modelCount > 0)) return name;
  return `${name} · ${item.modelCount} ${item.modelCount === 1 ? 'model' : 'models'}`;
}
// Shown only when every connection is local, so no run can charge anything.
export const allLocal = health => health.state === 'ready' && health.connections.length > 0
  && health.connections.every(item => LOCAL.has(item.provider));
