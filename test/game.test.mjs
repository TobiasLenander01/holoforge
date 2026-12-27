import test from 'node:test';
import assert from 'node:assert/strict';
import { promises as fs } from 'node:fs';
import http from 'node:http';
import os from 'node:os';
import path from 'node:path';
import { Project, moved, turned, resized, anglesOf, spinTo, spun, axisSpin, sizeOf } from '../shared/project.js';
import { createEditorServer } from '../server.mjs';
import { SCENE_FORMAT } from '../gamemaps.mjs';

const I = [1, 0, 0, 0, 1, 0, 0, 0, 1, 10, 20, 30];
const fresh = () => new Project({ level: 'Levels/MP/Test_01/Test_01', game: 7, count: 100 });
const near2 = (a, b, e = 0.01) => a.forEach((v, i) => assert.ok(Math.abs(v - b[i]) < e || Math.abs(Math.abs(v - b[i]) - 360) < e, `${a} is not ${b}`));
const near = (a, b) => a.forEach((v, i) => assert.ok(Math.abs(v - b[i]) < 1e-9, `${a} is not ${b}`));

test('changes undo and redo exactly, and a drag is one step', () => {
  const p = fresh(), start = JSON.stringify(p);
  p.change('Move', [[3, { m: moved(I, 1, 0, 0) }]], 'd1'); p.change('Move', [[3, { m: moved(I, 5, 0, 0) }]], 'd1'); p.seal();
  assert.equal(p.past.length, 1);
  p.change('Remove', [[4, { removed: true }]]); const copy = p.next++; p.change('Copy', [[copy, { i: 9, m: I }]]); p.change('Delete copy', [[copy, undefined]]);
  const end = JSON.stringify(p); assert.deepEqual(p.summary(), { moved: 1, removed: 1, copied: 0, models: 0, assets: 0 });
  while (p.undo()); assert.equal(JSON.stringify(p), start);
  while (p.redo()); assert.equal(JSON.stringify(p), end);
});

test('a change that does nothing adds no undo step', () => {
  const p = fresh(); p.change('Move', [[3, { m: I }]]); assert.equal(p.change('Move', [[3, { m: I.slice() }]]), false); assert.equal(p.change('Put back', [[8, undefined]]), false); assert.equal(p.past.length, 1);
});

test('projects survive saving and damaged ones are refused', () => {
  const p = fresh(); p.change('a', [[3, { m: I }], [5, { removed: true }]]); p.change('b', [[p.next++, { i: 9, m: I }]]); p.setFeature('light', { sun: 2 }, 'Light'); p.setFeature('models', { models: [{ id: 'm1', name: 'Tower' }] }, 'Add model'); p.change('c', [[p.next++, { model: 'm1', m: I }]]);
  const text = JSON.stringify(p); assert.equal(JSON.stringify(Project.parse(JSON.parse(text))), text);
  for (const bad of [{ edits: [{ i: 100, m: I }] }, { edits: [{ i: 1, m: [1, 2] }] }, { edits: [{ i: 1, m: I.map(() => 0) }] }, { edits: [{ i: 1, m: I }, { i: 1, remove: true }] }, { copies: [{ i: -1, m: I }] }, { version: 9 }, { features: [] }, { features: { models: { models: [], placed: [{ model: 'x', m: I }] } } }]) assert.throws(() => Project.parse({ ...JSON.parse(text), ...bad }));
});

test('turning and resizing keep an object in place', () => {
  near(turned(turned(I, 0.7), -0.7), I); near(turned(I, 1).slice(9), I.slice(9)); near(turned(I, Math.PI, 0, 0).slice(9), [-10, 20, -30]);
  near(resized(I, 2), [2, 0, 0, 0, 2, 0, 0, 0, 2, 10, 20, 30]);
});

