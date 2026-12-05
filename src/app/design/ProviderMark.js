import React from 'react';

// Neutral monogram tiles. No company's mark is bundled until its brand guideline allows this use;
// the status of each is recorded in src/app/brand/providers/NOTICE.md.
export const providerMarks = {
  ollama: { name: 'Ollama', monogram: 'Ol' },
  openai: { name: 'OpenAI', monogram: 'OA' },
  anthropic: { name: 'Anthropic', monogram: 'An' },
  gemini: { name: 'Google Gemini', monogram: 'Ge' },
  openrouter: { name: 'OpenRouter', monogram: 'OR' },
  deepseek: { name: 'DeepSeek', monogram: 'DS' },
  kimi: { name: 'Kimi', monogram: 'Ki' },
  'claude-code': { name: 'Claude Code', monogram: 'CC' },
  codex: { name: 'Codex', monogram: 'Cx' },
  'gemini-cli': { name: 'Gemini CLI', monogram: 'GC' },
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
    role: decorative ? undefined : 'img',
    'aria-label': decorative ? undefined : via ? `${mark.name} via ${via}` : mark.name,
    'aria-hidden': decorative ? 'true' : undefined,
  }, mark.monogram);
  return via
    ? React.createElement('span', { className: 'provider-mark-row' }, tile, React.createElement('span', { className: 'provider-mark-via', 'aria-hidden': 'true' }, `via ${via}`))
    : tile;
}
