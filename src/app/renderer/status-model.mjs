import { summarySpendLabel } from './ledger-model.mjs';

// Budget meter for the status bar: warning from half the limit, danger from 90%.
export function budgetMeter(run) {
  if (!run || run.budgetUsd == null) return null;
  const limit = Number(run.budgetUsd);
  if (limit === 0 && Number(run.spentUsd ?? 0) === 0) return { label: 'Local · no charge', level: 'ok', ratio: null };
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
