// New planets: the choice where a mod goes, new land, and starting from empty land over the server.
import test from 'node:test'; import assert from 'node:assert/strict';
import { promises as fs } from 'node:fs'; import path from 'node:path';
import { Project } from '../shared/project.js'; import { Ground, fillHoles, baseFrom } from '../shared/groundtools.js';
import { planetId, newPlanet, checkTarget, forExport, pathOf, aboutOf, ABOUT_MAX } from '../shared/target.js'; import { MODES, sortModes } from '../shared/modes.js'; import { jpegSize } from '../shared/jpeg.js';
import { LANDS, STEEP, landOf, fieldOf, makeLand, newLand, outside, SAMPLE, sampleBase } from '../shared/landscapes.js';
import { SCENE_FORMAT } from '../gamemaps.mjs'; import { server } from './game.test.mjs'; import { world } from './actions.test.mjs';
const near = (a, b, e = 0.01) => assert.ok(Math.abs(a - b) <= e, `${a} is not ${b}`), DEG = 180 / Math.PI;

test('the id of a planet is made from its name, and never one that is taken', () => {
  assert.equal(planetId('My planet'), 'My_planet'); assert.equal(planetId('  Été d\'or! '), 'Ete_dor'); assert.equal(planetId('3 suns'), 'Planet_3_suns'); assert.equal(planetId('***'), 'Planet'); assert.equal(planetId('Hoth 01', ['hoth_01', 'Hoth_01_2']), 'Hoth_01_3');
  for (const n of ['x'.repeat(80), '星', '_a_', 'a'.repeat(35) + ' b']) assert.match(planetId(n, [planetId(n)]), /^[A-Za-z][A-Za-z0-9_]{0,39}$/);
});
test('a planet keeps its id and its settings when it gets another name or another place', () => {
  const play = ['Mode9', 'Blast'], a = newPlanet({ name: ' My  planet ' }, { play }); assert.deepEqual(a, { kind: 'new', name: 'My planet', path: pathOf('My_planet'), modes: ['Blast', 'Mode9'], menus: true, cover: null });
  const b = newPlanet({ name: 'Other', menus: false, modes: ['Mode9'] }, { play, old: a, taken: ['Other'] }); assert.equal(b.path, a.path); assert.deepEqual([b.name, b.menus, b.modes], ['Other', false, ['Mode9']]); assert.equal(newPlanet({}, { play, old: { ...b, modes: ['Mode9', 'Gone'] } }).modes.length, 1);
  assert.throws(() => newPlanet({ name: ' ' }, { play }), /name/); assert.throws(() => newPlanet({ name: 'A' }, { play: [] }), /yet/); assert.throws(() => newPlanet({ name: 'A', modes: ['Mode1'] }, { play }), /no mode "Mode1"/); assert.throws(() => newPlanet({ name: 'A', modes: [] }, { play }), /at least one/);
  assert.deepEqual(forExport({ kind: 'replace', level: 'A/B', planet: a }), { kind: 'replace', level: 'A/B' }); for (const m of Object.values(MODES)) assert.ok(m.name); assert.deepEqual(sortModes(['Zz', 'Mode9', 'Blast', 'Blast']), ['Blast', 'Mode9', 'Zz']);
});
test('the places of a planet get names, and only names that make sense', () => {
  const play = ['Mode1'], a = newPlanet({ name: 'A', places: { area: ' Thawing  Forest ', B: 'Pine Ridge', A: 'Boulder Field' } }, { play }); assert.deepEqual(a.places, { A: 'Boulder Field', B: 'Pine Ridge', area: 'Thawing Forest' }); assert.deepEqual(Object.keys(a.places), ['A', 'B', 'area']); assert.deepEqual(newPlanet({ places: { planet: ' Alderaan ' } }, { play, old: a }).places, { ...a.places, planet: 'Alderaan' });
  const b = newPlanet({ name: 'Other', places: { B: null, C: 'Clearing' } }, { play, old: a }); assert.deepEqual(b.places, { A: 'Boulder Field', C: 'Clearing', area: 'Thawing Forest' }); assert.deepEqual(newPlanet({ menus: false }, { play, old: b }).places, b.places); assert.ok(!('places' in newPlanet({ places: null }, { play, old: b }))); assert.ok(!('places' in newPlanet({ name: 'A' }, { play })));
  for (const [places, why] of [[{ Z: 'x' }, /no place "Z"/], [{ A: ' ' }, /needs a name/], [{ A: 5 }, /needs a name/], [{ A: 'x'.repeat(41) }, /longer than 40/], ['x', /needs names/], [[], /needs names/]]) assert.throws(() => newPlanet({ name: 'A', places }, { play }), why);
  assert.deepEqual(checkTarget(JSON.parse(JSON.stringify(a))), a); assert.deepEqual(forExport(a).places, a.places); for (const places of ['x', { Z: 'x' }, { A: '' }, { A: ' x' }, { A: 1 }, []]) assert.equal(checkTarget({ ...a, places }), null);
});
test('a planet has a description of its own, and empty land never tells the story of the old map', () => {
  const play = ['Mode1'], a = newPlanet({ name: 'A', about: '  Snow melts.\n The war  does not. ' }, { play }); assert.equal(a.about, 'Snow melts. The war does not.'); assert.equal(newPlanet({ name: 'B' }, { play, old: a }).about, a.about); for (const about of [null, '', '  ']) assert.ok(!('about' in newPlanet({ about }, { play, old: a })));
  assert.throws(() => newPlanet({ name: 'A', about: 'x'.repeat(ABOUT_MAX + 1) }, { play }), /longer than/); assert.throws(() => newPlanet({ name: 'A', about: 5 }, { play }), /text/); assert.deepEqual(checkTarget(JSON.parse(JSON.stringify(a))), a); for (const about of [5, '', ' x', 'a  b', 'x'.repeat(ABOUT_MAX + 1)]) assert.equal(checkTarget({ ...a, about }), null);
  const b = newPlanet({ name: 'Thawing Forest', places: { planet: 'Alderaan' } }, { play }); assert.match(aboutOf(b, true), /Alderaan/); assert.equal(aboutOf(b, false), undefined); assert.equal(aboutOf(a, true), a.about); assert.match(aboutOf(newPlanet({ name: 'Dunes' }, { play }), true), /Dunes/);
});
test('projects remember their base and their target, and refuse nonsense', () => {
  const p = new Project({ level: 'Levels/A', game: 7, count: 10, base: 'bare', target: newPlanet({ name: 'My planet' }, { play: ['Blast'] }) }), text = JSON.stringify(p), raw = JSON.parse(text); assert.equal(raw.version, 2); assert.equal(raw.base, 'bare'); assert.equal(JSON.stringify(Project.parse(raw)), text);
  const plain = JSON.parse(JSON.stringify(new Project({ level: 'Levels/A', game: 7, count: 10 }))); assert.ok(!('base' in plain) && !('target' in plain)); assert.equal(JSON.stringify(Project.parse(plain)), JSON.stringify(plain));
  const t = raw.target; for (const bad of [{ base: 'half' }, { target: 'x' }, { target: {} }, ...[{ path: '../x' }, { path: 'Custom/Levels/A/B' }, { name: 'x'.repeat(41) }, { name: '' }, { modes: [] }, { modes: ['a b'] }, { menus: 1 }, { cover: '../a.jpg' }, { cover: 'a.png' }].map((x) => ({ target: { ...t, ...x } })), { target: { kind: 'replace', level: '..' } }, { target: { kind: 'replace', level: 'A', planet: {} } }]) assert.throws(() => Project.parse({ ...raw, ...bad }), /damaged/, JSON.stringify(bad));
  assert.deepEqual(checkTarget({ kind: 'replace', level: 'A/B', more: 1 }), { kind: 'replace', level: 'A/B' });
});

