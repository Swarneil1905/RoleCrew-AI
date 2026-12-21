// Pure logic for the Models screen: provider catalog, status, labels and filters.
import { formatBytes } from './local-model.mjs';
import { loadCrew } from '../crew/crew-model.mjs';

export const providerCatalog = [
  { id: 'ollama', about: 'Models on this computer', name: 'Ollama', company: 'Ollama', location: 'local', endpoint: 'http://localhost:11434' },
  { id: 'openrouter', about: 'One key for many model makers', name: 'OpenRouter', company: 'OpenRouter',
    location: 'cloud', endpoint: 'https://openrouter.ai/api/v1' },
  { id: 'openai', about: 'GPT models by API key', name: 'OpenAI', company: 'OpenAI', location: 'cloud', endpoint: 'https://api.openai.com/v1' },
  { id: 'anthropic', about: 'Claude models by API key', name: 'Anthropic', company: 'Anthropic', location: 'cloud', endpoint: 'https://api.anthropic.com/v1' },
  { id: 'gemini', about: 'Google models by API key', name: 'Gemini', company: 'Google',
    location: 'cloud', endpoint: 'https://generativelanguage.googleapis.com/v1beta/openai' },
  { id: 'deepseek', about: 'OpenAI compatible endpoint', name: 'DeepSeek', company: 'DeepSeek', location: 'cloud', endpoint: 'https://api.deepseek.com' },
  { id: 'kimi', about: 'OpenAI compatible endpoint', name: 'Kimi', company: 'Moonshot AI', location: 'cloud', endpoint: 'https://api.moonshot.ai/v1' }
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

export function installedStats(models, files) {
  const chat = models.filter(model => !model.embeddingsOnly);
  const known = files?.every(file => Number.isFinite(file.sizeBytes) && file.sizeBytes > 0);
  const disk = known ? files.length ? formatBytes(files.reduce((sum, file) => sum + file.sizeBytes, 0)) : '0 B' : 'Unknown';
  return { chat: chat.length, tools: chat.filter(model => model.supportsTools).length, disk };
}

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
// `text` is the one line the table shows. A local model reads Free, local, as in the picker, never "$0 / $0" (QA-13).
export function priceLabel(m) {
  if (m.inputPerMillion == null || m.outputPerMillion == null) {
    return { input: 'Price unknown', output: 'Price unknown', text: 'Price unknown', source: 'No price yet', known: false };
  }
  const input = '$' + m.inputPerMillion, output = '$' + m.outputPerMillion;
  return { input, output, text: m.location === 'local' ? 'Free, local' : `${input} / ${output}`,
    source: (sources[m.priceSource] || (() => 'Unknown source'))(m), known: true };
}

export const parsePrice = text => /^\d+(\.\d{1,6})?$/.test(text.trim()) ? text.trim() : null;

// How old a kept check result is, for the line beside a screen that refreshes it in the background.
export function checkedLabel(checkedAt, now = Date.now()) {
  const at = Date.parse(checkedAt ?? '');
  if (Number.isNaN(at)) return '';
  const minutes = Math.max(0, Math.floor((now - at) / 60000));
  const [count, unit] = minutes < 1 ? [0, ''] : minutes < 60 ? [minutes, 'minute']
    : minutes < 1440 ? [Math.floor(minutes / 60), 'hour'] : [Math.floor(minutes / 1440), 'day'];
  return count ? `Checked ${count} ${unit}${count === 1 ? '' : 's'} ago` : 'Checked just now';
}

// The line beside a refreshing screen: how old the shown result is, and that a newer one is on its way.
export const checkLine = (checkedAt, refreshing, now) => [checkedLabel(checkedAt, now), refreshing && 'Refreshing…'].filter(Boolean).join(' · ');

// A kept check ends with when it ran (QA-13), since the status bar's check at startup fills it before Models opens.
export function testLine(testing, result, now = Date.now()) {
  if (testing) return 'Testing…';
  if (!result) return 'Not tested in this session';
  const checked = checkedLabel(result.checkedAt, now);
  const when = checked ? ` ${checked}.` : '';
  if (!result.reachable) return result.message + when;
  const models = result.modelCount === 1 ? '1 model' : `${result.modelCount} models`;
  return `Connected${result.ms == null ? '' : ` in ${result.ms} ms`}. ${models}.${when}`;
}

// Same order as the core: the crew file's connection, else Ollama when the runtime says so, else the agent file's "connection:model".
// A crew that cannot be read is named, never counted as unused.
export function crewsUsing(providerId, crews, agentModels = []) {
  const bound = new Set(agentModels.filter(agent => agent.model?.startsWith(providerId + ':')).map(agent => agent.agentId));
  const uses = member => !['acp', 'codex'].includes(member.runtime)
    && (member.connection ? member.connection === providerId : member.runtime !== 'ollama' && bound.has(member.agent));
  const names = [], unread = [];
  for (const crew of crews) {
    try {
      const data = loadCrew(crew).toJS();
      if ([data.main, ...data.subagents].some(uses)) names.push(data.name);
    } catch { unread.push(crew.crewId); }
  }
  return { names, unread };
}

export function removeQuestion(name, using) {
  const ask = `Remove ${name} and its saved key?`;
  if (!using) return `${ask} Couldn’t check which crews use it.`;
  const unread = using.unread.length ? ` Couldn’t read these crews to check: ${using.unread.join(', ')}.` : '';
  if (using.names.length) return `${ask} Crews that use it: ${using.names.join(', ')}.${unread}`;
  return ask + (unread || ' No crew uses it.');
}
