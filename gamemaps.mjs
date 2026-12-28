// Maps and projects: reads levels from the installed game and exports mods by running game/ModTool.
import { promises as fs } from 'node:fs';
import path from 'node:path';
import { spawn } from 'node:child_process';
import { bareMaps, leftovers } from './shared/grounds.js';
import { Project } from './shared/project.js';
import { idOf, planetOf, newPlanet, checkTarget, forExport, aboutOf } from './shared/target.js';
import { runCommands, describe, guide, ActionError } from './actions.mjs';
import { ASSET_FORMAT } from './shared/assets.js';
import { createTasks } from './pictures.mjs';
import { createFolders, pickFolder, search } from './folders.mjs';

const KEEP_BACKUPS = 15, MAPS_FORMAT = 2; // matches Maps.Format in game/ModTool
export const SCENE_FORMAT = 7; // matches Importer.Format in game/ModTool
// The empty land of a map, without its scenery, is kept beside the whole map under a name of its own.
export const BARE = '-bare';
export const slug = (text) => text.toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '').slice(0, 100);
export const cleanFileName = (f) => (typeof f === 'string' && /^[\w][\w .()-]{0,100}\.(wav|mp3|flac|m4a|png|jpg|jpeg|hdr|webm|bin|model)$/i.test(f) ? f : null);

const toolIn = (root) => path.join(root, 'ModTool', 'bin', 'Release', 'net48', 'ModTool.exe');
function runTool(root, args, onLine) {
  return new Promise((resolve, reject) => {
    const child = spawn(toolIn(root), args, { windowsHide: true });
    let rest = '', problem = null, notes = '';
    child.stdout.setEncoding('utf8'); child.stderr.setEncoding('utf8');
    child.stdout.on('data', (d) => { const lines = (rest + d).split(/\r?\n/); rest = lines.pop(); for (const l of lines) if (l.startsWith('ERROR ')) problem = l.slice(6); else onLine(l); });
    child.stderr.on('data', (d) => { notes = (notes + d).slice(-4000); });
    child.on('error', () => reject(new Error('The game tools are missing. Build them as described in README.md.')));
    child.on('close', (code) => { if (code === 0) resolve(); else { console.error(notes); reject(new Error(problem ?? 'The game tools stopped unexpectedly. Nothing was changed.')); } });
  });
}

