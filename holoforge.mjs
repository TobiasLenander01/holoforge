// Holoforge from the command line: everything the editor can do, without a window.
import { promises as fs } from 'node:fs';
import path from 'node:path';
import { createEditorServer } from './server.mjs';
import { GROUNDS, bareMaps, groundById } from './shared/grounds.js';

const HELP = `Holoforge from the command line

  node holoforge.mjs guide                               all commands for changing a map, with examples (JSON)
  node holoforge.mjs maps                                all maps of the game
  node holoforge.mjs projects                            your projects
  node holoforge.mjs new <map> [title]                   starts a project, reads the map from the game when needed
  node holoforge.mjs new <map> [name] --planet           the same, as a planet of its own that replaces nothing
  node holoforge.mjs new empty [name] ['<json>']         a planet from scratch: {"ground":"grass","kind":"dunes","height":8,"size":75,"seed":5,"modes":["Blast","Mode9"]}; ground: snow, sand (desert) or grass
  node holoforge.mjs describe <project>                  the map, its settings and what is changed
  node holoforge.mjs run <project> <file.json | ->       carries out a list of commands (- reads them from the input)
  node holoforge.mjs run <project> '<json>' [--dry]      the same, written directly; --dry saves nothing
  node holoforge.mjs library                             makes the library of all objects of the game (once; then use the library command)
  node holoforge.mjs view <project> <out.png> ['<json>'] draws the map: {"from":[x,y,z],"to":[x,y,z]} or {"object":id}, "gameLight":true, "boundary":"Mode9", "width", "height"
  node holoforge.mjs export <project>                    makes the mod file
  node holoforge.mjs folders                             where the game and Frosty were found
  node holoforge.mjs folders <game|frosty> <path | auto> chooses a folder, or finds it automatically again

The editor may be open at the same time; it shows the changes by itself.`;

const [, , what, ...rest] = process.argv, args = rest.filter((a) => !a.startsWith('--')), flag = (f) => rest.includes(`--${f}`), out = (v) => console.log(typeof v === 'string' ? v : JSON.stringify(v, null, 1).replace(/\[\s+(-?[\d.e+-]+(?:,\s+-?[\d.e+-]+)*)\s+\]/g, (_, n) => `[${n.replace(/\s+/g, ' ')}]`));
const stop = (text) => { throw new Error(text); };