// The slope at a point of the finished land, in degrees.
const slope = (g, x, z) => Math.atan(Math.hypot(g.height(x + 1, z) - g.height(x, z), g.height(x, z + 1) - g.height(x, z))) * DEG;
test('every land can be walked, is gentle where players start, and ends without a step', () => {
  // A canyon with steep walls runs through the field.
  const canyon = (x, z) => sampleBase(x, z) - 90 * Math.exp(-(((x + z * 0.4) / 40) ** 4)), field = fieldOf(SAMPLE), { spots } = SAMPLE.features.ground;
  for (const kind of Object.keys(LANDS)) for (const [k, size] of [[0, 0], [2, 1]]) {
    const l = LANDS[kind], land = { kind, height: l.height[k], size: l.size[size], rough: k / 2, seed: 11 + k }, g = new Ground(canyon, { lowest: 0, highest: 600 }), change = newLand(g, SAMPLE, land); assert.ok(change, kind);
    let steep = 0, spot = 0; for (let z = -260; z <= 260; z += 3) for (let x = -160; x <= 160; x += 3) if (outside(field.hull, x, z) < 0) steep = Math.max(steep, slope(g, x, z)); for (const [x, , z] of spots) for (let a = 0; a < 12; a++) for (const r of [0, 4, 8]) spot = Math.max(spot, slope(g, x + Math.round(Math.cos(a) * r), z + Math.round(Math.sin(a) * r)));
    assert.ok(steep < STEEP + 3.5, `${kind} is ${steep} steep`); assert.ok(spot < 25, `${kind} is ${spot} steep at a start place`);
    // At the edge of the known ground nothing changes; beside it hardly anything.
    for (let i = -520; i <= 520; i += 13) for (const [x, z] of [[i, -520], [i, 520], [-520, i], [520, i]]) near(g.change(x, z), 0); for (let i = -500; i <= 500; i += 13) near(g.change(i, -515), 0, 1);
  }
});
test('the same settings give the same land, another seed another one, and it undoes exactly', () => {
  const g = new Ground(sampleBase, { lowest: 0, highest: 600 }); g.brush('raise', 0, 0, { radius: 30, strength: 9 }, 1); g.brush('raise', 5000, 5000, { radius: 5, strength: 9 }, 1); const before = g.save(), change = newLand(g, SAMPLE, { kind: 'hills', seed: 4 }), after = g.save(); assert.equal(g.change(5000, 5000), 0);
  g.undo(change); assert.deepEqual(g.save(), before); g.redo(change); assert.deepEqual(g.save(), after); const h = new Ground(sampleBase, { lowest: 0, highest: 600 }); newLand(h, SAMPLE, { kind: 'hills', seed: 4 }); assert.deepEqual(h.save(), after); newLand(h, SAMPLE, { kind: 'hills', seed: 5 }); assert.notDeepEqual(h.save(), after);
  // The preview uses a coarser grid of the same land.
  const small = makeLand(fieldOf(SAMPLE), { kind: 'plain', seed: 4, rough: 0 }, sampleBase, { step: 10, highest: 600 }), i = Math.round((0 - small.z0) / 10) * small.nx + Math.round((0 - small.x0) / 10); newLand(h, SAMPLE, { kind: 'plain', seed: 4, rough: 0 }); near(small.heights[i], h.height(0, 0), 0.6);
});
test('land keeps to what the map allows, and to places that are known', () => {
  const low = new Ground(() => 20, { lowest: 0, highest: 60 }); newLand(low, SAMPLE, { kind: 'mountains', height: 140 }); for (let i = -300; i < 300; i += 7) assert.ok(low.height(i, i) > 0 && low.height(i, i) <= 60); for (const bad of [{ kind: 'sea' }, { height: 900 }, { kind: 'hills', size: '9' }, { seed: -1 }]) assert.throws(() => landOf(bad), /"(kind|height|size|seed)"/);
  const alone = fieldOf({ terrain: [{ x: 0, z: 0, size: 1025, step: 1 }, { x: -4000, z: -4000, size: 513, step: 16 }], start: [29000, 0, 0] }); assert.deepEqual(alone.center.map(Math.round), [512, 512]); assert.ok(alone.box[0] >= 0 && alone.box[2] <= 1024); assert.equal(fieldOf({ terrain: [] }), null);
  assert.deepEqual(jpegSize(Uint8Array.from([0xff, 0xd8, 0xff, 0xe0, 0, 4, 1, 1, 0xff, 0xc0, 0, 17, 8, 4, 56, 7, 128, 3, 0])), { width: 1920, height: 1080 }); assert.equal(jpegSize(Uint8Array.from([1, 2, 3])), null);
});
test('holes of the map are closed with the height around them', () => {
  const grids = [{ x: 0, z: 0, size: 5, step: 1, offset: 0 }, { x: -16, z: -16, size: 4, step: 16, offset: 100 }], f = new Float32Array(41).fill(20); f.fill(30, 25); f[12] = 0; f[13] = NaN; f[40] = 0; assert.ok(Number.isNaN(baseFrom(grids, f)(200, 200))); fillHoles(grids, f); assert.equal(f[12], 30); assert.equal(f[13], 30); assert.equal(f[0], 20); assert.ok(!(f[40] > 0));
});

