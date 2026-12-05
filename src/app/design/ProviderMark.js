import React from 'react';

// Every provider shows its company's own published logo file, unmodified (see styles.css). The monogram is
// only the text alternative if a file is ever removed. Sources and terms are in src/app/brand/providers/NOTICE.md.
export const providerMarks = {
  ollama: { name: 'Ollama', monogram: 'Ol', official: true },
  openai: { name: 'OpenAI', monogram: 'OA', official: true },
  anthropic: { name: 'Anthropic', monogram: 'An', official: true },
  gemini: { name: 'Google Gemini', monogram: 'Ge', official: true },
  openrouter: { name: 'OpenRouter', monogram: 'OR', official: true },
  deepseek: { name: 'DeepSeek', monogram: 'DS', official: true },
  kimi: { name: 'Kimi', monogram: 'Ki', official: true },
  'claude-code': { name: 'Claude Code', monogram: 'CC', official: true },
  codex: { name: 'Codex', monogram: 'Cx', official: true },
  'gemini-cli': { name: 'Gemini CLI', monogram: 'GC', official: true },
};

// OpenRouter ids are vendor/model. Vendors with a mark show it; anything else shows OpenRouter's own tile.
const vendors = { anthropic: 'anthropic', openai: 'openai', google: 'gemini', deepseek: 'deepseek', moonshotai: 'kimi' };

export function markFor(connectionId, modelId) {
  if (connectionId === 'openrouter') {
    const vendor = vendors[modelId.split('/')[0]];
    return vendor ? { provider: vendor, via: 'OpenRouter' } : { provider: 'openrouter', via: null };
  }
  return providerMarks[connectionId] ? { provider: connectionId, via: null } : null;
}

// Name the mark unless the provider name sits right beside it, then pass decorative.
export function ProviderMark({ provider, size = 20, via, decorative = false }) {
  const mark = providerMarks[provider];
  if (!mark) throw new Error(`Unknown provider: ${provider}`);
  if (![16, 20, 24].includes(size)) throw new Error('Provider mark size must be 16, 20 or 24');
  const tile = React.createElement('span', {
    className: 'provider-mark',
    'data-provider': provider,
    'data-size': size,
    'data-official': mark.official ? 'true' : undefined,
    role: decorative ? undefined : 'img',
    'aria-label': decorative ? undefined : via ? `${mark.name} via ${via}` : mark.name,
    'aria-hidden': decorative ? 'true' : undefined,
  }, mark.official ? undefined : mark.monogram);
  return via
    ? React.createElement('span', { className: 'provider-mark-row' }, tile, React.createElement('span', { className: 'provider-mark-via', 'aria-hidden': 'true' }, `via ${via}`))
    : tile;
}
