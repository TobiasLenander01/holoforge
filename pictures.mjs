// Work that needs a real browser, such as drawing the map or making the loading movie, done in a hidden window of Edge or Chrome.
import { promises as fs } from 'node:fs';
import { spawn } from 'node:child_process';
import { randomUUID } from 'node:crypto';
import os from 'node:os';
import path from 'node:path';

const BROWSERS = [process.env['ProgramFiles(x86)'], process.env.ProgramFiles, process.env.LOCALAPPDATA].filter(Boolean).flatMap((d) => [path.join(d, 'Microsoft/Edge/Application/msedge.exe'), path.join(d, 'Google/Chrome/Application/chrome.exe')]);
export function createTasks({ HttpError, seconds = 180 }) {
  const waiting = new Map(); let queue = Promise.resolve();
  async function once(port, project, task) {
    let exe = null; for (const b of BROWSERS) if (await fs.stat(b).catch(() => null)) { exe = b; break; } if (!exe) throw new HttpError(409, 'This needs Microsoft Edge or Google Chrome on this computer.');
    const id = randomUUID(), dir = await fs.mkdtemp(path.join(os.tmpdir(), 'holoforge-view-')); let child, timer;
    try {
      return await new Promise((resolve, reject) => {
        waiting.set(id, { task, resolve, reject }); timer = setTimeout(() => reject(new HttpError(504, 'The hidden browser window took too long.')), seconds * 1000);
        child = spawn(exe, ['--headless=new', `--user-data-dir=${dir}`, '--no-first-run', '--no-default-browser-check', '--disable-extensions', '--mute-audio', '--hide-scrollbars', '--window-size=1400,900', `http://localhost:${port}/?task=${id}#${project}`], { windowsHide: true, stdio: 'ignore' }); child.on('error', reject); child.on('exit', (code) => setTimeout(() => reject(new HttpError(500, `The hidden browser window closed (${code}).`)), 500));
      });
    } finally {
      clearTimeout(timer); waiting.delete(id); if (child?.pid) await new Promise((r) => spawn('taskkill', ['/PID', String(child.pid), '/T', '/F'], { windowsHide: true, stdio: 'ignore' }).on('close', r).on('error', r));
      for (let i = 0; i < 6; i++) try { await fs.rm(dir, { recursive: true, force: true }); break; } catch { await new Promise((r) => setTimeout(r, 300)); }
    }
  }
  return {
    // One at a time: each window holds a whole map.
    run(port, project, task) { const p = queue.then(() => once(port, project, task)); queue = p.catch(() => {}); return p; },
    get: (id) => waiting.get(id)?.task ?? null, done: (id, data) => waiting.get(id)?.resolve(data), failed: (id, text) => waiting.get(id)?.reject(new HttpError(422, text)),
  };
}