const JPG = Buffer.from([0xff, 0xd8, 0xff, 0xc0, 0, 17, 8, 4, 56, 7, 128, 3, 0, 0, 0, 0]);
test('commands make new land that carries objects, and choose where the mod goes', async (t) => {
  const w = await world(t), more = { play: ['Blast', 'Mode9'], levels: ['Levels/MP/Hoth_01/Hoth_01', 'L'], taken: ['Test'] };
  let r = (await w.run({ do: 'shape', brush: 'raise', at: [50, 50], radius: 20, metres: 5 }, { do: 'new land', kind: 'plain', height: 4, seed: 3 }, { do: 'height', at: [100, 100] }, { do: 'find', name: 'crate' })).results; assert.equal(r[1].changed, true); assert.equal(w.raw.features.ground.land.seed, 3); near(r[3].objects[0].at[1], (await w.run({ do: 'height', at: [50, 50] })).results[0].heights[0]);
  await w.run({ do: 'shape', brush: 'raise', at: [50, 50], radius: 10, metres: 1 }); assert.equal(w.raw.features.ground.land.kind, 'plain'); await w.run({ do: 'original ground' }); assert.equal(w.raw.features.ground, undefined); r = (await w.run({ do: 'find', name: 'crate' })).results; near(r[0].objects[0].at[1], 10); await assert.rejects(w.run({ do: 'new land', kind: 'sea' }), /"kind" is plain/); assert.ok(!r[1]?.note);
  // Places to start that lie outside the ground the editor knows are not passed over in silence.
  const f = path.join(w.folder, 'scene.json'), scene = JSON.parse(await fs.readFile(f)); scene.features.ground.spots = [[80, 10, 80, 0], [120, 10, 80, 0], [100, 10, 120, 0], [100, 10, 900, 0]]; await fs.writeFile(f, JSON.stringify(scene)); assert.match((await w.run({ do: 'new land', kind: 'plain' }, { do: 'original ground' })).results[0].note, /old ground: 1\.$/);
  const file = path.join(w.dir, 'front.jpg'); await fs.writeFile(file, JPG); r = (await w.run2(more, { do: 'target', planet: 'Test', cover: file })).results; assert.deepEqual(r[0].target, { kind: 'new', name: 'Test', path: pathOf('Test_2'), modes: ['Blast', 'Mode9'], menus: true, cover: 'front.jpg' }); assert.ok(await fs.stat(path.join(w.files, 'front.jpg')));
  await w.run2(more, { do: 'target', replace: 'hoth_01' }); assert.equal(w.raw.target.level, 'Levels/MP/Hoth_01/Hoth_01'); await w.run2(more, { do: 'target', planet: 'Renamed', menus: false }); assert.deepEqual([w.raw.target.path, w.raw.target.cover, w.raw.target.menus], [pathOf('Test_2'), 'front.jpg', false]); await w.run2(more, { do: 'target', modes: ['Blast'] }); assert.deepEqual(w.raw.target.modes, ['Blast']); await w.run2(more, { do: 'target', replace: 'original' }); assert.equal(w.raw.target.level, 'L');
  await fs.writeFile(file, JPG.subarray(0, 8)); for (const [c, text] of [[{ planet: 'A', cover: file }, /1920/], [{}, /planet/], [{ planet: 'A', replace: 'hoth_01' }, /either/], [{ replace: 'nowhere' }, /no map/], [{ planet: 'A', modes: ['Mode1'] }, /no mode/]]) { w.raw.target = undefined; await assert.rejects(w.run2(more, { do: 'target', ...c }), text); }
});

