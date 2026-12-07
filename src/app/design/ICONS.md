# Icons

The native renderer uses a vendored subset of [Lucide](https://lucide.dev/) outline icons, licensed under ISC. The source SVGs are from the [Lucide icon repository](https://github.com/lucide-icons/lucide/tree/4bf621064bed45d114ba31435b85760513830d1c/icons); their geometry is in `iconPaths.js`. The complete upstream license notice, including its Feather-derived icon notice, is retained in [LUCIDE-LICENSE.txt](./LUCIDE-LICENSE.txt). Keep that notice in packaged distributions.

Use `Icon` from `./Icon.js` for every application icon. The names are `runs`, `crews`, `agents`, `review`, `connections`, `settings`, `idle`, `thinking`, `working`, `waiting`, `blocked`, `stopped`, `done`, and `failed`. UI icons default to 16px; pass `size={20}` for the activity bar. All use a 1.5 stroke and current text color. Working fills the same circle used for Idle. Waiting for you uses a triangle, Blocked uses a square and Stopped uses a square inside a circle (Lucide `circle-stop`).

An icon next to visible text, or inside a control that already has an accessible name, is decorative: omit `label`. For an icon that carries unique meaning, pass a short `label`; it receives `role="img"` and that accessible name. The SVG is never keyboard focusable. Icon-only buttons need their own `aria-label` and shortcut tooltip; the icon remains decorative. State indicators also need a visible state word.
