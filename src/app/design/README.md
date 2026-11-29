# Design tokens

`tokens.json` is the source for both themes and shared dimensions. Run `npm run tokens`
from `src/app` after editing it. `npm run build` also regenerates `tokens.css`, then
esbuild bundles it through the renderer's `design/styles.css` import. Commit the
JSON and generated CSS together. `npm test` checks that they match.

CSS names replace dots with hyphens: `bg.surface` becomes `--bg-surface`.
New profiles follow the operating system. The title bar switches between Workbench and Native.
Settings saves both layout and theme in the desktop profile. Native starts in Light on its
first visit. Either layout can use Dark, Light or Follow system. On the document root,
`data-theme="system"` follows live OS changes.

Use primary, secondary or muted text, accent links, and state text on any `bg.*`
surface, including hover and selected. Use `text.on-accent` on `accent.solid`,
`accent.solid-hover` and `accent.solid-active`. Diff text belongs only on its
matching diff background. All these pairs pass WCAG 2.2 AA normal-text contrast.
`border.control` and the accent focus ring pass 3:1 on all five surfaces;
`border.subtle` is decorative and must not identify controls.
Disabled controls should retain readable text (muted) rather than reduce opacity.
Busy controls retain their variant's colors. State names and icons are mandatory;
luminance differences do not replace these non-color signals.

Shared tokens follow the spec's 4px grid, with its explicit 2px half-step,
26px tree rows, and 13px base type exceptions. Only popovers, menus and dialogs
use `elevation.popover`; regions use `radius.region`. Motion uses 120ms ease-out;
the base stylesheet removes nonessential motion when reduced motion is requested.
Inter and JetBrains Mono ship as local Latin variable fonts. The bundled WOFF2 files
come from Fontsource's `@fontsource-variable/inter` and `@fontsource-variable/jetbrains-mono`
packages, version 5.3.0. Each font's OFL license and copyright notice accompany it
in `fonts/`. Other scripts use the configured system fallbacks.

Tests calculate linear-sRGB relative luminance rather than relying on rounded
contrast claims. Status palette tests also guard against equal luminance colors.
They cover token pairs, not rendered component keyboard or screen reader behavior.