// Heights and paint made by another program, water of one kind, and scenery for far away.
test('land from another program: heights, paint and one kind of water', async (t) => {
  const w = await world(t), put = async (n, b) => { const f = path.join(w.dir, n); await fs.writeFile(f, b); return f; }, spot = path.join(w.folder, 'scene.json'), scene = JSON.parse(await fs.readFile(spot)); scene.bare = true; scene.features.water.bodies = [{ name: 'Sea' }, { name: 'Water' }]; await fs.writeFile(spot, JSON.stringify(scene));
  const h = new Float32Array(41 * 41).fill(25); h[0] = NaN; const land = await put('land.f32', Buffer.from(h.buffer)), paint = Buffer.alloc(12 + 24 + 8); paint.write('HFPT', 0, 'latin1'); paint.writeInt32LE(1, 4); paint.writeInt32LE(1, 8); [0, 0, 100].forEach((v, i) => paint.writeFloatLE(v, 12 + 4 * i)); [2, 2, 2].forEach((v, i) => paint.writeInt32LE(v, 24 + 4 * i));
  const mask = await put('snow.bin', paint), heights = { do: 'heights', file: land, x: 30, z: 30, wide: 41, long: 41 }; await assert.rejects(w.run({ do: 'paint', file: mask }), /Shape the ground first/);
  const r = (await w.run(heights, { do: 'height', at: [50, 50] }, { do: 'find', name: 'crate' }, { do: 'paint', file: mask, tile: 5, grass: 0.5 }, { do: 'water', only: 'Sea' })).results; assert.ok(Math.abs(r[1].heights[0] - 25) < 0.01); assert.ok(Math.abs(r[2].objects[0].at[1] - 25) < 0.01);
  assert.deepEqual(w.raw.features.ground.paint, { file: 'paint.bin', tile: 5, grass: 0.5 }); assert.deepEqual(w.raw.features.water, { only: 'Sea' }); assert.deepEqual(await fs.readFile(path.join(w.files, 'paint.bin')), paint);
  await w.run({ do: 'shape', brush: 'raise', at: [50, 50], radius: 10, metres: 1 }); assert.equal(w.raw.features.ground.paint.file, 'paint.bin'); await w.run({ do: 'paint', file: null }, { do: 'water', only: null }); assert.equal(w.raw.features.ground.paint, undefined); assert.equal(w.raw.features.water, undefined);
  for (const [c, text] of [[{ ...heights, wide: 40 }, /bytes/], [{ do: 'paint', file: land }, /not a paint file/], [{ do: 'water', only: 'Lava' }, /Sea, Water/]]) await assert.rejects(w.run(c), text);
});

