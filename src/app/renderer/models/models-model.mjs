// Pure logic for the Models screen: provider catalog, status, labels and filters.
export const providerCatalog = [
  { id: 'ollama', name: 'Ollama', company: 'Ollama', location: 'local', endpoint: 'http://localhost:11434' },
  { id: 'openrouter', name: 'OpenRouter', company: 'OpenRouter', location: 'cloud', endpoint: 'https://openrouter.ai/api/v1' },
  { id: 'openai', name: 'OpenAI', company: 'OpenAI', location: 'cloud', endpoint: 'https://api.openai.com/v1' },
  { id: 'anthropic', name: 'Anthropic', company: 'Anthropic', location: 'cloud', endpoint: 'https://api.anthropic.com/v1' },
  { id: 'gemini', name: 'Gemini', company: 'Google', location: 'cloud', endpoint: 'https://generativelanguage.googleapis.com/v1beta/openai' },
  { id: 'deepseek', name: 'DeepSeek', company: 'DeepSeek', location: 'cloud', endpoint: 'https://api.deepseek.com' },
  { id: 'kimi', name: 'Kimi', company: 'Moonshot AI', location: 'cloud', endpoint: 'https://api.moonshot.ai/v1' }
];

const state = (id, label) => ({ id, label });
// `test` is the last connections.test result from this session, or null. Cloud calls only happen when the owner presses Test.
export function providerStatus(provider, connection, test) {
  if (!connection || (provider.location === 'cloud' && !connection.credentialStored)) return state('not-set-up', 'Not set up');
  if (!test) return state('untested', 'Not tested');
  if (test.reachable) return state('connected', 'Connected');
  return test.code === 'provider.auth' ? state('rejected', 'Key rejected') : state('unreachable', 'Unreachable');
}

const months = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
export function keyNote(connection) {
  if (!connection?.credentialStored) return null;
  const at = new Date(connection.credentialChangedAt ?? NaN);
  const base = 'Saved in Windows Credential Manager';
  return Number.isNaN(at.getTime()) ? base : `${base}, changed ${at.getUTCDate()} ${months[at.getUTCMonth()]} ${at.getUTCFullYear()}`;
}

export const cloudNotice = provider =>
  provider.location === 'cloud' ? `Calls to ${provider.company} leave this computer and are billed to your key.` : null;

export function filterModels(models, { query = '', location, tools, vision } = {}) {
  const needle = query.trim().toLowerCase();
  return models.filter(m => (!needle || `${m.name} ${m.modelId}`.toLowerCase().includes(needle))
    && (!location || m.location === location) && (!tools || m.supportsTools === true) && (!vision || m.supportsVision === true));
}

export function contextLabel(tokens) {
  if (!Number.isFinite(tokens) || tokens <= 0) return 'Unknown';
  return tokens >= 1e6 ? `${+(tokens / 1e6).toFixed(1)}M` : tokens >= 1000 ? `${Math.round(tokens / 1000)}K` : String(tokens);
}

const sources = { provider_api: () => 'From the provider', user: () => 'Set by you', local: () => 'Free, runs locally',
  bundled: m => 'Bundled table' + (m.priceAsOf ? `, as of ${m.priceAsOf}` : '') };
export function priceLabel(m) {
  if (m.inputPerMillion == null || m.outputPerMillion == null) return { input: 'Price unknown', output: 'Price unknown', source: 'No price yet', known: false };
  return { input: '$' + m.inputPerMillion, output: '$' + m.outputPerMillion, source: (sources[m.priceSource] || (() => 'Unknown source'))(m), known: true };
}

export const parsePrice = text => /^\d+(\.\d{1,6})?$/.test(text.trim()) ? text.trim() : null;