test('tool settings undo with everything else, and holding a slider is one step', () => {
  const p = fresh(), start = JSON.stringify(p); p.change('Move', [[3, { m: I }]]);
  for (const v of [1, 2, 3]) p.setFeature('light', { sun: v }, 'Sun', 'k'); p.seal(); p.setFeature('light', { sun: 3 }, 'Sun'); assert.equal(p.past.length, 2);
  const log = []; p.record('Raise ground', (d) => log.push(d)); p.undo(); assert.deepEqual(log, ['undo']); p.redo(); p.undo(); p.undo(); assert.equal(p.features.light, undefined); p.undo(); assert.equal(JSON.stringify(p), start);
  p.redo(); p.redo(); assert.deepEqual(p.features.light, { sun: 3 }); assert.equal(p.state.size, 1);
});

test('an old project keeps its objects and its song', () => {
  const p = Project.parse({ version: 1, level: 'L', game: 7, count: 100, title: 'Mine', revision: 10, music: { file: 'song.mp3', volume: 0.8 }, edits: [{ i: 3, m: I }], copies: [] });
  assert.deepEqual(p.oldMusic, { file: 'song.mp3', volume: 0.8 }); assert.equal(p.revision, 10); assert.deepEqual(Project.parse(JSON.parse(JSON.stringify(p))).oldMusic, p.oldMusic); assert.deepEqual(p.toJSON().edits, [{ i: 3, m: I }]);
});

test('rotation shown as three angles can be read, set and turned around any axis', () => {
  const flat = [2, 0, 0, 0, 2, 0, 0, 0, 2, 5, 6, 7];
  for (const a of [[0, 0, 0], [10, 20, 30], [-80, 170, -120], [45, -90, 0], [0, 180, 0]]) { const m = spun(flat, spinTo(flat, a)); near2(anglesOf(m), a); near(m.slice(9), [5, 6, 7]); assert.ok(Math.abs(sizeOf(m) - 2) < 1e-6); near2(anglesOf(spun(m, spinTo(m, [0, 0, 0]))), [0, 0, 0]); }
  const m = spun(flat, spinTo(flat, [90, 40, 0])); near2(spun(flat, spinTo(flat, anglesOf(m))), m, 1e-3); near(spun(flat, axisSpin([0, 1, 0], 0.4)), turned(flat, 0.4)); near(spun(I, axisSpin([0, 1, 0], Math.PI), [0, 0, 0]).slice(9), [-10, 20, -30]);
});

export async function server(t, runTool, more = {}) {
  const dir = await fs.mkdtemp(path.join(os.tmpdir(), 'holoforge-')), gameDir = path.join(dir, 'game'), exportsDir = path.join(dir, 'exports'); await fs.mkdir(gameDir, { recursive: true });
  await fs.writeFile(path.join(dir, 'starwarsbattlefrontii.exe'), ''); for (const f of ['FrostySdk.dll', 'FrostyCore.dll', 'Plugins/MeshSetPlugin.dll', 'Profiles/StarWarsIISDK.dll']) { await fs.mkdir(path.dirname(path.join(dir, f)), { recursive: true }); await fs.writeFile(path.join(dir, f), ''); } await fs.writeFile(path.join(gameDir, 'settings.json'), JSON.stringify({ game: dir, frosty: dir }));
  const s = createEditorServer({ exportsDir, gameDir, runTool, locate: async () => null, ...more }); await new Promise((r) => s.listen(0, '127.0.0.1', r)); const port = s.address().port;
  t.after(async () => { s.closeAllConnections(); await new Promise((r) => s.close(r)); await fs.rm(dir, { recursive: true, force: true }); });
  const call = async (p, method = 'GET', body, headers) => { const r = await fetch(`http://127.0.0.1:${port}/api${p}`, { method, body, headers }); return { status: r.status, data: await r.json().catch(() => null) }; };
  const finish = async () => { for (;;) { const { data } = await call('/job'); if (data.state !== 'running') return data; await new Promise((r) => setTimeout(r, 5)); } }; return { dir, gameDir, exportsDir, port, call, finish };
}
const LEVEL = 'Levels/MP/Test_01/Test_01', MAP = 'levels-mp-test-01-test-01';
const fakeTool = (state) => async (root, args, line) => {
  line('PROGRESS 50 Halfway'); if (state.fail) throw new Error(state.fail);
  if (args[0] === 'maps') return fs.writeFile(args[3], JSON.stringify({ format: 2, pictures: [], maps: [{ level: LEVEL, name: 'Test_01', title: 'THE TEST', planet: 'HOTH', modes: [] }] }));
  if (args[0] === 'import') { await fs.mkdir(args[4]); return fs.writeFile(path.join(args[4], 'scene.json'), JSON.stringify({ format: SCENE_FORMAT, name: 'Test_01', game: 7, objects: Array(100).fill([0, 0, 0, 0, 0, -1]) })); }
  state.sent = JSON.parse(await fs.readFile(args[4], 'utf8')); await fs.mkdir(path.dirname(args[5]), { recursive: true }); return fs.writeFile(args[5], 'mod');
};