const LEVEL = 'Levels/MP/Test_01/Test_01', MAP = 'levels-mp-test-01-test-01';
const tool = (state) => async (root, args, line) => {
  if (args[0] === 'maps') return fs.writeFile(args[3], JSON.stringify({ format: 2, pictures: [], maps: [{ level: LEVEL, name: 'Test_01', title: 'THE TEST', planet: 'HOTH', modes: ['BLAST'], ...state.map }, { level: 'Levels/MP/Old_01/Old_01', name: 'Old_01', title: 'OLD', planet: 'ENDOR', modes: [] }] }));
  if (args[0] === 'import') {
    (state.imports ??= []).push(args.slice(3)); await fs.mkdir(args[4]); const n = args[5] === 'bare' ? 2 : 100, m = new Float32Array(n * 12), size = 601; for (let i = 0; i < n; i++) m.set([1, 0, 0, 0, 1, 0, 0, 0, 1, 290 + i, 50, 300], i * 12); await fs.writeFile(path.join(args[4], 'transforms.bin'), Buffer.from(m.buffer)); await fs.writeFile(path.join(args[4], 'terrain.bin'), Buffer.from(new Float32Array(size * size).fill(50).buffer));
    return fs.writeFile(path.join(args[4], 'scene.json'), JSON.stringify({ format: SCENE_FORMAT, name: 'Test_01', level: LEVEL, game: 7, start: [300, 50, 300], terrain: [{ size, offset: 0, x: 0, z: 0, step: 1 }], bare: args[5] === 'bare' || undefined, nocopy: [], meshes: [], layers: [{ name: 'Art', on: true }], items: [{ name: 'O_Crate_01', copy: true, parts: [] }], features: { ground: { change: true, lowest: 0, highest: 200 }, water: { change: true, bodies: [], move: { min: -50, max: 50, step: 0.1 } } }, objects: Array(n).fill([0, 0, 0, 0, 0, -1]) }));
  }
  state.sent = JSON.parse(await fs.readFile(args[4], 'utf8')); await fs.mkdir(path.dirname(args[5]), { recursive: true }); return fs.writeFile(args[5], 'mod');
};
test('a planet from scratch: empty land is loaded, shaped, and exported as a planet of its own', async (t) => {
  const state = { map: { play: ['Mode9', 'Blast'], bare: true } }, { call, finish, gameDir } = await server(t, tool(state)), post = (p, v = {}) => call(p, 'POST', JSON.stringify(v)), [m, old] = (await call('/maps')).data.maps;
  assert.deepEqual(m.empty, { id: `${MAP}-bare`, loaded: false }); assert.deepEqual([old.play, old.bare, old.empty], [[], false, undefined]); assert.equal((await post('/projects', { base: 'bare' })).status, 409); assert.equal((await post('/maps/levels-mp-old-01-old-01-bare/load')).status, 404);
  await post(`/maps/${m.empty.id}/load`); assert.equal((await finish()).state, 'done'); assert.equal(state.imports[0].at(-1), 'bare'); assert.equal((await call('/maps')).data.maps[0].loaded, false); assert.equal((await call('/maps')).data.maps[0].empty.loaded, true); assert.equal((await post('/projects', { map: MAP })).status, 409);
  const bad = await post('/projects', { base: 'bare', land: { kind: 'sea' } }); assert.equal(bad.status, 422); assert.match(bad.data.error, /"kind"/); assert.equal((await call('/projects')).data.projects.length, 0);
  const { id } = (await post('/projects', { base: 'bare', title: 'My planet', land: { kind: 'hills', height: 10, seed: 3 } })).data, at = `/projects/${id}`, open = (await call(at)).data; assert.equal(id, 'my-planet'); assert.equal(open.map, m.empty.id); assert.equal(open.loaded, true); assert.equal(open.project.base, 'bare'); assert.equal(open.project.count, 2); assert.equal(open.project.revision, 1); assert.equal(open.project.features.ground.land.kind, 'hills'); assert.deepEqual(open.project.features.water, { hide: true }); assert.ok((await fs.stat(path.join(gameDir, 'projects', id, 'files', 'ground.bin'))).size > 9);
  assert.deepEqual(open.project.target, { kind: 'new', name: 'My planet', path: pathOf('My_planet'), modes: ['Blast', 'Mode9'], menus: true, cover: null }); const listed = (await call('/projects')).data.projects[0]; assert.equal(listed.map, m.empty.id); assert.equal(listed.target.name, 'My planet');
  // A second one with the same name is another planet.
  assert.equal((await call(`/projects/${(await post('/projects', { base: 'bare', title: 'My planet', target: { kind: 'new', menus: false } })).data.id}`)).data.project.target.path, pathOf('My_planet_2'));
  const customModes = (await post('/projects', { base: 'bare', title: 'Custom modes', land: { kind: 'dunes', seed: 9 }, target: { kind: 'new', modes: ['Mode9'] } })).data;
  assert.deepEqual((await call(`/projects/${customModes.id}`)).data.project.target.modes, ['Mode9']);
  const page = Project.parse(open.project); page.target = { ...page.target, cover: 'cover.jpg' }; await call(at, 'PUT', JSON.stringify(page)); await post(`${at}/export`); let done = await finish(); assert.equal(done.state, 'done', done.error); assert.equal(state.sent.base, 'bare'); assert.equal(state.sent.target.cover, null); assert.equal(state.sent.target.path, pathOf('My_planet')); assert.match(state.sent.description, /Adds the planet "My planet"/); assert.equal(done.result.target.kind, 'new');
  await call(`${at}/files/cover.jpg`, 'PUT', JPG); await post(`${at}/export`); await finish(); assert.equal(state.sent.target.cover, 'cover.jpg');
  assert.equal((await post(`${at}/run`, { commands: [{ do: 'target', replace: 'old_01' }] })).data.results[0].target.level, 'Levels/MP/Old_01/Old_01'); await post(`${at}/export`); done = await finish(); assert.deepEqual(state.sent.target, { kind: 'replace', level: 'Levels/MP/Old_01/Old_01' }); assert.match(state.sent.description, /Changes ENDOR, OLD/);
  const d = (await call(`${at}/describe`)).data; assert.equal(d.base, 'bare'); assert.deepEqual(d.play, ['Mode9', 'Blast']); assert.ok((await call('/guide')).data.lands.dunes);
});
test('maps that can\'t become planets still work as before', async (t) => {
  const state = { map: {} }, { call, finish } = await server(t, tool(state)), post = (p, v = {}) => call(p, 'POST', JSON.stringify(v)); assert.equal((await call('/maps')).data.maps[0].empty, undefined); assert.match((await post('/projects', { base: 'bare' })).data.error, /no empty land/);
  await post(`/maps/${MAP}/load`); await finish(); assert.equal(state.imports[0].length, 2); assert.equal((await post('/projects', { map: MAP, target: { kind: 'new' } })).status, 422); const { id } = (await post('/projects', { map: MAP })).data; await post(`/projects/${id}/export`); assert.equal((await finish()).result.target.level, LEVEL); assert.ok(!('target' in state.sent) && !('base' in state.sent));
});
