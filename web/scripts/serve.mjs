// Serves the built app and passes /api on, the way the production host does.
import http from 'node:http'; import { readFile } from 'node:fs/promises'; import { extname, join, normalize } from 'node:path';
const root = new URL('../dist/touchmark-web/browser', import.meta.url).pathname, api = new URL(process.env.API ?? 'http://127.0.0.1:5080');
const types = { '.html': 'text/html', '.js': 'text/javascript', '.css': 'text/css', '.svg': 'image/svg+xml', '.webp': 'image/webp', '.jpg': 'image/jpeg', '.woff2': 'font/woff2' };
const headers = Object.fromEntries(JSON.parse(await readFile(new URL('../vercel.json', import.meta.url))).headers[0].headers.filter(h => !/Transport/.test(h.key)).map(h => [h.key, h.value]));
http.createServer(async (q, s) => {
  if (q.url.startsWith('/api/')) { const p = http.request({ hostname: api.hostname, port: api.port, path: q.url, method: q.method, headers: q.headers }, r => { s.writeHead(r.statusCode, r.headers); r.pipe(s); }); p.on('error', () => { s.writeHead(502).end(); }); q.pipe(p); return; }
  const path = normalize(new URL(q.url, 'http://x').pathname); let file = join(root, path), body;
  try { body = await readFile(file); } catch { file = join(root, 'index.html'); body = await readFile(file); }
  s.writeHead(200, { 'Content-Type': types[extname(file)] ?? 'application/octet-stream', ...headers }).end(body);
}).listen(process.env.WEB_PORT ?? 4200, () => console.log('ready'));
