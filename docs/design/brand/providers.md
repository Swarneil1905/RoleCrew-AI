# Provider marks

Each logo file the app bundles for a provider, where it came from and what we may do with it. The full terms and checksums are in `src/app/brand/providers/NOTICE.md`. A test (`tests/design/provider-brand-record.test.mjs`) fails when a file in that folder has no row here.

A mark with no source in this table is not allowed in the app. Show the provider's neutral two-letter monogram instead (`monogram` in `src/app/design/ProviderMark.js`).

Claude Code, Codex and Gemini CLI show their maker's mark and use the rows for Anthropic, OpenAI and Google.

| File | Source | Guideline | Checked | Allowed use |
| --- | --- | --- | --- | --- |
| `openai/blossom-black.svg` | https://cdn.openai.com/brand/openai-logos.zip | https://openai.com/brand/ | 2026-12-05 | Next to OpenAI models, unmodified, never more prominent than our own name. Light theme. |
| `openai/blossom-white.svg` | https://cdn.openai.com/brand/openai-logos.zip | https://openai.com/brand/ | 2026-12-05 | Next to OpenAI models, unmodified, never more prominent than our own name. Dark theme. |
| `openrouter/glyph-grape.svg` | https://openrouter.ai/brand/logos/transparent/glyph/svg/glyph-grape.svg | https://openrouter.ai/brand | 2026-12-05 | Official glyph for light backgrounds. Not stretched, recolored or remixed. |
| `openrouter/glyph-volt.svg` | https://openrouter.ai/brand/logos/transparent/glyph/svg/glyph-volt.svg | https://openrouter.ai/brand | 2026-12-05 | Official glyph for dark backgrounds. Not stretched, recolored or remixed. |
| `ollama/apple-touch-icon.png` | https://ollama.com/public/apple-touch-icon.png | None published | 2026-12-05 | Owner decision: the icon Ollama serves from its own site, shown next to its models. Not a brand-kit file and not yet cleared with the company. Remove it if asked. |
| `anthropic/apple-touch-icon.png` | https://www.anthropic.com/images/icons/apple-touch-icon.png | https://www.anthropic.com/legal/trademark-guidelines | 2026-12-05 | Owner decision: the icon Anthropic serves from its own site. Its guidelines allow marks only with permission, so this is a known risk until Anthropic approves. Remove it if asked. |
| `gemini/gemini-sparkle-512.png` | https://www.gstatic.com/lamda/images/gemini_sparkle_4g_512_lt_f94943af3be039176192d.png | https://partnermarketinghub.withgoogle.com/brands/google/overview/ | 2026-12-05 | Owner decision: the icon Google serves from the Gemini site. Brand files need an application, so this is not yet cleared. Remove it if asked. |
| `deepseek/favicon.ico` | https://www.deepseek.com/favicon.ico | None published | 2026-12-05 | Owner decision: the icon DeepSeek serves from its own site, shown next to its models. Not yet cleared with the company. Remove it if asked. |
| `kimi/pwa-192.png` | https://www.kimi.com/pwa-192.png | None published | 2026-12-05 | Owner decision: the app icon Kimi serves from its own site, shown next to its models. Not yet cleared with the company. Remove it if asked. |
