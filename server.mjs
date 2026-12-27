// Holoforge's local server. No packages to install; only reachable from this computer.
import http from 'node:http';
import { promises as fs, createReadStream } from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { createGameMaps } from './gamemaps.mjs';

const ROOT = path.dirname(fileURLToPath(import.meta.url));
const TYPES = {
  '.html': 'text/html; charset=utf-8', '.js': 'text/javascript; charset=utf-8', '.css': 'text/css; charset=utf-8', '.svg': 'image/svg+xml', '.json': 'application/json',
  '.png': 'image/png', '.jpg': 'image/jpeg', '.jpeg': 'image/jpeg', '.webm': 'video/webm', '.wav': 'audio/wav', '.mp3': 'audio/mpeg', '.flac': 'audio/flac', '.m4a': 'audio/mp4',
};
class HttpError extends Error { constructor(status, message) { super(message); this.status = status; } }

// Write beside the target, flush to disk, then swap in. A crash leaves the old or the new file, never half of one.
export async function writeSafely(file, data) {
  const temp = `${file}.${process.pid}.${Math.random().toString(36).slice(2)}.tmp`;
  try {
    const handle = await fs.open(temp, 'w');
    try { await handle.writeFile(data); await handle.sync(); } finally { await handle.close(); }
    for (let attempt = 0; ; attempt++) {
      try { await fs.rename(temp, file); return; } catch (e) {
        // Antivirus and cloud sync briefly lock files on Windows.
        if (attempt >= 6 || !['EPERM', 'EACCES', 'EBUSY'].includes(e.code)) throw e;
        await new Promise((r) => setTimeout(r, 40 * 2 ** attempt));
      }
    }
  } catch (e) { await fs.rm(temp, { force: true }); throw e; }
}

const body = (req, limit) => new Promise((resolve, reject) => {
  const parts = []; let size = 0;
  req.on('data', (c) => { size += c.length; if (size > limit) { reject(new HttpError(413, 'That file is too large.')); req.removeAllListeners('data'); req.resume(); } else parts.push(c); });
  req.on('end', () => resolve(Buffer.concat(parts))); req.on('error', reject);
});

async function sendFile(req, res, file) {
  const stat = await fs.stat(file).catch(() => null);
  if (!stat?.isFile()) throw new HttpError(404, 'Not found.');
  const headers = { 'Content-Type': TYPES[path.extname(file).toLowerCase()] ?? 'application/octet-stream', 'Cache-Control': 'no-cache', 'Accept-Ranges': 'bytes' };
  const m = /^bytes=(\d*)-(\d*)$/.exec(req.headers.range ?? '');
  let start = 0, end = stat.size - 1, status = 200;
  if (m && (m[1] || m[2])) {
    start = m[1] ? +m[1] : Math.max(0, stat.size - +m[2]); end = m[1] && m[2] ? Math.min(+m[2], end) : end;
    if (start > end) { res.writeHead(416, { 'Content-Range': `bytes */${stat.size}` }); return res.end(); }
    status = 206; headers['Content-Range'] = `bytes ${start}-${end}/${stat.size}`;
  }
  res.writeHead(status, { ...headers, 'Content-Length': stat.size ? end - start + 1 : 0 });
  if (req.method === 'HEAD' || !stat.size) return res.end();
  createReadStream(file, { start, end }).on('error', () => res.destroy()).pipe(res);
}

export function createEditorServer({ exportsDir = path.join(ROOT, 'exports'), gameDir = path.join(ROOT, 'game'), runTool, locate, pick, patience } = {}) {
  const game = createGameMaps({ root: gameDir, exportsDir, writeSafely, HttpError, run: runTool, locate, pick, patience });

  async function handle(req, res) {
    const local = `${req.socket.localPort}`, hosts = [`localhost:${local}`, `127.0.0.1:${local}`];
    if (!hosts.includes(req.headers.host)) throw new HttpError(403, 'Only this computer can use the editor.');
    if (req.headers.origin && !hosts.includes(req.headers.origin.replace(/^http:\/\//, ''))) throw new HttpError(403, 'Other websites cannot use the editor.');
    const url = new URL(req.url, 'http://localhost'), parts = url.pathname.split('/').filter(Boolean).map(decodeURIComponent);
    if (parts[0] === 'api') {
      const out = await game(req.method, parts.slice(1), { body: (limit) => body(req, limit), query: url.searchParams, port: local });
      if (out.send) { res.writeHead(200, { 'Content-Type': out.type, 'Content-Length': out.send.length, 'Cache-Control': 'no-store' }); return res.end(out.send); }
      if (out.sendFile) return sendFile(req, res, out.sendFile);
      res.writeHead(200, { 'Content-Type': 'application/json', 'Cache-Control': 'no-store' }); return res.end(JSON.stringify(out));
    }
    if (req.method !== 'GET' && req.method !== 'HEAD') throw new HttpError(405, 'Not supported.');
    const shared = parts[0] === 'shared', base = path.join(ROOT, shared ? 'shared' : 'public'), file = path.resolve(base, ...(shared ? parts.slice(1) : parts.length ? parts : ['index.html']));
    if (!file.startsWith(base + path.sep)) throw new HttpError(403, 'Not allowed.');
    return sendFile(req, res, file);
  }

  return http.createServer((req, res) => {
    handle(req, res).catch((e) => {
      const status = e.status ?? (e instanceof URIError ? 400 : 500);
      if (status === 500) console.error(e);
      if (res.headersSent) return res.destroy();
      const message = e.status ? e.message : e.code === 'ENOSPC' ? 'The disk is full. Free some space and save again.' : 'The editor could not do that. Your open map is unaffected.';
      res.writeHead(status, { 'Content-Type': 'application/json' }); res.end(JSON.stringify({ error: message, waiting: e.waiting }));
    });
  });
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  const port = Number(process.env.PORT) || 4178, url = `http://localhost:${port}`;
  const open = async () => { if (process.argv.includes('--open')) { const { exec } = await import('node:child_process'); exec(`start "" "${url}"`); } };
  const server = createEditorServer();
  server.on('error', (e) => {
    if (e.code === 'EADDRINUSE') { console.log(`Holoforge is already running at ${url}`); open(); } else { console.error(e); process.exitCode = 1; }
  });
  server.listen(port, '127.0.0.1', () => { console.log(`Holoforge is ready: ${url}\nKeep this window open while you work. Close it to stop.`); open(); });
}
