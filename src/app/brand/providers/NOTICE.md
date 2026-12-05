# Provider marks

`ProviderMark` in `src/app/design/ProviderMark.js` shows each company's own logo file, unmodified. It never draws anything that resembles a company's logo.

Marks are used nominatively, to identify that company's models next to their names. They are never recolored, stretched, cropped, combined or placed on a busy background, and they never imply endorsement. Each file is kept byte for byte as downloaded: the sha256 below is checked by `tests/design/provider-marks.test.mjs`, and `.gitattributes` stops line ending conversion on these files.

To add an official mark, take it from the company's own brand or press kit, read its terms, and fill in all four fields: Source, Retrieved, Guideline and Terms. Where the terms need the company's permission, ask first and record the answer.

Moonshot's product is shown as Kimi, the name the connection list uses.

## Ollama (ollama)

Status: company icon bundled, the Ollama llama.

Source: https://ollama.com/public/apple-touch-icon.png (the apple-touch-icon linked from https://ollama.com), saved as `ollama/apple-touch-icon.png`.
Retrieved: 2026-12-05
Guideline: none published; no Ollama brand or press kit was found.
Terms: Owner decision 2026-12-05: show the company's own logo next to its models. The file is the icon the company serves from its own site, not a file from a brand kit, and the company has not been asked for permission. Remove it if the company asks.
sha256 ollama/apple-touch-icon.png: 8a5d4f0444d756d1d64c6615eb163ecd71fba180bd07c4199e88461c921778d1

## OpenAI (openai)

Status: official mark bundled, the OpenAI Blossom.

Source: https://cdn.openai.com/brand/openai-logos.zip, the "Download logos" file on https://openai.com/brand/ (70,258 bytes). Files used: `OpenAI-logos/SVGs/OAI_OpenAI-Blossom_Black.svg` and `OAI_OpenAI-Blossom_White.svg`, saved as `openai/blossom-black.svg` and `openai/blossom-white.svg`.
Retrieved: 2026-12-05
Guideline: https://openai.com/brand/
Terms: https://openai.com/brand/#usage-terms. Use the logo only where it relates to OpenAI services, exactly as provided, and acknowledge that it belongs to OpenAI. Do not show it more prominently than our own name, modify it, use it as primary branding, or imply endorsement. OpenAI may withdraw permission at any time and the use must then stop. The OpenAI name and logo are property of OpenAI; the app's About page should say so.
Light theme uses the black Blossom, dark theme the white one; both are in the kit.
sha256 openai/blossom-black.svg: 75c1e9fffa5e8c437bec1d67197a73992bca45d166c6ff23215185dea8fae92a
sha256 openai/blossom-white.svg: 01d158767c4eec0e47bd617e67759c33da0accd1438be1a8d29dfdb99ce87285


## Anthropic (anthropic)

Status: company icon bundled, the Anthropic mark.

Source: https://www.anthropic.com/images/icons/apple-touch-icon.png (linked from https://www.anthropic.com), saved as `anthropic/apple-touch-icon.png`.
Retrieved: 2026-12-05
Guideline: https://www.anthropic.com/legal/trademark-guidelines. Anthropic allows its marks only as it specifically permits; permission requests go to marketing@anthropic.com.
Terms: Owner decision 2026-12-05: show the company's own logo next to its models. The file is the icon the company serves from its own site, not a file from a brand kit, and the company has not been asked for permission. Remove it if the company asks. Anthropic's guidelines make this a risk until it approves the use.
sha256 anthropic/apple-touch-icon.png: 40e3900fcb3ad237af6869dbd40e77efc8eb23549c478125b40e563ac74423cb

## Google Gemini (gemini)

Status: company icon bundled, the Gemini sparkle.

Source: https://www.gstatic.com/lamda/images/gemini_sparkle_4g_512_lt_f94943af3be039176192d.png (the icon linked from https://gemini.google.com), saved as `gemini/gemini-sparkle-512.png`.
Retrieved: 2026-12-05
Guideline: https://partnermarketinghub.withgoogle.com/brands/google/overview/ (Google's brand files need an application there).
Terms: Owner decision 2026-12-05: show the company's own logo next to its models. The file is the icon the company serves from its own site, not a file from a brand kit, and the company has not been asked for permission. Remove it if the company asks.
sha256 gemini/gemini-sparkle-512.png: 5e7cfecaa53f4f65a313fe89b0f389548126544a78fad8489510c70ae641a4a1

## OpenRouter (openrouter)

Status: official mark bundled, the OpenRouter glyph.

Source: https://openrouter.ai/brand, glyph SVGs https://openrouter.ai/brand/logos/transparent/glyph/svg/glyph-grape.svg and https://openrouter.ai/brand/logos/transparent/glyph/svg/glyph-volt.svg, saved as `openrouter/glyph-grape.svg` and `openrouter/glyph-volt.svg`.
Retrieved: 2026-12-05
Guideline: https://openrouter.ai/brand
Terms: the page publishes these as the official logos and asks that the marks are not stretched, recolored or remixed. Grape is for light backgrounds and Volt for dark ones, which is how the light and dark themes use them. The mark is shown at its own aspect ratio inside a square slot.
sha256 openrouter/glyph-grape.svg: 5b49593d44e6aa41011be377e182cd89e57473f1948e0dfb128f99a92adfc68d
sha256 openrouter/glyph-volt.svg: 0d22462e4f2835a5a5b9000af0a55fc9238e39996100f54706e41ec45b9d1727


## DeepSeek (deepseek)

Status: company icon bundled, the DeepSeek whale.

Source: https://www.deepseek.com/favicon.ico (linked from https://www.deepseek.com), saved as `deepseek/favicon.ico`.
Retrieved: 2026-12-05
Guideline: none published; no brand or press kit was found.
Terms: Owner decision 2026-12-05: show the company's own logo next to its models. The file is the icon the company serves from its own site, not a file from a brand kit, and the company has not been asked for permission. Remove it if the company asks.
sha256 deepseek/favicon.ico: 30a4420e6e4dcb17fd7de560c5004346c2bc8cd971d2d5f5ee15326603e51321

## Kimi (kimi)

Status: company icon bundled, the Kimi mark.

Source: https://www.kimi.com/pwa-192.png (the app icon linked from https://www.kimi.com), saved as `kimi/pwa-192.png`.
Retrieved: 2026-12-05
Guideline: none published; no brand or press kit was found for Moonshot AI or Kimi.
Terms: Owner decision 2026-12-05: show the company's own logo next to its models. The file is the icon the company serves from its own site, not a file from a brand kit, and the company has not been asked for permission. Remove it if the company asks.
sha256 kimi/pwa-192.png: 6c14f9c3062e953b3ed57ae3e19db931c1c1bba38d4d8d55550544f31d55e469

## Claude Code (claude-code)

Status: shows the Anthropic mark above, as Claude Code is Anthropic's product. Same terms and risk.

## Codex (codex)

Status: shows the OpenAI Blossom above, as Codex is OpenAI's product. Same terms as OpenAI.

## Gemini CLI (gemini-cli)

Status: shows the Gemini sparkle above, as Gemini CLI is Google's product. Same terms and risk.