test('a map can be loaded, turned into a project, saved, protected and exported', async (t) => {
  const state = {}, { call, finish, gameDir, exportsDir } = await server(t, fakeTool(state));
  assert.equal((await call('/maps')).data.maps[0].id, MAP); assert.equal((await call('/maps/nothing/load', 'POST')).status, 404); assert.equal((await call('/projects', 'POST', JSON.stringify({ map: MAP }))).status, 409);
  state.fail = 'The game could not be read.'; await call(`/maps/${MAP}/load`, 'POST'); assert.equal((await finish()).error, state.fail); assert.equal((await call('/maps')).data.maps[0].loaded, false); state.fail = null;
  await call(`/maps/${MAP}/load`, 'POST'); assert.equal((await finish()).state, 'done'); assert.equal((await call('/maps')).data.maps[0].loaded, true);

  // Two projects on one map live side by side.
  const make = async (title) => (await call('/projects', 'POST', JSON.stringify({ map: MAP, title }))).data.id, id = await make('My test'), second = await make('My test'); assert.deepEqual([id, second], ['my-test', 'my-test-2']);
  const p = Project.parse((await call(`/projects/${id}`)).data.project); p.title = '../My: map'; p.change('a', [[3, { m: I }]]); p.setFeature('light', { sun: 2 }, 'Sun'); const text = JSON.stringify(p), at = `/projects/${id}`;
  assert.equal((await call(at, 'PUT', text)).data.revision, 2); assert.equal((await call(at, 'PUT', text)).status, 409); assert.equal((await call(at, 'PUT', '{"version":1}')).status, 400); assert.equal((await call(`${at}?force`, 'PUT', text)).data.revision, 3);
  assert.equal((await call(`${at}/files/song.mp3`, 'PUT', 'abc')).data.file, 'song.mp3'); for (const bad of ['..%2Fx.mp3', 'x.exe', '..%5Cx.png']) assert.ok((await call(`${at}/files/${bad}`, 'PUT', 'x')).status >= 400, bad);

  await call(`${at}/export`, 'POST'); const done = await finish(); assert.equal(done.state, 'done', done.error); assert.equal(done.result.file, path.join(exportsDir, 'mods', 'My map.fbmod')); assert.deepEqual(state.sent.edits, [{ i: 3, m: I }]); assert.deepEqual(state.sent.features, { light: { sun: 2 } }); assert.equal(state.sent.files, path.join(gameDir, 'projects', id, 'files'));
  await fs.writeFile(path.join(gameDir, 'projects', id, 'project.json'), '{broken'); const back = (await call(at)).data; assert.match(back.notice, /backup/); assert.equal((await call('/projects')).data.projects.length, 2);

  await call(`/projects/${second}`, 'DELETE'); assert.equal((await call('/projects')).data.projects.length, 1); assert.equal((await fs.readdir(path.join(gameDir, 'deleted-projects'))).length, 1); assert.equal((await call(`/projects/${second}`, 'PUT', text)).status, 404);
});

