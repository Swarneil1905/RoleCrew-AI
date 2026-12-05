// Pages the app may open in the owner's browser: the vendors' install guides. Anything else is refused.
const allowed = new Set([
  'https://code.claude.com/docs/en/setup',
  'https://developers.openai.com/codex/cli',
  'https://github.com/google-gemini/gemini-cli',
]);

module.exports = { allowed, openAllowed: (url, open) => { if (allowed.has(url)) open(url); return { action: 'deny' }; } };
