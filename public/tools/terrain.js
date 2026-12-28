// Shaping the ground with brushes, and the level of the water.
import { el, button, section, slider, check, muted, group, api, toast, show, guard } from '../ui.js';
import { landPicker } from '../landpicker.js';
import { LANDS, newLand } from '/shared/landscapes.js';
import { Ground, baseFrom, fillHoles } from '/shared/groundtools.js';
import { areaOf, followers, putBackAll, isOriginal } from '/shared/terrain.js';

const BRUSHES = [['raise', 'Raise', 'up', 'Pulls the ground up'], ['lower', 'Lower', 'down', 'Pushes the ground down'], ['smooth', 'Smooth', 'smooth', 'Softens bumps and edges'], ['flatten', 'Flatten', 'flat', 'Makes the ground level with where you start'], ['natural', 'Bumps', 'ground', 'Adds natural unevenness']];
const set = { kind: 'raise', radius: 12, soft: 0.7, power: 0.35, size: 12, follow: true };
let ground = null, dirty = false, stroke = null, over = null, waters = null, land = null, floats = null; // land: the settings the present land was made with
const can = (ed) => ed.scene('ground')?.change;

// Where the mouse points on the ground, through objects.
export function under(ed, x, y) {
  const { o, d } = ed.ray(x, y), above = (t) => { const h = ed.renderer.groundAt(o[0] + d[0] * t, o[2] + d[2] * t); return h == null ? null : o[1] + d[1] * t - h; }; let a = 0, was = above(0);
  for (let t = 1; t < 5000; t += Math.max(0.5, t * 0.012)) { const now = above(t); if (now != null && was != null && was > 0 && now <= 0) { let lo = a, hi = t; for (let k = 0; k < 18; k++) { const m = (lo + hi) / 2, h = above(m); if (h == null || h > 0) lo = m; else hi = m; } return { x: o[0] + d[0] * hi, z: o[2] + d[2] * hi }; } a = t; was = now; }
  return null;
}
// Copies changed heights to the view.
function refresh(ed, area) {
  if (!area) return; const { scene, terrain } = ed.renderer.data;
  scene.terrain.forEach((g, k) => { const lim = (v) => Math.max(0, Math.min(g.size - 1, v)), x0 = lim(Math.floor((area.x0 - g.x) / g.step)), x1 = lim(Math.ceil((area.x1 - g.x) / g.step)), z0 = lim(Math.floor((area.z0 - g.z) / g.step)), z1 = lim(Math.ceil((area.z1 - g.z) / g.step)); for (let z = z0; z <= z1; z++) for (let x = x0; x <= x1; x++) { const h = ground.height(g.x + x * g.step, g.z + z * g.step); if (h === h) terrain[k][z * g.size + x] = h; } ed.renderer.updateGround(k, x0, z0, x1, z1); }); ed.paint();
}
// Objects standing on the ground go up and down with it, in the same step.
// back: the original ground returns, so objects that were never moved, or were put back, already stand right.
// near: metres above the ground up to which an object belongs to it.
function follow(ed, change, back, near) {
  if (!set.follow) return []; const { state } = ed.S.project, t = ed.S.transforms, list = [];
  for (const id of [...Array(ed.count()).keys(), ...[...state.keys()].filter((i) => i >= ed.count())]) { const s = state.get(id); if ((back && !s) || s?.removed || !ed.renderer.byId.has(id) || ed.locked(id)) continue; list.push(s?.m ? [id, s.m[9], s.m[10], s.m[11]] : [id, t[id * 12 + 9], t[id * 12 + 10], t[id * 12 + 11]]); }
  return followers(ground, change, list, near).map(([id, up]) => { const m = ed.matrixOf(id).slice(); m[10] = Math.fround(m[10] + up); return [id, back && id < ed.count() && isOriginal(m, Array.from(t.subarray(id * 12, id * 12 + 12))) ? undefined : { ...state.get(id), m }]; });
}
function finish(ed, change, label, { back = false, next = land, near } = {}) {
  if (!change) return; const was = land; land = next; dirty = true; const objects = follow(ed, change, back, near); ed.record(label, (dir) => { dirty = true; land = dir === 'undo' ? was : next; refresh(ed, ground[dir](change)); }, objects); if (objects.length > 400) toast(`${objects.length} objects moved with the ground.`);
}
// One moment of the stroke, as strong as the time since the last one. Runs for every picture drawn, and for quick strokes also when the mouse moves or lets go.
function dab(ed) {
  if (!stroke || !over) return; const now = performance.now(), dt = Math.min(0.1, (now - stroke.at) / 1000); if (dt < 0.004) return; stroke.at = now; const strong = set.kind === 'smooth' || set.kind === 'flatten' ? set.power : 0.5 + set.power ** 2 * 29.5;
  refresh(ed, ground.brush(set.kind, over.x, over.z, { radius: set.radius, hardness: Math.min(0.9, 1 - set.soft), strength: set.kind === 'natural' ? Math.min(10, strong) : strong, level: stroke.level, size: set.size }, dt));
}
// Another land for the whole playing field, as one step.
const OVER = 12;
async function startOver(ed) {
  const p = landPicker({ scene: ed.S.scene, floats, land: land && { ...land } }); if (!await show('Start over with new land', [p.root, check('Move objects with the ground', set.follow, (v) => { set.follow = v; }), muted('This replaces everything you did to the ground so far. Ctrl+Z brings it back.')], [{ label: 'Cancel', value: false }, { label: 'Make this land', value: true, primary: true }], { wide: true })) return;
  toast('Making the land…'); await new Promise((r) => setTimeout(r, 30)); const change = newLand(ground, ed.S.scene, p.land); if (!change) return; refresh(ed, ground.redo(change)); finish(ed, change, 'New land', { next: p.land, near: OVER }); ed.drawPanel(true);
}
const LABELS = { raise: 'Raise the ground', lower: 'Lower the ground', smooth: 'Smooth the ground', flatten: 'Flatten the ground', natural: 'Bumps' };
// Painted patches on the ground: ground.paint = { file, layers, show }. "show" names the pictures of the base and the two layers, for this view only.
let paintKey = null;
async function showPaint(ed, saved = ed.get('ground')) {
  const paint = saved?.paint, textures = ed.get('textures') ?? {}, key = JSON.stringify([paint ?? null, (paint?.show ?? []).map((n) => textures[n]?.file)]); if (key === paintKey || !ed.renderer?.setPaint) return; paintKey = key; if (!paint) { ed.renderer.setPaint(null); return ed.paint(); }
  const b = await fetch(ed.fileUrl(paint.file), { cache: 'no-store' }).then((r) => r.arrayBuffer()), v = new DataView(b), rasters = []; let at = 12; if (new TextDecoder().decode(new Uint8Array(b, 0, 4)) !== 'HFPT') return;
  for (let i = v.getInt32(8, true); i > 0; i--) { const [x, z, step] = [0, 4, 8].map((o) => v.getFloat32(at + o, true)), [w, h, n] = [12, 16, 20].map((o) => v.getInt32(at + o, true)), from = new Uint8Array(b, at + 24, w * h * n), data = new Uint8Array(w * h * 2); for (let k = 0; k < w * h; k++) { data[k * 2] = from[k * n]; data[k * 2 + 1] = n > 1 ? from[k * n + 1] : 0; } rasters.push({ x, z, step, w, h, data }); at += 24 + w * h * n; }
  const plain = [[92, 98, 60], [225, 230, 238], [120, 120, 125]], pictures = await Promise.all(plain.map(async (c, k) => { const file = textures[paint.show?.[k]]?.file; if (!file) return c; try { return await createImageBitmap(await (await fetch(ed.fileUrl(file))).blob()); } catch { return c; } }));
  ed.renderer.setPaint({ rasters, pictures, tile: paint.tile }); ed.paint();
}
function drawWater(ed) {
  const e = ed.get('water'); if (!waters || !ed.renderer) return; ed.renderer.setWater(e?.hide ? null : waters.filter((w) => !e?.only || w.name === e.only).map((w) => ({ ...w, lift: e?.move ?? 0 }))); ed.paint();
}