test('an old project opens with its song moved to the new place', async (t) => {
  const { call, finish, gameDir } = await server(t, fakeTool({})), dir = path.join(gameDir, 'projects', 'old'); await fs.mkdir(path.join(dir, 'music'), { recursive: true }); await fs.writeFile(path.join(dir, 'music', 'song.mp3'), 'tune');
  await fs.writeFile(path.join(dir, 'project.json'), JSON.stringify({ version: 1, level: LEVEL, game: 7, count: 100, title: 'Old', revision: 10, music: { file: 'song.mp3', volume: 1 }, edits: [{ i: 3, m: I }], copies: [] }));
  await call(`/maps/${MAP}/load`, 'POST'); await finish(); const { data } = await call('/projects/old'); assert.equal(data.map, MAP); assert.equal(await fs.readFile(path.join(dir, 'files', 'song.mp3'), 'utf8'), 'tune'); assert.equal(await fs.readFile(path.join(dir, 'music', 'song.mp3'), 'utf8'), 'tune');
  const p = Project.parse(data.project); assert.equal((await call('/projects/old', 'PUT', JSON.stringify(p))).data.revision, 11);
});

test('20 simultaneous saves leave one readable project and no stray files', async (t) => {
  const { call, finish, gameDir } = await server(t, fakeTool({})); await call(`/maps/${MAP}/load`, 'POST'); await finish(); const { id } = (await call('/projects', 'POST', JSON.stringify({ map: MAP, title: 'Busy' }))).data, text = JSON.stringify((await call(`/projects/${id}`)).data.project);
  const all = await Promise.all(Array.from({ length: 20 }, () => call(`/projects/${id}?force`, 'PUT', text))); assert.ok(all.every((r) => r.status === 200)); assert.equal((await call(`/projects/${id}`)).data.project.revision, 21); assert.deepEqual((await fs.readdir(path.join(gameDir, 'projects', id))).filter((f) => f.endsWith('.tmp')), []);
});

test('only this computer can use it, only its own files, and sound files can be skipped through', async (t) => {
  const { call, finish, port } = await server(t, fakeTool({})); assert.equal((await call('/maps', 'GET', undefined, { Origin: 'http://evil.example' })).status, 403);
  const raw = (p, host) => new Promise((resolve, reject) => http.get({ port, host: '127.0.0.1', path: p, headers: { Host: host } }, (r) => { r.resume(); resolve(r.statusCode); }).on('error', reject)), own = `localhost:${port}`;
  assert.equal(await raw('/', 'evil.example'), 403); assert.equal(await raw('/', own), 200); for (const p of ['/..%2fserver.mjs', '/shared/..%2f..%2fserver.mjs', '/..%5cserver.mjs', '/C:%5cWindows%5cwin.ini', '/api/projects/..%2f..', '/api/extra/music/..%2f..%2fsettings.json', '/%zz']) assert.ok([400, 403, 404].includes(await raw(p, own)), p);
  await call(`/maps/${MAP}/load`, 'POST'); await finish(); const { id } = (await call('/projects', 'POST', JSON.stringify({ map: MAP }))).data, bytes = Buffer.from(Array.from({ length: 1000 }, (_, i) => i % 256)); await call(`/projects/${id}/files/a.wav`, 'PUT', bytes);
  const part = await fetch(`http://127.0.0.1:${port}/api/projects/${id}/files/a.wav`, { headers: { Range: 'bytes=100-199' } }); assert.equal(part.status, 206); assert.deepEqual(Buffer.from(await part.arrayBuffer()), bytes.subarray(100, 200));
});

