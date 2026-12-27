// The commands for programs, on a small made-up map.
import test from 'node:test'; import assert from 'node:assert/strict';
import { promises as fs } from 'node:fs'; import os from 'node:os'; import path from 'node:path';
import { runCommands, describe, guide, COMMANDS, ActionError } from '../actions.mjs';
import { Project } from '../shared/project.js'; import { audioSeconds } from '../shared/audiolength.js'; import { shape } from '../shared/terrain.js'; import { Ground } from '../shared/groundtools.js';
import { pyramid, checker } from './models.test.mjs';
const near = (a, b, e = 0.01) => assert.ok(Math.abs(a - b) <= e, `${a} is not ${b}`);

// 200 x 200 m of flat ground at 10 m. Objects: a crate, a lamp with its light, a tree, a locked wall.
export async function world(t) {
  const dir = await fs.mkdtemp(path.join(os.tmpdir(), 'holoforge-act-')), folder = path.join(dir, 'map'), files = path.join(dir, 'files'); await fs.mkdir(folder); await fs.mkdir(files); t.after(() => fs.rm(dir, { recursive: true, force: true }));
  const spots = [[50, 10, 50], [60, 10, 50], [60, 10, 50], [80, 10, 80], [90, 10, 90]], names = ['O_NAB_CrateBig_01', 'PF_Lamp_Street_01', 'PF_Lamp_Street_01_nongroupable_autogen_gen3', 'O_NAT_Tree_01', 'O_Wall_01'];
  const scene = { name: 'Test_01', level: 'L', game: 7, start: [50, 10, 50], nocopy: [], layers: [{ name: 'Art', group: 'Art', on: true }, { name: 'Locked', group: 'Art', on: true, locked: true }], items: names.map((name) => ({ name, copy: true, parts: [{ mesh: 0, m: null }] })), meshes: [{ name: 'objects/crate_mesh', box: [-1, 0, -1, 1, 2, 1], sections: [] }], objects: spots.map((_, i) => [i === 4 ? 1 : 0, i === 4 ? 1 : 0, i, 0, 0, -1]), terrain: [{ size: 201, offset: 0, x: 0, z: 0, step: 1 }],
    features: { ground: { change: true, lowest: 0, highest: 100 }, water: { change: true, move: { min: -50, max: 50 }, bodies: [] }, models: { possible: true, limits: { models: 40, placed: 500 } }, planet: { name: 'Test', maps: ['a'], texture: { width: 64 } },
      textures: { parameters: ['_BaseColor'], maps: [], list: [{ name: 'x/T_Wall_CS', w: 64, h: 64, role: 'color', channels: 'CCCS', preview: 0, uses: 1 }, { name: 'x/T_Wall_NAM', w: 64, h: 64, role: 'normal', channels: 'NNA', preview: -1, uses: 1 }, { name: 'x/T_Array', w: 64, h: 64, role: 'detail', channels: '', preview: -1, uses: 1, why: 'it holds several pictures' }], meshes: [{ m: [[0, 0]] }] } } };
  await fs.writeFile(path.join(folder, 'scene.json'), JSON.stringify(scene)); await fs.writeFile(path.join(folder, 'transforms.bin'), Buffer.from(new Float32Array(spots.flatMap((p) => [1, 0, 0, 0, 1, 0, 0, 0, 1, ...p])).buffer)); await fs.writeFile(path.join(folder, 'terrain.bin'), Buffer.from(new Float32Array(201 * 201).fill(10).buffer));
  let raw = JSON.parse(JSON.stringify(new Project({ level: 'L', game: 7, count: 5, title: 'Test' })));
  const run2 = async (more, ...commands) => { const out = await runCommands({ raw, folder, files, library: path.join(dir, 'assets.json'), ...more }, commands); raw = JSON.parse(JSON.stringify(Project.parse(out.raw))); for (const [n, d] of out.files) await fs.writeFile(path.join(files, n), d); return out; }, run = (...commands) => run2({}, ...commands);
  return { dir, folder, files, run, run2, get raw() { return raw; }, source: () => ({ raw, folder, files, library: path.join(dir, 'assets.json') }) };
}
const refuses = (w, text, ...c) => assert.rejects(w.run(...c), (e) => { assert.ok(e instanceof ActionError, e.stack); assert.match(e.message, text); return true; });