export function createGameMaps({ root, exportsDir, writeSafely, HttpError, run = runTool, locate = search, pick = pickFolder, patience = 1000 }) {
  const cache = path.join(root, 'cache'), projects = path.join(root, 'projects'), trash = path.join(root, 'deleted-projects'), mapsFile = path.join(cache, 'maps.json');
  let job = null, list = null, lastExport = null; const tasks = createTasks({ HttpError });
  const queues = new Map();
  const exclusive = (id, fn) => { const p = (queues.get(id) ?? Promise.resolve()).then(fn, fn); queues.set(id, p.catch(() => {})); return p; };
  const readJson = async (f) => { try { return JSON.parse(await fs.readFile(f, 'utf8')); } catch (e) { if (e.code === 'ENOENT') return null; throw e; } };
  const exists = (f) => fs.stat(f).then(() => true, () => false);

  // Tests bring a tool of their own, so there is nothing to build for them.
  const places = createFolders({ root, writeSafely, HttpError, find: locate, tools: run === runTool ? toolIn(root) : process.execPath }), folders = () => places.need();
  // The list of maps comes from the game folder, so another folder means reading it again.
  async function chooseFolders(wanted) {
    if (job?.state === 'running') throw new HttpError(409, 'The editor is still busy with another task. Wait for it to finish.');
    const before = (await places.status()).game.path, now = await places.choose(wanted); if (now.game.path !== before) { list = null; await fs.rm(mapsFile, { force: true }); } return now;
  }

  // One job at a time: the tool reads tens of gigabytes of game data.
  function start(kind, id, work) {
    if (job?.state === 'running') throw new HttpError(409, 'The editor is still busy with another task. Wait for it to finish.');
    const mine = job = { kind, id, state: 'running', percent: 0, text: 'Starting', result: null, error: null };
    const onLine = (l) => { const m = /^PROGRESS (\d+) (.*)$/.exec(l); if (m) { mine.percent = Math.max(mine.percent, +m[1]); mine.text = m[2]; } };
    mine.done = (async () => { try { mine.result = await work(onLine); mine.state = 'done'; mine.percent = 100; } catch (e) { mine.error = e.message; mine.state = 'failed'; } })();
    return view();
  }
  const view = () => job && { kind: job.kind, id: job.id, state: job.state, percent: job.percent, text: job.text, result: job.result, error: job.error };

  // The very first time, Frosty indexes the whole game, which takes minutes. Browsers and Node give up on a request long before that,
  // so nobody waits for the list in one go: a request that comes too early gets status 503 with the progress, and asks again.
  let listing = null, failure = null;
  async function maps() {
    if (list) return list;
    const saved = await readJson(mapsFile).catch(() => null); if (saved?.format === MAPS_FORMAT) return (list = saved);
    if (failure) { const e = failure; failure = null; throw e; }
    listing ??= (async () => {
      const s = await folders(); await fs.mkdir(cache, { recursive: true });
      start('maps', null, (onLine) => run(root, ['maps', s.frosty, s.game, mapsFile], onLine)); await job.done;
      if (job.error) throw new HttpError(500, job.error); return (list = await readJson(mapsFile));
    })().catch((e) => (failure = e)).finally(() => { listing = null; });
    let timer; const got = await Promise.race([listing, new Promise((r) => { timer = setTimeout(r, patience); })]); clearTimeout(timer); if (list) return list;
    if (got instanceof Error) { failure = null; throw got; }
    throw Object.assign(new HttpError(503, 'The maps are being read from the game. Try again in a moment.'), { waiting: { percent: job?.percent ?? 0, text: job?.text ?? 'Starting' } });
  }
  async function find(id) {
    const all = (await maps()).maps, m = all.find((x) => slug(x.level) === id); if (m) return { ...m, base: null };
    const bare = id.endsWith(BARE) && all.find((x) => x.bare && slug(x.level) + BARE === id); if (!bare) throw new HttpError(404, 'That map is not in the game.'); return { ...bare, base: 'bare' };
  }
  // The first bytes of scene.json hold its format, so a list of maps needn't read whole files.
  async function loaded(id) {
    const h = await fs.open(path.join(cache, id, 'scene.json')).catch(() => null); if (!h) return false;
    try { const b = Buffer.alloc(40); await h.read(b, 0, 40, 0); return b.toString('utf8').startsWith(`{"format":${SCENE_FORMAT},`); } finally { await h.close(); }
  }

  const load = async (id) => {
    const { level, base } = await find(id), s = await folders();
    return start('load', id, async (onLine) => {
      const target = path.join(cache, id), temp = `${target}.new`;
      await fs.rm(temp, { recursive: true, force: true });
      try { await run(root, ['import', s.frosty, s.game, level, temp, ...(base ? [base] : [])], onLine); await fs.rm(target, { recursive: true, force: true }); await fs.rename(temp, target); } finally { await fs.rm(temp, { recursive: true, force: true }); }
      return {};
    });
  };
  // Extra data from the game on request, such as original sounds and full-size textures. Kept outside the map's folder, so reloading a map keeps it.
  const extra = async (id, tool, names) => {
    await find(id); if (!Array.isArray(names) || !names.length || names.length > 2000 || names.some((n) => typeof n !== 'string' || !/^[\w /.()-]{1,250}$/.test(n))) throw new HttpError(400, 'That request is not valid.');
    const s = await folders(), out = path.join(cache, tool);
    const args = { music: ['dump', out, names.join(',')], textures: ['preview', out, names.join(',')], assets: ['preview', out, names.join(',')] }[tool]; if (!args) throw new HttpError(404, 'Not found.');
    return start(tool, id, async (onLine) => {
      await fs.mkdir(out, { recursive: true });
      // Windows limits the length of a command line.
      for (let at = 0; at < names.length; at += 150) await run(root, ['feature', s.frosty, s.game, tool, args[0], out, names.slice(at, at + 150).join(',')], onLine);
      return {};
    });
  };

  // ---------- projects ----------
  const folderOf = (pid) => { if (!/^[a-z0-9][a-z0-9-]{0,119}$/.test(pid)) throw new HttpError(400, 'That project address is not valid.'); return path.join(projects, pid); };
  const backups = async (dir) => (await fs.readdir(path.join(dir, 'backups')).catch(() => [])).filter((f) => /^\d+\.json$/.test(f)).sort((a, b) => parseInt(b) - parseInt(a));

  async function listProjects() {
    const known = new Map((await maps()).maps.map((m) => [m.level, slug(m.level)])), out = [];
    for (const d of await fs.readdir(projects, { withFileTypes: true }).catch(() => [])) {
      if (!d.isDirectory()) continue; const file = path.join(projects, d.name, 'project.json'), stat = await fs.stat(file).catch(() => null); if (!stat) continue;
      const raw = await readJson(file).catch(() => null) ?? await readJson(path.join(projects, d.name, 'backups', (await backups(path.join(projects, d.name)))[0] ?? 'none')).catch(() => null);
      out.push({ id: d.name, title: String(raw?.title ?? d.name), map: known.has(raw?.level) ? known.get(raw.level) + (raw.base === 'bare' ? BARE : '') : null, base: raw?.base ?? null, target: checkTarget(raw?.target), changed: stat.mtimeMs, changes: raw ? (raw.edits?.length ?? 0) + (raw.copies?.length ?? 0) + (raw.features?.models?.placed?.length ?? 0) + (raw.features?.assets?.placed?.length ?? 0) : 0, tools: Object.keys(raw?.features ?? {}) });
    }
    return out.sort((a, b) => b.changed - a.changed);
  }

  // The ids that a new planet can't have: maps of the game, and the planets of other projects.
  const taken = async (but) => [...(await maps()).maps.map((m) => m.name), ...(await listProjects()).filter((p) => p.id !== but).map((p) => planetOf(p.target)?.path).filter(Boolean).map(idOf)];

  // base "bare": starts from empty land, shaped by "land" (see shared/landscapes.js). target: where the mod puts it; empty land becomes a planet of its own by itself.
  async function createProject({ map, title, base, land, target }) {
    if (base !== undefined && base !== null && base !== 'bare') throw new HttpError(400, '"base" is "bare" or missing.'); if (base === 'bare' && !map) map = bareMaps((await maps()).maps, true).map((m) => slug(m.level))[0] ?? (() => { throw new HttpError(409, 'There is no empty land to start from yet. Start from a map of the game instead.'); })();
    if (base === 'bare' && !map.endsWith(BARE)) map += BARE; const info = await find(map), folder = path.join(cache, map), scene = await readJson(path.join(folder, 'scene.json')); if (!scene || !await loaded(map)) throw new HttpError(409, 'Load this map from the game first.');
    const name = String(title ?? '').trim().slice(0, 60) || 'My map', first = slug(name) || 'map'; let pid = first; for (let n = 2; await exists(path.join(projects, pid)); n++) pid = `${first}-${n}`;
    const p = new Project({ level: info.level, game: scene.game, count: scene.objects.length, title: name, base: info.base }), files = path.join(projects, pid, 'files'), work = [];
    // The river of the map would run through the new land.
    if (info.base && scene.features?.water?.change) work.push({ do: 'water', remove: true });
    const old = info.base ? leftovers(scene) : []; if (old.length) work.push({ do: 'remove', ids: old });
    if (land || info.base) work.push({ do: 'new land', ...land }); if (target || (info.base && info.play?.length)) work.push(target?.kind === 'replace' ? { do: 'target', replace: target.level } : { do: 'target', planet: target?.name ?? name, ...Object.fromEntries(['modes', 'menus', 'cover'].filter((k) => target?.[k] != null).map((k) => [k, target[k]])) });
    let raw = p, made = new Map(); if (work.length) { const out = await runCommands({ raw: JSON.parse(JSON.stringify(p)), folder, files, play: info.play ?? [], levels: (await maps()).maps.map((m) => m.level), taken: await taken(pid) }, work).catch(refused); raw = out.raw; made = out.files; }
    raw.revision = 1; await fs.mkdir(folderOf(pid), { recursive: true }); if (made.size) await fs.mkdir(files, { recursive: true }); for (const [f, data] of made) await writeSafely(path.join(files, f), data); await writeSafely(path.join(projects, pid, 'project.json'), JSON.stringify(raw)); return { id: pid };
  }

  async function openProject(pid) {
    const dir = folderOf(pid); let raw = null, bad = false, notice;
    try { raw = await readJson(path.join(dir, 'project.json')); if (raw) Project.parse(raw); } catch { bad = true; }
    if (bad) {
      raw = null;
      for (const f of await backups(dir)) try { const b = await readJson(path.join(dir, 'backups', f)); Project.parse(b); raw = b; notice = `Your last save could not be read, so the backup from ${new Date(parseInt(f)).toLocaleString()} was opened.`; break; } catch { /* try an older one */ }
      if (!raw) throw new HttpError(422, 'This project is damaged and has no usable backup.');
    }
    if (!raw) throw new HttpError(404, 'That project does not exist.');
    // Version 1 kept its song in a folder of its own.
    if (raw.version === 1 && raw.music?.file) { const from = path.join(dir, 'music', path.basename(raw.music.file)), to = path.join(dir, 'files', path.basename(raw.music.file)); if (await exists(from) && !await exists(to)) { await fs.mkdir(path.dirname(to), { recursive: true }); await fs.copyFile(from, to); } }
    const map = (await maps()).maps.find((m) => m.level === raw.level); if (!map) throw new HttpError(409, 'The map this project is based on is not in the game.');
    const id = slug(map.level) + (raw.base === 'bare' ? BARE : ''); return { project: raw, notice, map: id, loaded: await loaded(id) };
  }

  async function saveProject(pid, raw, force) {
    let p; try { p = Project.parse(raw); } catch (e) { throw new HttpError(400, `Not saved: ${e.message}`); }
    const dir = folderOf(pid), file = path.join(dir, 'project.json'), old = await fs.readFile(file).catch(() => null); if (!old && !(await backups(dir)).length) throw new HttpError(404, 'This project no longer exists.');
    let revision = 0; await fs.mkdir(path.join(dir, 'backups'), { recursive: true });
    if (old) {
      try { revision = JSON.parse(old).revision ?? 0; } catch { force = true; }
      if (!force && revision !== p.revision) throw new HttpError(409, 'This map was changed in another window.');
      // Saves are frequent, so keep one backup per five minutes.
      const kept = await backups(dir);
      if (!kept.length || Date.now() - parseInt(kept[0]) > 300000) { await writeSafely(path.join(dir, 'backups', `${Date.now()}.json`), old); for (const f of kept.slice(KEEP_BACKUPS - 1)) await fs.rm(path.join(dir, 'backups', f), { force: true }); }
    }
    p.revision = Math.max(revision, p.revision) + 1; await writeSafely(file, JSON.stringify(p)); return { revision: p.revision };
  }

  const library = async () => (await readJson(path.join(cache, 'assets.json')).catch(() => null))?.format === ASSET_FORMAT;
  // For programs: commands on the saved project. An open editor window notices the new version by itself.
  const source = async (pid) => { const { project, map, loaded: ready } = await openProject(pid); if (!ready) throw new HttpError(409, 'Load this map from the game first.'); const all = (await maps()).maps; return { raw: project, library: path.join(cache, 'assets.json'), folder: path.join(cache, map), files: path.join(projects, pid, 'files'), play: all.find((m) => m.level === project.level)?.play ?? [], levels: all.map((m) => m.level), taken: await taken(pid) }; };
  const refused = (e) => { if (e instanceof ActionError) throw new HttpError(422, e.message); throw e; };
  async function runOn(pid, { commands, dry }) {
    const out = await runCommands(await source(pid), commands).catch(refused); if (dry || !out.changed) return { saved: false, results: out.results };
    const dir = path.join(projects, pid); await fs.mkdir(path.join(dir, 'files'), { recursive: true }); for (const [name, data] of out.files) await writeSafely(path.join(dir, 'files', name), data);
    const { revision } = await saveProject(pid, out.raw, false); return { saved: true, revision, results: out.results };
  }
  const VIEW = { from: 3, to: 3 };
  async function picture(pid, port, v) {
    for (const [k, n] of Object.entries(VIEW)) if (v[k] !== undefined && !(Array.isArray(v[k]) && v[k].length === n && v[k].every(Number.isFinite))) throw new HttpError(400, `"${k}" needs ${n} numbers in a list.`);
    await source(pid); const width = Math.max(200, Math.min(2560, v.width | 0 || 1280)), height = Math.max(150, Math.min(1440, v.height | 0 || 720)); return { send: await tasks.run(port, pid, { kind: 'view', ...v, width, height }), type: 'image/png' };
  }

  const exportMod = async (pid) => {
    const s = await folders(), { project, map } = await openProject(pid), folder = path.join(cache, map), scene = await readJson(path.join(folder, 'scene.json'));
    if (!scene || !await loaded(map) || scene.game !== project.game || scene.objects.length !== project.count) throw new HttpError(409, 'Load this map from the game again before exporting.');
    const info = await find(map), name = `${project.title.replace(/[^A-Za-z0-9 _-]+/g, '').trim() || scene.name}.fbmod`, out = path.join(exportsDir, 'mods', name);
    if (project.features?.planet?.source && !project.features.planet.texture) throw new HttpError(409, 'The new planet picture is not finished yet. Export from the editor, or with "prepare".');
    if (project.music) throw new HttpError(409, 'Open this project in the editor once before exporting.');
    const files = path.join(projects, pid, 'files'), base = project.base ?? undefined; let target = checkTarget(project.target);
    // The game or its tools may have changed since the choice was made.
    if (target?.kind === 'new') { try { target = newPlanet({}, { play: info.play ?? [], old: target }); } catch (e) { throw new HttpError(409, e.message); } if (target.cover && !await exists(path.join(files, target.cover))) target.cover = null; }
    const other = target?.kind === 'replace' ? (await maps()).maps.find((m) => m.level === target.level) ?? (() => { throw new HttpError(409, 'The map that this mod should replace is not in the game. Choose another one.'); })() : info;
    return start('export', pid, async (onLine) => {
      const edits = path.join(projects, pid, 'export.json'), where = [other.planet, other.title].filter(Boolean).join(', ') || other.name, does = target?.kind === 'new' ? `Adds the planet "${target.name}" to the game.` : `Changes ${where} (${other.name}) while this mod is on.`;
      await writeSafely(edits, JSON.stringify({ title: project.title, description: `${does} Made with Holoforge.`, files, base, target: target ? forExport(target) : undefined, about: target?.kind === 'new' ? aboutOf(target, base === 'bare') : undefined, edits: project.edits, copies: project.copies, features: project.features }));
      try { await run(root, ['export', s.frosty, s.game, folder, edits, out], onLine); } finally { await fs.rm(edits, { force: true }); }
      lastExport = out; return { file: out, bytes: (await fs.stat(out)).size, summary: job.text, target: target ? forExport(target) : { kind: 'replace', level: info.level } };
    });
  };

  // parts: the path after /api. Returns JSON data, or { sendFile } to send a file.
  return async function handle(method, parts, { body, query, port }) {
    const [area, id, action, ...rest] = parts, name = rest.join('/'), read = method === 'GET' || method === 'HEAD';
    const json = async (limit = 1 << 20) => { try { return JSON.parse((await body(limit)).toString('utf8')); } catch (e) { if (e instanceof HttpError) throw e; throw new HttpError(400, 'The data was unreadable, so nothing was changed.'); } };
    if (area === 'job' && read) return view() ?? {};
    // Where the game and Frosty are: found automatically, or chosen here.
    if (area === 'folders' && !id) { if (read) return places.status(); if (method === 'POST') return chooseFolders(await json()); }
    if (area === 'folders' && ['game', 'frosty'].includes(id) && action === 'pick' && method === 'POST') return { path: await pick(id, (await places.status())[id].path) };
    if (area === 'reveal' && method === 'POST') { if (!lastExport || !await exists(lastExport)) throw new HttpError(404, 'Export the map first.'); spawn('explorer.exe', [`/select,"${lastExport}"`], { windowsVerbatimArguments: true, detached: true, stdio: 'ignore' }).on('error', () => {}).unref(); return {}; }
    // The library: every object of the game. Made once, and again after a game update.
    if (area === 'assets' && read) { if (!await library()) throw new HttpError(404, 'The library is not made yet.'); return { sendFile: path.join(cache, 'assets.json') }; }
    if (area === 'assets' && method === 'POST') { const s = await folders(); return start('assets', 'library', async (onLine) => { const file = path.join(cache, 'assets.json'), temp = `${file}.tmp`; await fs.mkdir(cache, { recursive: true }); await run(root, ['feature', s.frosty, s.game, 'assets', 'list', temp], onLine); await fs.rename(temp, file); return {}; }); }
    if (area === 'guide' && read) return guide();
    // A hidden browser window fetches its task here and hands in the result.
    if (area === 'task' && read) return tasks.get(id) ?? (() => { throw new HttpError(404, 'That task is over.'); })();
    if (area === 'task' && method === 'POST') { const data = await body(64 << 20); if (action === 'failed') tasks.failed(id, data.toString('utf8').slice(0, 500)); else tasks.done(id, data); return {}; }
    if (area === 'maps') {
      if (!id && read) { const d = await maps(); return { pictures: d.pictures, maps: await Promise.all(d.maps.map(async (m) => { const id = slug(m.level); return { ...m, id, loaded: await loaded(id), play: m.play ?? [], bare: Boolean(m.bare), ...(m.bare ? { empty: { id: id + BARE, loaded: await loaded(id + BARE) } } : {}) }; })) }; }
      if (id === 'pictures.bin' && read) return { sendFile: path.join(cache, 'maps.bin') };
      if (!/^[a-z0-9-]{1,120}$/.test(id ?? '')) throw new HttpError(400, 'That map address is not valid.');
      if (action === 'load' && method === 'POST') return load(id);
      if (action === 'extra' && method === 'POST') return extra(id, name, (await json()).names);
      if (action === 'files' && read && /^[a-z][a-z0-9-]*\.(json|bin|jpg)$/.test(name)) return { sendFile: path.join(cache, id, name) };
    }
    if (area === 'extra' && read && ['music', 'textures', 'assets'].includes(id)) {
      const file = path.resolve(cache, id, action ?? '', ...rest), base = path.join(cache, id) + path.sep; if (!file.startsWith(base)) throw new HttpError(403, 'Not allowed.'); return { sendFile: file };
    }
    if (area === 'projects') {
      if (!id && read) return { projects: await listProjects() };
      if (!id && method === 'POST') return createProject(await json());
      const dir = folderOf(id ?? '');
      if (!action && method === 'GET') return exclusive(id, () => openProject(id));
      if (!action && method === 'PUT') { const raw = await json(64 << 20); return exclusive(id, () => saveProject(id, raw, query.has('force'))); }
      // Deleting only sets a project aside; the folder stays on disk.
      if (!action && method === 'DELETE') return exclusive(id, async () => { if (!await exists(dir)) throw new HttpError(404, 'That project does not exist.'); await fs.mkdir(trash, { recursive: true }); await fs.rename(dir, path.join(trash, `${id}-${Date.now()}`)); return {}; });
      if (action === 'revision' && read) return { revision: (await readJson(path.join(dir, 'project.json')).catch(() => null))?.revision ?? null };
      if (action === 'describe' && read) return exclusive(id, async () => describe(await source(id)).catch(refused));
      if (action === 'run' && method === 'POST') { const c = await json(16 << 20); return exclusive(id, () => runOn(id, c)); }
      if (action === 'view' && method === 'POST') return picture(id, port, await json());
      if (action === 'export' && method === 'POST') { if (query.has('prepare')) await tasks.run(port, id, { kind: 'prepare' }); return exclusive(id, () => exportMod(id)); }
      if (action === 'files' && name) {
        const file = cleanFileName(name); if (!file) throw new HttpError(400, 'That kind of file can\'t be used here.');
        if (read) return { sendFile: path.join(dir, 'files', file) };
        if (method === 'PUT') { const data = await body(300 << 20); if (!data.length) throw new HttpError(400, 'That file is empty.'); if (!await exists(path.join(dir, 'project.json'))) throw new HttpError(404, 'That project does not exist.'); await fs.mkdir(path.join(dir, 'files'), { recursive: true }); await writeSafely(path.join(dir, 'files', file), data); return { file }; }
      }
    }
    throw new HttpError(404, 'Not found.');
  };
}
