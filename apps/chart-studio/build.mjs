import { build } from "esbuild";
import { readFile, writeFile, mkdir } from "node:fs/promises";
import { createHash } from "node:crypto";

const result = await build({
  entryPoints: ["studio.jsx"], bundle: true, minify: true, write: false,
  outfile: "studio.js", legalComments: "inline", jsx: "automatic",
  define: { "process.env.NODE_ENV": '"production"' },
});
const script = result.outputFiles.find(f => f.path.endsWith(".js")).text.replace(/<\/script/gi, "<\\/script");
const css = result.outputFiles.find(f => f.path.endsWith(".css")).text;
const hash = createHash("sha256").update(script).digest("base64");
const notices = await readFile("NOTICE.txt", "utf8");
const html = `<!doctype html><html lang="en"><head><meta charset="utf-8">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; script-src 'sha256-${hash}'; style-src 'unsafe-inline'; img-src data:; connect-src 'none'; base-uri 'none'; form-action 'none'">
<meta name="viewport" content="width=device-width,initial-scale=1"><title>Chart studio · RoleCrew AI</title><style>${css}</style></head>
<body><div id="root"></div><script>${script}</script><!--${notices.replaceAll("--","—")}--></body></html>`;
await mkdir("dist", { recursive: true });
await writeFile("dist/studio.html", html);