test('every command explains itself, and its example uses only what it knows', () => {
  for (const [k, c] of Object.entries(COMMANDS)) { assert.ok(c.help.length > 10, k); assert.equal(c.example.do, k); for (const a of Object.keys(c.example)) assert.ok(a === 'do' || a in c.args, `${k}: ${a}`); for (const [, a] of c.run.toString().matchAll(/\bc\.([a-z]\w*)/gi)) assert.ok(a in c.args || ['lift', 'fog', 'family'].includes(a), `${k} uses ${a}`); } assert.ok(guide().commands.find);
});
test('finds, moves, copies and removes; what belongs together stays together', async (t) => {
  const w = await world(t), r = (await w.run({ do: 'find', name: 'lamp', as: 'lamp' }, { do: 'move', ids: 'lamp', by: [5, 0, 0] }, { do: 'copy', ids: 'lamp', by: [0, 0, 10], times: 2, as: 'more' }, { do: 'turn', ids: 'more', by: 90 }, { do: 'find', near: [65, 50], radius: 1 })).results;
  assert.equal(r[0].count, 1); assert.deepEqual(r[1].ids, [1, 2]); assert.deepEqual(r[2].ids, [5, 6, 7, 8]); near(r[4].objects[0].at[0], 65); assert.equal(w.raw.copies.length, 4);
  const again = (await w.run({ do: 'remove', ids: [5] }, { do: 'find', name: 'cratebig' }, { do: 'find', name: 'crate' })).results; assert.equal(again[0].count, 2); assert.equal(again[1].count, 1); assert.equal(again[2].count, 1); assert.equal(w.raw.copies.length, 2);
});
test('all or nothing: a mistake anywhere changes nothing', async (t) => {
  const w = await world(t), before = JSON.stringify(w.raw), ok = { do: 'move', ids: [0], by: [1, 0, 0] };
  await refuses(w, /Command 2 \(move\): Object 99/, ok, { do: 'move', ids: [99], by: [1, 0, 0] }); await refuses(w, /unknown/, ok, { do: 'fly' }); await refuses(w, /does not know "distance"/, { do: 'move', ids: [0], distance: 4 }); await refuses(w, /Nothing was changed/, { do: 'move', ids: [0], by: ['1', 0, 0] }); await refuses(w, /can't be changed/, { do: 'move', ids: [4], by: [1, 0, 0] });
  await refuses(w, /outside/, { do: 'move', ids: [0], by: [1e6, 0, 0] }); await refuses(w, /no music/, { do: 'song', file: 'x.mp3' }); await refuses(w, /named "x"/, { do: 'remove', ids: 'x' }); await assert.rejects(w.run(), ActionError); assert.equal(JSON.stringify(w.raw), before);
});
test('shaped ground carries objects, and putting it back leaves no trace', async (t) => {
  const w = await world(t), r = (await w.run({ do: 'shape', brush: 'raise', at: [50, 50], radius: 20, metres: 5 }, { do: 'height', at: [[50, 50], [120, 120], [999, 999]] }, { do: 'find', name: 'crate' })).results; near(r[1].heights[0], 15); near(r[1].heights[1], 10); assert.equal(r[1].heights[2], null); near(r[2].objects[0].at[1], 15); assert.deepEqual(w.raw.features.ground, { file: 'ground.bin' });
  const restored = (await w.run({ do: 'restore', ids: [0] }, { do: 'original ground' }, { do: 'find', name: 'crate' })).results; near(restored[2].objects[0].at[1], 10); assert.deepEqual(w.raw.edits, []); assert.equal(w.raw.features.ground, undefined);
});
test('a ramp goes evenly from one height to the other', () => {
  const g = new Ground(() => 10, { lowest: 0, highest: 100 }); shape(g, { brush: 'flatten', path: [[0, 0], [100, 0]], radius: 6, level: [10, 20] }); near(g.height(0, 0), 10); near(g.height(50, 0), 15); near(g.height(100, 0), 20); near(g.height(50, 30), 10); assert.throws(() => shape(g, { brush: 'dig', path: [[0, 0]] }), /Brushes/);
});
test('scatter keeps its distance, stays inside and repeats itself', async (t) => {
  const w = await world(t), c = { do: 'scatter', ids: [3], at: [120, 120], radius: 40, count: 60, apart: 4, seed: 5 }, find = { do: 'find', name: 'tree', state: 'changed', limit: 500 }, a = await runCommands(w.source(), [c, find]), b = await runCommands(w.source(), [c, find]); assert.deepEqual(a.raw, b.raw);
  const spots = a.results[1].objects.map((o) => o.at); assert.equal(spots.length, 60); spots.forEach((p, i) => { assert.ok(Math.hypot(p[0] - 120, p[2] - 120) <= 40.01); near(p[1], 10); spots.slice(0, i).forEach((q) => assert.ok(Math.hypot(p[0] - q[0], p[2] - q[2]) > 3.99)); }); assert.match((await w.run({ ...c, radius: 5, count: 100 })).results[0].note, /fitted/);
});
test('own models come in, stand on the ground, and go away again', async (t) => {
  const w = await world(t), file = path.join(w.dir, 'tower.glb'); await fs.writeFile(file, pyramid()); const r = (await w.run({ do: 'add model', files: [file], height: 9, collision: 'box', at: [100, 100], turn: 90, as: 'tower' }, { do: 'copy', ids: 'tower', by: [10, 0, 0] }, { do: 'copy', ids: [0], by: [3, 0, 0] })).results;
  near(r[0].size[1], 9); assert.equal(r[0].model, 'm1'); assert.equal(w.raw.features.models.placed.length, 2); near(w.raw.features.models.placed[0].m[10], 10); const m = w.raw.features.models.models[0]; assert.equal(m.name, 'tower'); for (const f of [m.file, ...Object.values(m.pictures)]) assert.ok((await fs.stat(path.join(w.files, f))).size > 0);
  // Results carry the numbers the objects have after saving: copies first, then own models.
  assert.deepEqual(r[2].ids, [5]); assert.deepEqual(r[0].ids, [6]); assert.deepEqual(r[1].ids, [7]); const f = (await w.run({ do: 'find', name: 'tower' })).results[0]; assert.deepEqual(f.objects.map((o) => o.id), [6, 7]); assert.ok(f.objects[0].high[1] > 18);
  await w.run({ do: 'model', model: 'tower', remove: true }); assert.equal(w.raw.features.models, undefined); assert.equal(w.raw.copies.length, 1); await refuses(w, /could not be read/, { do: 'add model', files: [path.join(w.dir, 'none.glb')] });
});
test('textures: replaced, coloured, refused with a reason', async (t) => {
  const w = await world(t), file = path.join(w.dir, 'my wall.png'); await fs.writeFile(file, checker(64, [255, 0, 0], [0, 0, 255])); await w.run({ do: 'texture', name: 'x/T_Wall_CS', file }, { do: 'texture', name: 'x/T_Wall_CS', brightness: 1.5 }); assert.deepEqual(w.raw.features.textures, { 'x/T_Wall_CS': { file: 'my wall.png', adjust: { brightness: 1.5, contrast: 1, saturation: 1, tint: [1, 1, 1] } } });
  assert.equal((await w.run({ do: 'textures', ids: [0] })).results[0].textures[0].name, 'x/T_Wall_CS'); await refuses(w, /because it holds several/, { do: 'texture', name: 'x/T_Array', file }); await refuses(w, /no colours/, { do: 'texture', name: 'x/T_Wall_NAM', brightness: 2 }); await refuses(w, /no picture/, { do: 'texture', name: 'nope', brightness: 2 }); await w.run({ do: 'texture', name: 'x/T_Wall_CS', original: true }); assert.equal(w.raw.features.textures, undefined);
});
test('planet and water keep to what the map allows', async (t) => {
  const w = await world(t), file = path.join(w.dir, 'p.png'); await fs.writeFile(file, checker(64, [255, 0, 0], [0, 0, 255])); await refuses(w, /kind/, { do: 'planet', picture: file }); await w.run({ do: 'planet', picture: file, kind: 'map', turn: 20 }, { do: 'water', level: -2 }); assert.equal(w.raw.features.planet.source.file, 'p.png'); assert.equal(w.raw.features.planet.texture, undefined); assert.deepEqual(w.raw.features.water, { move: -2 }); await refuses(w, /from -50 to 50/, { do: 'water', level: 80 }); await w.run({ do: 'original', what: 'planet' }, { do: 'water', level: 0 }); assert.deepEqual(w.raw.features, {});
  const d = await describe(w.source()); assert.equal(d.objects, 5); assert.equal(d.textures.count, 3); assert.equal(d.ground.change, true);
});
test('the length of music files is read from their headers', () => {
  const n = 44100 * 3, wav = Buffer.alloc(44 + n * 2); wav.write('RIFF', 0); wav.write('WAVEfmt ', 8); wav.writeUInt32LE(16, 16); wav.writeUInt32LE(88200, 28); wav.write('data', 36); wav.writeUInt32LE(n * 2, 40); near(audioSeconds(wav), 3); assert.equal(audioSeconds(Buffer.from('not music at all, sorry')), null);
  const frame = Buffer.alloc(417); frame.writeUInt32BE(0xfffb9000, 0); near(audioSeconds(Buffer.concat(Array(100).fill(frame))), 100 * 1152 / 44100, 0.001);
});
test('the library is searched by word and category, and only fitting objects are placed', async (t) => {
  const w = await world(t), make = (name, cat, sub, more) => ({ name, mesh: `${name}_mesh`, cat, sub, planet: 'Hoth', maps: [0], size: [2, 6, 2], ...more }), scene = JSON.parse(await fs.readFile(path.join(w.folder, 'scene.json'), 'utf8')); await refuses(w, /not made yet/, { do: 'library' });
  scene.features.assets = { possible: true, simple: true, refused: { reasons: ['its look is not on this map.'], shaders: ['Rock'] } }; await fs.writeFile(path.join(w.folder, 'scene.json'), JSON.stringify(scene));
  await fs.writeFile(path.join(w.dir, 'assets.json'), JSON.stringify({ format: 1, shaders: ['Rock', 'Leaf'], maps: ['L', 'Endor_01'], categories: ['Nature', 'Props'], list: [make('Objects/O_PineTree_01', 'Nature', 'Trees'), make('Objects/O_PineTree_02', 'Nature', 'Trees', { shaders: [0, 1] }), make('Objects/O_StreetLamp_01', 'Props', 'Lights', { shaders: [1], simple: true }), make('Other/O_NAB_CrateBig_01', 'Props', 'Crates'), make('Elsewhere/O_PineTree_01', 'Nature', 'Dead', { maps: [1] }), make('Objects/O_Door_01', 'Props', 'Doors', { why: 'it moves.' })] }));
  const r = (await w.run({ do: 'library', name: 'tree' }, { do: 'library' }, { do: 'library', name: 'tree', all: true }, { do: 'library', map: 'l', cat: 'Props' })).results; assert.equal(r[0].count, 3); assert.deepEqual(r[0].assets.map((a) => a.asset), ['Objects/O_PineTree_01', 'Elsewhere/O_PineTree_01']); assert.equal(r[3].assets.at(-1).look, 'simpler than in the game'); assert.deepEqual(r[1].categories, { Nature: { Trees: 2, Dead: 1 }, Props: { Lights: 1, Crates: 1, Doors: 1 } }); assert.match(r[2].assets.at(-1).cannotPlace, /look/); assert.equal(r[3].placeable, 2);
  // What the map has already becomes a plain copy.
  const p = (await w.run({ do: 'place asset', asset: 'objects/o_pinetree_01', at: [100, 100], as: 'pine' }, { do: 'copy', ids: 'pine', by: [5, 0, 0] }, { do: 'place asset', asset: 'Other/O_NAB_CrateBig_01', at: [30, 30] }, { do: 'find', name: 'pine' })).results; assert.equal(w.raw.features.assets.placed.length, 2); assert.equal(w.raw.features.assets.placed[0].asset, 'Objects/O_PineTree_01'); assert.deepEqual(w.raw.copies.map((c) => c.i), [0]); assert.deepEqual(p[2].ids, [5]); assert.deepEqual(p[3].objects.map((o) => o.id), [6, 7]); assert.equal(p[3].objects[0].state, 'from the library');
  // Same short name, but from another map: not a copy.
  await w.run({ do: 'place asset', asset: 'Elsewhere/O_PineTree_01', at: [40, 40], as: 'x' }); assert.equal(w.raw.features.assets.placed.at(-1).asset, 'Elsewhere/O_PineTree_01'); assert.equal(w.raw.copies.length, 1);
  await refuses(w, /can't be placed on this map: its look/, { do: 'place asset', asset: 'Objects/O_PineTree_02', at: [1, 1] }); await refuses(w, /it moves/, { do: 'place asset', asset: 'Objects/O_Door_01', at: [1, 1] }); await refuses(w, /has no/, { do: 'place asset', asset: 'nope', at: [1, 1] }); await w.run({ do: 'remove', ids: { name: 'pine' } }); assert.equal(w.raw.features.assets, undefined);
});
