import { contextLabel, priceLabel } from '../renderer/models/models-model.mjs';

// Rendering 500 OpenRouter models at once is slow, so the list shows the best matches first and says how many are left.
export const maxShown = 100;

// providers: [{ id, name, configured }] in display order. models: the enabled-or-not rows from models.list.
// Returns the groups to draw and the flat list of keyboard stops (models first, then the "Set up" rows at the bottom).
export function buildOptions(models, providers, query = '') {
  const needle = query.trim().toLowerCase();
  const names = new Map(providers.map(provider => [provider.id, provider.name]));
  const matches = models.filter(m => m.enabled !== false && !m.embeddingsOnly
    && (!needle || `${m.name} ${m.modelId} ${names.get(m.connectionId) ?? m.provider}`.toLowerCase().includes(needle)));
  const shown = matches.slice(0, maxShown);
  const groups = providers.filter(p => p.configured).map(provider => ({ provider,
    options: shown.filter(m => m.connectionId === provider.id).map(m => optionFor(m)) })).filter(group => group.options.length);
  const setup = providers.filter(p => !p.configured && (!needle || p.name.toLowerCase().includes(needle)))
    .map(provider => ({ kind: 'setup', key: 'setup:' + provider.id, provider, label: 'Set up ' + provider.name }));
  const items = [...groups.flatMap(group => group.options), ...setup];
  return { groups, setup, items, hidden: matches.length - shown.length, total: matches.length };
}

function optionFor(model) {
  const price = priceLabel(model);
  return { kind: 'model', key: model.connectionId + '/' + model.modelId, model, label: model.name,
    context: model.contextWindow > 0 ? contextLabel(model.contextWindow) : 'Context unknown', tools: model.supportsTools === true, vision: model.supportsVision === true,
    price: model.location === 'local' ? 'Free, local' : price.known ? `${price.input} in, ${price.output} out per million` : 'Price unknown' };
}

// Arrow keys wrap, Home and End jump. Returns the new active index, or -1 when there is nothing to move to.
export function moveActive(active, key, count) {
  if (count === 0) return -1;
  if (key === 'Home') return 0;
  if (key === 'End') return count - 1;
  if (key === 'ArrowDown') return active < 0 ? 0 : (active + 1) % count;
  if (key === 'ArrowUp') return active < 0 ? count - 1 : (active - 1 + count) % count;
  return active;
}

export const announce = ({ total, hidden }) => total === 0 ? 'No models match.'
  : `${total} ${total === 1 ? 'model' : 'models'}${hidden ? `, showing the first ${total - hidden}` : ''}.`;
