import test from 'node:test';
import assert from 'node:assert/strict';
import { promises as fs } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { createEditorServer } from '../server.mjs';
import { settle, steamLibraries } from '../folders.mjs';

const GAME = ['starwarsbattlefrontii.exe'], FROSTY = ['FrostySdk.dll', 'FrostyCore.dll', 'Plugins/MeshSetPlugin.dll', 'Profiles/StarWarsIISDK.dll'];
const put = async (dir, files) => { for (const f of files) { await fs.mkdir(path.dirname(path.join(dir, f)), { recursive: true }); await fs.writeFile(path.join(dir, f), ''); } return dir; };
async function setup(t, places = {}, extra = {}) {
  const dir = await fs.mkdtemp(path.join(os.tmpdir(), 'holoforge-')), gameDir = path.join(dir, 'data'), runs = []; await fs.mkdir(gameDir);
  const runTool = async (root, args) => { runs.push(args); if (args[0] === 'maps') await fs.writeFile(args[3], JSON.stringify({ format: 1, pictures: [], maps: [] })); };
  const s = createEditorServer({ gameDir, exportsDir: path.join(dir, 'exports'), runTool, locate: async (kind) => places[kind] ?? null, ...extra }); await new Promise((r) => s.listen(0, '127.0.0.1', r));
  t.after(async () => { s.closeAllConnections(); await new Promise((r) => s.close(r)); await fs.rm(dir, { recursive: true, force: true }); });
  const call = async (p, body) => { const r = await fetch(`http://127.0.0.1:${s.address().port}/api${p}`, body === undefined ? {} : { method: 'POST', body: JSON.stringify(body) }); return { status: r.status, data: await r.json() }; };
  return { dir, gameDir, runs, call, places };
}

test('Steam\'s list of game folders is understood', () => {
  assert.deepEqual(steamLibraries('"libraryfolders"\n{\n "0"\n {\n  "path"\t\t"C:\\\\Steam"\n "apps" { "228980" "1" }\n }\n "1" { "path" "D:\\\\Steam Library" }\n}'), ['C:\\Steam', 'D:\\Steam Library']); assert.deepEqual(steamLibraries(''), []);
});

test('a chosen folder may be the folder itself, a file in it, or one above it', async (t) => {
  const dir = await fs.mkdtemp(path.join(os.tmpdir(), 'holoforge-')); t.after(() => fs.rm(dir, { recursive: true, force: true }));
  const game = await put(path.join(dir, 'steamapps', 'common', 'STAR WARS Battlefront II'), GAME);
  for (const given of [game, `"${game}"`, path.join(game, GAME[0]), dir, path.join(dir, 'steamapps'), `  ${game}\\ `]) assert.equal(await settle('game', given), game, given);
  for (const given of ['', null, 'STAR WARS Battlefront II', path.join(dir, 'nothing'), 7]) assert.equal(await settle('game', given), null);
  const half = await put(path.join(dir, 'half'), FROSTY.slice(0, 3)); assert.equal(await settle('frosty', half), null, 'a Frosty without Battlefront II is refused');
});

test('folders are found automatically, can be chosen, and are found again when they move', async (t) => {
  const e = await setup(t), a = await put(path.join(e.dir, 'a'), GAME), b = await put(path.join(e.dir, 'b'), GAME), f = await put(path.join(e.dir, 'f'), FROSTY);
  let r = await e.call('/maps'); assert.equal(r.status, 428); assert.match(r.data.error, /Battlefront II and Frosty Editor were not found/); assert.equal(e.runs.length, 0);
  Object.assign(e.places, { game: a, frosty: f }); assert.equal((await e.call('/maps')).status, 200); assert.deepEqual(e.runs[0].slice(0, 3), ['maps', f, a]);
  assert.deepEqual((await e.call('/folders')).data, { game: { path: a, how: 'found' }, frosty: { path: f, how: 'found' }, tools: true }); await assert.rejects(fs.stat(path.join(e.gameDir, 'settings.json')), 'nothing is saved for a folder that was found');
  r = await e.call('/folders', { game: path.join(e.dir, 'f') }); assert.equal(r.status, 400); assert.equal((await e.call('/folders')).data.game.path, a);
  r = await e.call('/folders', { game: path.join(b, GAME[0]) }); assert.deepEqual(r.data.game, { path: b, how: 'chosen' }); assert.equal((await e.call('/maps')).status, 200); assert.equal(e.runs.at(-1)[2], b, 'the maps are read again from the new folder');
  await fs.rm(b, { recursive: true }); r = await e.call('/folders'); assert.deepEqual(r.data.game, { path: a, how: 'found', lost: b });
  await put(b, GAME); assert.equal((await e.call('/folders')).data.game.path, b, 'a drive that comes back is used again'); r = await e.call('/folders', { game: null }); assert.deepEqual(r.data.game, { path: a, how: 'found' });
});

test('the window for picking a folder hands its answer to the page', async (t) => {
  const asked = [], e = await setup(t, {}, { pick: async (kind, start) => { asked.push([kind, start]); return 'C:\\Games\\X'; } });
  assert.deepEqual((await e.call('/folders/game/pick', {})).data, { path: 'C:\\Games\\X' }); assert.deepEqual(asked, [['game', null]]); assert.equal((await e.call('/folders/other/pick', {})).status, 404);
});
