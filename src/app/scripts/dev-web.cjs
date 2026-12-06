'use strict';
// Development only: serves the renderer on 127.0.0.1 and bridges it to a fixture core, so a browser can drive the real UI.
// Usage: node scripts/dev-web.cjs [fixture] [port]
const http = require('node:http');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const { desktopSupervisor, spawnCore } = require('../main/spawn-core.cjs');

const fixture = process.argv[2] || 'bug-fix-waiting';
const port = Number(process.argv[3] || 5199);
const root = path.resolve(__dirname, '..');
const profile = fs.mkdtempSync(path.join(os.tmpdir(), 'rolecrew-ui-fixture-'));
const { methods } = require('../protocol/generated/methods.cjs');
const allowed = new Set(methods.filter(m => !['system.hello', 'system.shutdown', 'rpc.cancel'].includes(m)));

let connection;
const app = { getPath: () => profile, isPackaged: false };
const supervisor = desktopSupervisor(app, value => { connection = value; },
  executable => spawnCore(executable, ['--fixture', fixture]));
supervisor.start();

const listeners = new Set();
const shim = `
window.rolecrewDiagnostics = { read: async () => ({ enabled: false, report: {} }), setEnabled: async () => ({ enabled: false }), copy: async () => ({}), openFeedback: async () => ({}) };
window.rolecrew = {
  async request(method, params) {
    const r = await fetch('/rpc', { method: 'POST', body: JSON.stringify({ method, params }) });
    const body = await r.json();
    if (!r.ok) throw new Error(body.error);
    return body.result;
  },
  subscribe(listener) { const s = new EventSource('/events'); s.onmessage = e => listener(JSON.parse(e.data)); return () => s.close(); }
};`;
const types = { '.js': 'text/javascript', '.css': 'text/css', '.png': 'image/png', '.woff2': 'font/woff2', '.svg': 'image/svg+xml', '.ico': 'image/x-icon' };

http.createServer(async (req, res) => {
  const url = new URL(req.url, 'http://127.0.0.1');
  if (req.method === 'POST' && url.pathname === '/rpc') {
    let text = '';
    for await (const chunk of req) text += chunk;
    try {
      const { method, params } = JSON.parse(text);
      if (!allowed.has(method)) throw new Error('Unknown protocol method.');
      const result = await connection.request(method, params);
      res.setHeader('content-type', 'application/json'); res.end(JSON.stringify({ result: result ?? null }));
    } catch (error) {
      res.statusCode = 500; res.setHeader('content-type', 'application/json'); res.end(JSON.stringify({ error: error.message }));
    }
  } else if (url.pathname === '/events') {
    res.writeHead(200, { 'content-type': 'text/event-stream', 'cache-control': 'no-cache' });
    const send = batch => res.write('data: ' + JSON.stringify(batch) + '\n\n');
    connection.on('batch', send); listeners.add(send);
    req.on('close', () => { connection.off('batch', send); listeners.delete(send); });
  } else if (url.pathname === '/shim.js') {
    res.setHeader('content-type', 'text/javascript'); res.end(shim);
  } else if (url.pathname === '/' || url.pathname === '/index.html') {
    const html = fs.readFileSync(path.join(root, 'renderer/index.html'), 'utf8')
      .replace("default-src 'none';", "default-src 'none'; connect-src 'self';")
      .replace('../dist/', '/dist/').replace('../dist/', '/dist/')
      .replace('<script defer', '<script src="/shim.js"></script><script defer');
    res.setHeader('content-type', 'text/html'); res.end(html);
  } else {
    const file = path.join(root, url.pathname);
    if (!file.startsWith(path.join(root, 'dist')) || !fs.existsSync(file)) { res.statusCode = 404; return res.end(); }
    res.setHeader('content-type', types[path.extname(file)] || 'application/octet-stream'); res.end(fs.readFileSync(file));
  }
}).listen(port, '127.0.0.1', () => console.log(`RoleCrew dev web: http://127.0.0.1:${port}/ (fixture ${fixture})`));

for (const signal of ['SIGINT', 'SIGTERM']) process.on(signal, () => supervisor.stop().finally(() => process.exit(0)));