export default {
  key: 'terrain', label: 'Terrain', ico: 'ground', available: (ed) => Boolean(ed.scene('ground') || ed.scene('water')), get hint() { return ground ? 'Drag over the ground to shape it. Hold right mouse to look around.' : ''; },
  async opened(ed) {
    ground = null; waters = null; dirty = false; stroke = null; land = ed.get('ground')?.land ?? null; const w = ed.scene('water');
    if (w) { const b = await ed.mapFile(w.file); waters = w.bodies.map((q) => ({ name: q.name, positions: new Float32Array(b, q.offset, q.vertices * 3), indices: new Uint32Array(b, q.indices, q.triangles * 3), colour: /sludge/i.test(q.name) ? [0.1, 0.09, 0.03] : [0.03, 0.12, 0.16], alpha: 0.72 })); drawWater(ed); }
    await showPaint(ed);
    if (!can(ed)) return; floats = new Float32Array(await ed.mapFile('terrain.bin')); if (ed.S.scene.bare) fillHoles(ed.S.scene.terrain, floats); ground = new Ground(baseFrom(ed.S.scene.terrain, floats), ed.scene('ground')); const saved = ed.get('ground');
    if (saved) { ground.load(await api(`/projects/${ed.S.id}/files/${encodeURIComponent(saved.file)}`, { raw: true }).then((r) => r.arrayBuffer())); for (const k of ground.tiles.keys()) { const [x, z] = k.split(',').map(Number); refresh(ed, areaOf([{ x, z }])); } }
  },
  restored(ed) { drawWater(ed); }, closed() { ground = waters = floats = null; paintKey = null; }, leave(ed) { ed.renderer.brush = null; ed.paint(); }, changed(ed, key) { if (key === 'water') drawWater(ed); if (key === 'ground' || key === 'textures') return showPaint(ed); },
  // The project was changed by a program: shows the new ground and gives the difference for undo.
  async adopt(ed, saved) {
    const file = saved?.file; await showPaint(ed, saved);
    if (!ground) return null; const next = new Ground(ground.base, ed.scene('ground')); if (file) next.load(await fetch(ed.fileUrl(file), { cache: 'no-store' }).then((r) => r.arrayBuffer())); const tiles = [];
    for (const k of new Set([...ground.tiles.keys(), ...next.tiles.keys()])) { const a = ground.tiles.get(k), b = next.tiles.get(k); if (a && b && a.every((v, i) => v === b[i])) continue; const [x, z] = k.split(',').map(Number); tiles.push({ x, z, before: a?.slice() ?? null, after: b?.slice() ?? null }); }
    if (!tiles.length) return null; const change = { tiles }; const was = land, now = land = saved?.land ?? null; refresh(ed, ground.redo(change)); return (dir) => { dirty = true; land = dir === 'undo' ? was : now; refresh(ed, ground[dir](change)); };
  },
  async save(ed) {
    if (!dirty || !ground) return; dirty = false; const f = ed.S.project.features;
    if (ground.empty) { delete f.ground; return; } try { await api(`/projects/${ed.S.id}/files/ground.bin`, { method: 'PUT', body: ground.save() }); f.ground = { file: 'ground.bin', ...(land ? { land } : {}), ...(f.ground?.paint ? { paint: f.ground.paint } : {}) }; } catch (e) { dirty = true; throw e; }
  },
  down(ed, x, y) { over = under(ed, x, y); if (!ground || !over) return; stroke = { level: ground.height(over.x, over.z), at: performance.now() - 16 }; ground.begin(); },
  move(ed, x, y) { if (!ground) return; over = under(ed, x, y); ed.renderer.brush = over && { ...over, radius: set.radius, inner: 1 - set.soft }; dab(ed); ed.paint(); },
  up(ed) { if (!stroke) return; dab(ed); stroke = null; finish(ed, ground.end(), LABELS[set.kind]); },
  frame: dab,
  draw(ed) {
    const g = ed.scene('ground'), w = ed.scene('water'), e = ed.get('water') ?? {}, put = (v, label, opts) => ed.set('water', v.hide || v.move || v.only ? v : undefined, label, opts), n = ground ? ground.tiles.size : 0, percent = (v) => `${Math.round(v * 100)}%`, brush = () => { if (ed.renderer.brush) Object.assign(ed.renderer.brush, { radius: set.radius, inner: 1 - set.soft }); };
    return [el('header', {}, el('h2', { textContent: 'Terrain' }), muted(n ? 'The ground of this map is changed.' : 'Shape the ground and set the level of the water.')),
      g && section('Shape the ground', 'ground', ground ? [el('div', { className: 'actions five' }, BRUSHES.map(([k, name, ico, tip]) => button(name, () => { set.kind = k; ed.drawPanel(true); }, { ico, title: tip, cls: set.kind === k ? 'on' : '' }))),
        slider('Size', set.radius, { min: 1, max: 80, step: 0.5, show: (v) => `${v} m`, onInput: (v) => { set.radius = v; brush(); } }), slider('Strength', set.power, { min: 0.05, max: 1, show: percent, onInput: (v) => { set.power = v; } }), slider('Soft edge', set.soft, { min: 0.1, max: 1, step: 0.05, show: percent, onInput: (v) => { set.soft = v; brush(); } }), set.kind === 'natural' && slider('Distance between bumps', set.size, { min: 4, max: 80, step: 1, show: (v) => `${v} m`, onInput: (v) => { set.size = v; } }),
        check('Move objects with the ground', set.follow, (v) => { set.follow = v; }, 'Objects that stand on the ground go up and down with it.'), n > 0 && group(button('Original ground', () => { const change = putBackAll(ground); refresh(ed, ground.redo(change)); finish(ed, change, 'Original ground', { back: true, next: null, near: land ? OVER : undefined }); ed.drawPanel(true); }, { ico: 'reset' })),
        el('div', { className: 'land-again' }, land && muted(`Your land started as ${LANDS[land.kind].name.toLowerCase()}.`), group(button('Start over with new land…', guard(() => startOver(ed)), { ico: 'dice', title: 'Hills, dunes, a valley, mountains and more for the whole playing field' }))),
        muted('Computer soldiers follow the new ground, but keep to their old paths. Leave those free of steep cliffs.')] : muted(`The ground of this map can't be changed: ${g.why ?? 'it uses a format the editor does not know'}.`)),
      w && section('Water', 'water', w.change ? [muted([...new Set(w.bodies.map((b) => b.name))].join(', ')), slider('Water level', e.move ?? 0, { min: -20, max: 20, step: 0.1, show: (v) => `${v > 0 ? '+' : ''}${(+v).toFixed(1)} m`, reset: 0, disabled: e.hide, onInput: (v) => put({ ...e, move: v }, 'Water level', { merge: 'water', redraw: false }), onDone: () => ed.seal() }), check('Remove the water', Boolean(e.hide), (v) => put({ ...e, hide: v || undefined }, v ? 'Remove the water' : 'Bring the water back')), muted('All water of the map moves together. Its colour can\'t be changed.')] : muted(`The water of this map can't be changed: ${w.why}.`))];
  },
};
