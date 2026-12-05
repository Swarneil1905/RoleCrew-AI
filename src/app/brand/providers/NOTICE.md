# Provider marks

`ProviderMark` in `src/app/design/ProviderMark.js` shows a company's own published mark when its brand guideline allows this use, and a neutral two letter monogram tile otherwise. It never draws anything that resembles a company's logo.

Official marks are used nominatively, to identify that company's models next to their names. They are never recolored, stretched, cropped, combined or placed on a busy background, and they never imply endorsement. Each file is kept byte for byte as downloaded: the sha256 below is checked by `tests/design/provider-marks.test.mjs`, and `.gitattributes` stops line ending conversion on these files.

To add an official mark, take it from the company's own brand or press kit, read its terms, and fill in all four fields: Source, Retrieved, Guideline and Terms. Where the terms need the company's permission, ask first and record the answer.

Moonshot's product is shown as Kimi, the name the connection list uses.

## Ollama (ollama)

Status: monogram tile only. No Ollama brand or press kit was found on ollama.com on 2026-12-05, so no mark is bundled.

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

Status: monogram tile only. Anthropic's trademark guidelines allow its marks only as specifically permitted by Anthropic and in materials it approves beforehand, so no mark is bundled without that approval.

Source reviewed: https://www.anthropic.com/press-kit (Anthropic symbol, retrieved 2026-12-05).
Guideline: https://www.anthropic.com/legal/trademark-guidelines. Permission requests go to marketing@anthropic.com.
To add the symbol: get written approval, then bundle the symbol file from the press kit unmodified and fill in the fields above.

## Google Gemini (gemini)

Status: monogram tile only. Google publishes Gemini brand files through its Partner Marketing Hub, which requires an application (https://partnermarketinghub.withgoogle.com/brands/google/overview/, checked 2026-12-05). No mark is bundled until that is approved.

## OpenRouter (openrouter)

Status: official mark bundled, the OpenRouter glyph.

Source: https://openrouter.ai/brand, glyph SVGs https://openrouter.ai/brand/logos/transparent/glyph/svg/glyph-grape.svg and https://openrouter.ai/brand/logos/transparent/glyph/svg/glyph-volt.svg, saved as `openrouter/glyph-grape.svg` and `openrouter/glyph-volt.svg`.
Retrieved: 2026-12-05
Guideline: https://openrouter.ai/brand
Terms: the page publishes these as the official logos and asks that the marks are not stretched, recolored or remixed. Grape is for light backgrounds and Volt for dark ones, which is how the light and dark themes use them. The mark is shown at its own aspect ratio inside a square slot.
sha256 openrouter/glyph-grape.svg: 5b49593d44e6aa41011be377e182cd89e57473f1948e0dfb128f99a92adfc68d
sha256 openrouter/glyph-volt.svg: 0d22462e4f2835a5a5b9000af0a55fc9238e39996100f54706e41ec45b9d1727


## DeepSeek (deepseek)

Status: monogram tile only. No brand or press kit was found on deepseek.com or its API docs on 2026-12-05, so no mark is bundled.

## Kimi (kimi)

Status: monogram tile only. No brand or press kit was found for Moonshot AI or Kimi on 2026-12-05, so no mark is bundled.

## Claude Code (claude-code)

Status: monogram tile only. The Claude Code logo in Anthropic's press kit is a wide lockup that does not read at 16 to 24px, and Anthropic's trademark guidelines need its approval first (see Anthropic above).

## Codex (codex)

Status: monogram tile only. OpenAI's logo kit has the OpenAI Blossom and wordmark but no Codex mark, so no mark is bundled.

## Gemini CLI (gemini-cli)

Status: monogram tile only. It follows Google Gemini above.