async function connect() {
  // Uses the running editor, so both see the same state. Otherwise starts a server of its own for this one command.
  const port = Number(process.env.PORT) || 4178; if (await fetch(`http://localhost:${port}/api/guide`).then((r) => r.ok, () => false)) return { base: `http://localhost:${port}/api`, close() {} };
  const s = createEditorServer(process.env.HOLOFORGE_DATA ? { gameDir: path.join(process.env.HOLOFORGE_DATA, 'game'), exportsDir: path.join(process.env.HOLOFORGE_DATA, 'exports') } : {}); await new Promise((ok, no) => { s.on('error', no); s.listen(0, '127.0.0.1', ok); }); return { base: `http://localhost:${s.address().port}/api`, close() { s.closeAllConnections(); s.close(); } };
}
async function main() {
  if (!what || ['help', '--help', '-h'].includes(what)) return out(HELP); const { base, close } = await connect();
  let told = ''; const call = async (p, body, method = body === undefined ? 'GET' : 'POST') => { const r = await fetch(base + p, body === undefined ? { method } : { method, body: JSON.stringify(body) }); if (!r.ok) { const e = await r.json().catch(() => ({})); if (r.status !== 503 || !e.waiting) stop(e.error ?? `Error ${r.status}`); if (e.waiting.text !== told) console.error(told = e.waiting.text); await new Promise((ok) => setTimeout(ok, 300)); return call(p, body, method); } return r.headers.get('content-type')?.startsWith('image/') ? Buffer.from(await r.arrayBuffer()) : r.json(); };
  const wait = async () => { let last = ''; for (;;) { const j = await call('/job'); if (j.text !== last && j.state === 'running') console.error(`${j.percent}% ${last = j.text}`); if (j.state === 'done') return j.result; if (j.state !== 'running') stop(j.error ?? 'The task was lost.'); await new Promise((r) => setTimeout(r, 400)); } };
  const name = (s) => String(s ?? '').toLowerCase().replace(/[^a-z0-9]/g, ''), mapOf = async (s) => { const { maps } = await call('/maps'), hits = maps.filter((m) => m.id === s || name(m.level) === name(s) || name(m.name) === name(s)); return hits[0] ?? stop(`No map "${s}". Use "maps" to list them.`); };
  const projectOf = async (s) => { const { projects } = await call('/projects'); return projects.find((p) => p.id === s) ?? projects.find((p) => name(p.title) === name(s)) ?? stop(`No project "${s}". Use "projects" to list them.`); };
  const emptyLand = (maps, ground) => {
    const all = bareMaps(maps, true).filter((m) => m.empty); if (!all.length) stop('There is no empty land to start from yet.');
    if (ground === undefined) return all[0].empty;
    const g = groundById(ground);
    const hit = (g && all.find((m) => m.name === g.map)) ?? all.find((m) => name(m.name) === name(ground));
    return hit ? hit.empty : stop(`"ground" is one of: ${GROUNDS.map((x) => x.id).join(', ')}.`);
  };
  const ready = async (p) => { if (!p.map) stop('The map of this project is not in the game.'); const all = (await call('/maps')).maps, m = all.find((x) => x.id === p.map) ?? all.map((x) => x.empty).find((x) => x?.id === p.map) ?? stop('The map of this project is not in the game.'); if (!m.loaded) { await call(`/maps/${m.id}/load`, {}); await wait(); } return p.id; };
  const given = async (s) => { const text = s === '-' ? await new Promise((ok) => { let t = ''; process.stdin.setEncoding('utf8').on('data', (d) => (t += d)).on('end', () => ok(t)); }) : /^\s*[[{]/.test(s ?? '') ? s : await fs.readFile(s ?? stop('Give the commands as JSON or as a file.'), 'utf8'); try { return JSON.parse(text); } catch (e) { return stop(`The JSON could not be read: ${e.message}`); } };
  try {
    if (what === 'folders') { if (args.length && (!['game', 'frosty'].includes(args[0]) || !args[1])) stop('Use: folders <game|frosty> <path | auto>'); out(await call('/folders', args.length ? { [args[0]]: args[1] === 'auto' ? null : path.resolve(args[1]) } : undefined)); }
    else if (what === 'guide') out(await call('/guide'));
    else if (what === 'maps') out((await call('/maps')).maps.map((m) => ({ id: m.id, name: m.name, title: m.title, planet: m.planet, modes: m.modes, ownPlanet: m.play, loaded: m.loaded })));
    else if (what === 'projects') out((await call('/projects')).projects);
    else if (what === 'new') {
      const empty = args[0] === 'empty', { ground, modes, menus, ...land } = empty && args[2] ? await given(args[2]) : {}, m = empty ? emptyLand((await call('/maps')).maps, ground) : await mapOf(args[0]); if (!m.loaded) { await call(`/maps/${m.id}/load`, {}); await wait(); }
      const target = empty ? (modes || menus !== undefined ? { kind: 'new', ...(modes ? { modes } : {}), ...(menus !== undefined ? { menus } : {}) } : undefined) : flag('planet') ? { kind: 'new' } : undefined;
      out(await call('/projects', { map: m.id, title: args[1] ?? (empty ? 'My planet' : `My ${m.title ?? m.name}`), ...(empty ? { base: 'bare', land, ...(target ? { target } : {}) } : target ? { target } : {}) }));
    }
    else if (what === 'describe') out(await call(`/projects/${await ready(await projectOf(args[0]))}/describe`));
    else if (what === 'run') { const g = await given(args[1]); out(await call(`/projects/${await ready(await projectOf(args[0]))}/run`, { commands: Array.isArray(g) ? g : g.commands ?? [g], dry: flag('dry') })); }
    else if (what === 'view') { const file = args[1] ?? stop('Give a name for the picture.'), png = await call(`/projects/${await ready(await projectOf(args[0]))}/view`, args[2] ? await given(args[2]) : {}); await fs.writeFile(file, png); out({ picture: path.resolve(file), bytes: png.length }); }
    else if (what === 'library') { await call('/assets', {}); await wait(); out({ objects: (await call('/assets')).list.length }); }
    else if (what === 'export') { await call(`/projects/${await ready(await projectOf(args[0]))}/export?prepare`, {}); out(await wait()); }
    else stop(`Unknown: "${what}".\n\n${HELP}`);
  } finally { close(); }
}
main().then(() => {}, (e) => { console.error(e.message); process.exitCode = 1; });