test('a program changes a project over the server, and an older page cannot overwrite it', async (t) => {
  const plain = fakeTool({}), tool = async (root, args, line) => {
    if (args[0] !== 'import') return plain(root, args, line); await fs.mkdir(args[4]); const n = 100, m = new Float32Array(n * 12); for (let i = 0; i < n; i++) m.set([1, 0, 0, 0, 1, 0, 0, 0, 1, i, 0, 0], i * 12);
    await fs.writeFile(path.join(args[4], 'transforms.bin'), Buffer.from(m.buffer)); await fs.writeFile(path.join(args[4], 'terrain.bin'), ''); await fs.writeFile(path.join(args[4], 'scene.json'), JSON.stringify({ format: SCENE_FORMAT, name: 'Test_01', level: LEVEL, game: 7, start: [0, 0, 0], terrain: [], nocopy: [], meshes: [], layers: [{ name: 'Art', on: true }], items: [{ name: 'O_Crate_01', copy: true, parts: [] }], features: {}, objects: Array(n).fill([0, 0, 0, 0, 0, -1]) }));
  };
  const { call, finish } = await server(t, tool); await call(`/maps/${MAP}/load`, 'POST'); await finish(); const { id } = (await call('/projects', 'POST', JSON.stringify({ map: MAP, title: 'By code' }))).data, at = `/projects/${id}`, run = (commands, dry) => call(`${at}/run`, 'POST', JSON.stringify({ commands, dry }));
  const page = JSON.stringify((await call(at)).data.project); assert.ok((await call('/guide')).data.commands.move); assert.equal((await call(`${at}/describe`)).data.objects, 100);
  assert.equal((await run([{ do: 'move', ids: [3], by: [0, 2, 0] }], true)).data.saved, false); assert.equal((await call(`${at}/revision`)).data.revision, 1);
  const r = await run([{ do: 'move', ids: [3], by: [0, 2, 0] }, { do: 'copy', ids: [4], by: [0, 5, 0] }]); assert.equal(r.data.saved, true, r.data.error); assert.equal((await call(`${at}/revision`)).data.revision, 2); assert.deepEqual((await call(at)).data.project.edits, [{ i: 3, m: [1, 0, 0, 0, 1, 0, 0, 0, 1, 3, 2, 0] }]);
  assert.equal((await call(at, 'PUT', page)).status, 409); const bad = await run([{ do: 'move', ids: [3], by: [0, 2, 0] }, { do: 'nonsense' }]); assert.equal(bad.status, 422); assert.match(bad.data.error, /Command 2/); assert.equal((await call(`${at}/revision`)).data.revision, 2);
  assert.equal((await call('/task/none')).status, 404); assert.equal((await call(`${at}/view`, 'POST', '{"from":[1]}')).status, 400);
});

test('objects from other maps are saved apart from own models, and numbered after them', () => {
  const p = fresh(); p.setFeature('models', { models: [{ id: 'm1', name: 'Tower' }] }, 'Add'); const add = (v) => p.change('x', [[p.next++, { ...v, m: I }]]); add({ model: 'asset:Objects/Rock_01' }); add({ model: 'm1' }); add({ i: 4 });
  const raw = JSON.parse(JSON.stringify(p)); assert.deepEqual(raw.features.assets, { placed: [{ asset: 'Objects/Rock_01', m: I }] }); assert.equal(raw.features.models.placed.length, 1); assert.deepEqual(p.summary(), { moved: 0, removed: 0, copied: 1, models: 1, assets: 1 });
  const q = Project.parse(raw); assert.deepEqual([100, 101, 102].map((i) => q.state.get(i).model ?? 'copy'), ['copy', 'm1', 'asset:Objects/Rock_01']); assert.equal(q.features.assets, undefined); assert.equal(JSON.stringify(Project.parse(JSON.parse(JSON.stringify(q)))), JSON.stringify(q));
});

test('reading the maps may take minutes: requests get the progress instead of waiting, and a failure is told once', async (t) => {
  let go, runs = 0; const state = {}, plain = fakeTool(state), tool = async (root, args, line) => { if (args[0] === 'maps') { runs++; line('PROGRESS 2 Preparing'); await new Promise((r) => { go = r; }); } return plain(root, args, line); };
  const { call, finish } = await server(t, tool, { patience: 20 });
  const early = await call('/maps'); assert.equal(early.status, 503); assert.deepEqual(early.data.waiting, { percent: 2, text: 'Preparing' }); assert.equal((await call('/projects')).status, 503); assert.equal(runs, 1);
  state.fail = 'The game could not be read.'; go(); await finish(); const bad = await call('/maps'); assert.equal(bad.status, 500); assert.equal(bad.data.error, state.fail); assert.equal(runs, 1);
  state.fail = null; assert.equal((await call('/maps')).status, 503); assert.equal(runs, 2); go(); await finish(); assert.equal((await call('/maps')).data.maps[0].id, MAP); assert.equal(runs, 2);
});
