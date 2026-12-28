// The editor: opens a map, handles the 3D view, selection, saving and export. Each tool is a module in tools/.
import { GameRenderer } from './gamerender.js';
import * as M from './math.js';
import { Gizmo, toScreen } from './gizmo.js';
import * as home from './home.js';
import { $, el, icon, button, toast, guard, show, api, runJob, isBusy, muted, safeName } from './ui.js';
import { Project, moved, resized, spun, sizeOf, MAX_COPIES, isAsset } from '/shared/project.js';
import { EXTRA, pretty, pairsOf, familyOf, copyable } from '/shared/objects.js';
import { LIMIT as OWN } from '/shared/ownmodels.js';
import { KINDS, shortName } from '/shared/assets.js';
import { fillHoles } from '/shared/groundtools.js';
import { fieldOf } from '/shared/landscapes.js';
import { cleanName } from '/shared/target.js';
import { drawGuide, guideOff } from './guide.js';
import { exportWizard, putCover, picture as coverPicture } from './exporter.js';
import tools from './tools.js';

const canvas = $('view');

export const S = { id: null, map: null, scene: null, transforms: null, project: null, items: [], camera: { pos: [0, 0, 0], yaw: 0, pitch: -0.3 }, selected: new Set(), layers: [], keys: new Set(), dirty: false, saving: null, follow: true, snap: false, mode: 'move', tool: null };
let renderer = null, stale = true, drag = null, look = null, saveTimer = 0, hand = null;
const paint = () => { stale = true; };
const banner = (text) => { $('banner').hidden = !text; $('banner').textContent = text ?? ''; };
const loading = (text) => { $('loading').hidden = !text; $('loading').textContent = text ?? ''; };
const saveState = (text, cls = '') => { $('save-state').textContent = text; $('save-state').className = cls; };

// ---------- objects ----------
const IDENTITY = [1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0];
const count = () => S.scene.objects.length, modelOf = (id) => S.project.state.get(id)?.model;
const row = (id) => S.scene.objects[S.project.source(id)];
const itemOf = (id) => (modelOf(id) ? S.items.findIndex((x) => x.model === modelOf(id)) : row(id)[2]);
const original = (i) => Array.from(S.transforms.subarray(i * 12, i * 12 + 12));
const matrixOf = (id) => S.project.state.get(id)?.m ?? original(S.project.source(id));
const baseOf = (id) => (modelOf(id) ? IDENTITY : original(S.project.source(id)));
const nameOf = (id) => (modelOf(id) ? S.items[itemOf(id)]?.name ?? (isAsset(modelOf(id)) ? shortName(modelOf(id)) : 'Your model') : S.scene.items[row(id)[2]].name);
const layerOf = (id) => (modelOf(id) ? null : S.scene.layers[row(id)[1]]);
const locked = (id) => !modelOf(id) && row(id)[0] === 1 && layerOf(id).locked;
const canCopy = (id) => { if (modelOf(id)) return true; return copyable(S.scene, S.nocopy, row(id)); };

// An object and its water or lights belong together.
const family = (id) => familyOf(id, { project: S.project, pairs: S.pairs, matrixOf, there: (i) => renderer.byId.has(i), nameOf });

function rebuild() {
  const list = [], { state } = S.project;
  for (let i = 0; i < count(); i++) { const s = state.get(i), o = S.scene.objects[i]; if (!s?.removed) list.push({ id: i, item: o[2], layer: o[1], m: s?.m ?? S.transforms.subarray(i * 12, i * 12 + 12) }); }
  // The user's own models are on a layer of their own that always shows.
  for (const [id, s] of state) if (id >= count()) { if (s.model) { const item = itemOf(id); if (item >= 0) list.push({ id, item, layer: S.scene.layers.length, m: s.m }); } else { const o = S.scene.objects[s.i]; list.push({ id, item: o[2], layer: o[1], m: s.m }); } }
  renderer.setObjects(list); for (const id of S.selected) if (!renderer.byId.has(id)) S.selected.delete(id); paint();
}
function change(label, changes, key) {
  const had = new Map(changes.map(([id]) => [id, renderer.byId.has(id)])); if (!S.project.change(label, changes, key)) return false;
  if (changes.every(([id, v]) => had.get(id) && v?.m)) { for (const [id, v] of changes) renderer.moveObject(id, v.m); paint(); } else rebuild();
  touched(); return true;
}
function touched(redraw = true) { S.dirty = true; saveState('Saving…'); clearTimeout(saveTimer); saveTimer = setTimeout(save, 900); if (redraw) drawPanel(); drawBar(); steps(); }
function editable(ids, quiet = false) {
  const stuck = ids.filter(locked); if (stuck.length && !quiet) toast(`${pretty(nameOf(stuck[0]))} can't be changed: this part of the map uses a format the editor doesn't know yet.`, true); return ids.filter((id) => !stuck.includes(id));
}
const withMatrix = (id, m) => { const s = S.project.state.get(id), r = m.map((v) => Math.fround(v)); return [id, s?.model ? { model: s.model, m: r } : id >= count() ? { i: s.i, m: r } : { m: r }]; };
const transform = (label, fn, key) => { const ids = editable([...S.selected]); if (ids.length) change(label, ids.map((id) => withMatrix(id, fn(matrixOf(id), id))), key); };

// Turning and the handles use the object's own origin, or its middle when the origin lies far away from what you see.
function pivot() { const id = [...S.selected][0]; if (id == null) return null; const m = matrixOf(id), p = m.slice(9), s = renderer.sphereOf(id); return s && Math.hypot(...p.map((v, k) => v - s.center[k])) > s.radius * 1.6 + 0.5 ? s.center : p; }
const spin = (rotation, key, center = pivot()) => transform('Turn', (m) => spun(m, rotation, center), key);
function resize(k, key) { const bad = [...S.selected].some((id) => { const s = sizeOf(matrixOf(id)) * k; return s < 0.02 || s > 500; }); if (bad) return toast('That is as far as the size goes.', true); transform('Resize', (m) => resized(m, k), key); }
const lift = (d) => transform('Raise or lower', (m) => moved(m, 0, d, 0), 'lift');
const reset = {
  position: () => transform('Reset position', (m, id) => (id < count() ? [...m.slice(0, 9), ...baseOf(id).slice(9)] : m)),
  rotation: () => transform('Reset rotation', (m, id) => { const b = baseOf(id), k = sizeOf(m) / sizeOf(b); return [...b.slice(0, 9).map((v) => v * k), ...m.slice(9)]; }),
  size: () => transform('Reset size', (m, id) => resized(m, sizeOf(baseOf(id)) / sizeOf(m))),
};
function remove() { const ids = editable([...S.selected]); if (!ids.length) return; S.selected.clear(); change(ids.length > 1 ? `Remove ${ids.length} objects` : 'Remove object', ids.map((id) => [id, id >= count() ? undefined : { removed: true }])); toast(`${ids.length > 1 ? `${ids.length} objects` : 'Object'} removed. Ctrl+Z brings it back.`); }
function copy() {
  const ids = [...S.selected].filter(canCopy); if (ids.length < S.selected.size) toast(`${pretty(nameOf([...S.selected].find((id) => !canCopy(id))))} can't be copied in this part of the map.`, true); if (!ids.length) return;
  const own = ids.map(modelOf).filter(Boolean), lib = own.filter(isAsset).length; if (lib && S.project.summary().assets + lib > KINDS.placed) return toast(`A map can hold ${KINDS.placed} objects from other maps.`, true); if (own.length > lib && S.project.summary().models + own.length - lib > OWN.placed) return toast(`A map can hold ${OWN.placed} of your own objects.`, true); if (S.project.copies + ids.length > MAX_COPIES) return toast(`A map can hold ${MAX_COPIES} copies.`, true);
  const r = M.right(S.camera.yaw), d = Math.min(8, Math.max(1, ...ids.map((id) => (renderer.sphereOf(id)?.radius ?? 1) * 1.2))), made = ids.map((id) => { const m = moved(matrixOf(id), r[0] * d, 0, r[2] * d).map((v) => Math.fround(v)), model = modelOf(id); return [S.project.next++, model ? { model, m } : { i: S.project.source(id), m }]; });
  S.selected = new Set(made.map(([id]) => id)); change('Copy', made); toast('Copied. Drag the copy into place.');
}
function putBack() { const ids = [...S.selected].filter((id) => id < count() && S.project.state.has(id)); if (ids.length) change('Put back', ids.map((id) => [id, undefined])); }
function drop() { transform('Put on the ground', (m) => { const y = renderer.groundAt(m[9], m[11]); return y == null ? m : moved(m, 0, y - m[10], 0); }); }
function step(dir) { const s = S.project[dir](); if (!s) return; for (const t of tools) t.changed?.(ed, s.feature); rebuild(); touched(); toast(`${dir === 'undo' ? 'Undid' : 'Redid'}: ${s.label}`); }

function lookAt(id) {
  const s = renderer.sphereOf(id); if (!s) return; if (!modelOf(id)) S.layers[row(id)[1]] = true; paint();
  // Try angles until nothing stands in front of the object.
  const start = S.camera.yaw, d = Math.min(900, 4 + s.radius * 2.4), view = (yaw, pitch) => { const f = M.forward(yaw, pitch); S.camera = { yaw, pitch, pos: s.center.map((v, k) => v - f[k] * d) }; };
  for (const pitch of [-0.4, -0.9]) for (const turn of [0, 1, -1, 2, -2, 3, -3, 4]) { view(start + (turn * Math.PI) / 4, pitch); const hit = renderer.pick(S.camera, canvas.clientWidth / 2, canvas.clientHeight / 2, S.layers); if (hit && Math.hypot(...hit.point.map((v, k) => v - s.center[k])) < s.radius * 1.3 + 0.5) return; }
  view(start, -0.4);
}
// Where most of the map is, or the middle of the playing field when there is only land.
const middle = (scene) => { const f = scene.bare && fieldOf(scene); return f ? [f.center[0], scene.start[1], f.center[1]] : scene.start; };
// Look at the middle of the map from the lowest height where nothing is right in front of the camera.
// wide: farther away and flatter, so that empty land shows its horizon.
function openingView(x, y, z, wide = false) {
  const w = canvas.clientWidth, h = canvas.clientHeight; let best = null, most = -1;
  for (const up of [45, 80, 130, 200, 300]) for (let turn = 0; turn < 8; turn++) {
    const yaw = (turn * Math.PI) / 4, f = M.forward(yaw, 0), d = up * (wide ? 2.6 : 1.5), camera = { pos: [x - f[0] * d, y + up, z - f[2] * d], yaw, pitch: wide ? -0.26 : -0.5 }; let clear = 0;
    for (const [a, b] of [[0.5, 0.5], [0.2, 0.3], [0.8, 0.3], [0.2, 0.8], [0.8, 0.8], [0.5, 0.15]]) { const hit = renderer.pick(camera, w * a, h * b, S.layers); if (!hit ? b < 0.4 : Math.hypot(...hit.point.map((v, k) => v - camera.pos[k])) > up * 0.8) clear++; }
    if (clear > most) { most = clear; best = camera; } if (clear === 6) { S.camera = best; return; }
  }
  S.camera = best;
}
const select = (ids, go = false) => { S.selected = new Set(ids); if (go && ids.length) lookAt(ids[0]); paint(); drawPanel(); };

// ---------- saving ----------
async function save(force = false) {
  clearTimeout(saveTimer); if (S.saving) { await S.saving; if (!S.dirty) return; } if (!S.project || (!S.dirty && !force)) return;
  S.dirty = false; const { id, project } = S;
  S.saving = (async () => {
    try { for (const t of tools) await t.save?.(ed); const r = await api(`/projects/${id}${force === true ? '?force' : ''}`, { method: 'PUT', body: JSON.stringify(project) }); project.revision = r.revision; if (!S.dirty) saveState('All changes saved'); banner(); }
    catch (e) { S.dirty = true; saveState('Not saved', 'error'); if (e.status === 409) { const a = await show('Changed in another window', 'This map was also changed in another window. Which version do you want to keep?', [{ label: 'Open the other version', value: 'other' }, { label: 'Keep this one', value: 'mine', primary: true }]); if (a === 'mine') setTimeout(() => save(true)); else if (a === 'other') { S.dirty = false; setTimeout(() => location.reload()); } } else { if (e.offline) banner(e.message); else toast(e.message, true); saveTimer = setTimeout(save, 5000); } }
  })();
  await S.saving; S.saving = null;
}

// ---------- opening ----------
const loadMap = (map, name) => runJob(`Opening ${name}`, 'Holoforge is reading this map from the game. This happens once per map.', () => api(`/maps/${map}/load`, { method: 'POST' }));
// shown: what the map is called while it is read. The rest goes to the server (see createProject in gamemaps.mjs).
async function create({ loaded, shown, ...what }) { if (!loaded) await loadMap(what.map, shown); show(what.title, [muted(what.land ? 'Making your land…' : 'Making your project…')], [], { locked: true }); const { id } = await api('/projects', { method: 'POST', body: JSON.stringify(what) }).finally(() => $('dialog').close()); S.tool = null; await openProject(id); }
async function openProject(id) {
  const saved = await api(`/projects/${id}`), info = home.findMap(saved.map), name = saved.project.base === 'bare' ? 'the empty land' : info ? home.mapName(info) : 'your map'; if (!saved.loaded) await loadMap(saved.map, name);
  $('home').hidden = true; $('editor').hidden = false; loading(`Opening ${saved.project.title}…`); $('panel').replaceChildren();
  try {
    const get = (f) => api(`/maps/${saved.map}/files/${f}`, { raw: true }), read = (f) => get(f).then((r) => r.arrayBuffer());
    const [scene, transforms, meshes, textures, ground] = await Promise.all([get('scene.json').then((r) => r.json()), ...['transforms.bin', 'meshes.bin', 'textures.bin', 'terrain.bin'].map(read)]);
    let project = Project.parse(saved.project); S.dirty = false;
    if (project.game !== scene.game || project.count !== scene.objects.length) {
      if (!await show('The game was updated', 'Battlefront II changed since you edited this map, so your object changes no longer fit. You can start over on the new version. Your old changes stay in the backups.', [{ label: 'Cancel', value: false }, { label: 'Start over', value: true, primary: true }])) throw new Error('The map was not opened.');
      const next = new Project({ level: scene.level, game: scene.game, count: scene.objects.length, title: project.title }); next.revision = project.revision; next.features = project.features; next.base = project.base; next.target = project.target; delete next.features.ground; next.oldMusic = project.oldMusic; project = next; S.dirty = true;
    }
    if (saved.notice) toast(saved.notice, true);
    if (scene.bare) fillHoles(scene.terrain, new Float32Array(ground)); Object.assign(S, { id, map: saved.map, info, name, scene, transforms: new Float32Array(transforms), project, items: scene.items.slice(), nocopy: new Set(scene.nocopy.map(String)) }); S.selected.clear(); S.layers = [...scene.layers.map((l) => l.on), true];
    S.pairs = pairsOf(scene, S.transforms); renderer.setMap({ scene: { ...scene, items: S.items }, meshes, textures, terrain: scene.terrain.map((g) => new Float32Array(ground, g.offset, g.size * g.size)) });
    for (const t of tools) await t.opened?.(ed);
    rebuild(); const [x, y, z] = middle(scene); openingView(x, renderer.groundAt(x, z) ?? y, z, scene.bare);
    $('title').value = project.title; document.title = `${project.title} - Holoforge`; $('st-map').textContent = scene.bare ? `Empty land (${scene.name})` : `${name} (${scene.name})`; history.replaceState(null, '', `#${id}`); saveState('All changes saved'); if (S.dirty) touched(false);
    loading(''); useTool(S.tool ?? (scene.bare ? 'terrain' : 'objects')); steps();
  } catch (e) { S.project = null; S.scene = null; await goHome(); throw e; }
}
// A program changed the saved project (see actions.mjs): takes over the new version as one step that can be undone.
async function adopt() {
  const id = S.id; if (!id || !S.project || S.dirty || S.saving || drag || hand || isBusy() || $('dialog').open || document.hidden) return; const r = await fetch(`/api/projects/${id}/revision`).then((x) => x.json()).catch(() => null); if (!r || r.revision == null || r.revision <= S.project.revision || S.dirty || S.saving || S.id !== id) return;
  const { project: raw } = await api(`/projects/${id}`), next = Project.parse(raw), p = S.project; if (S.id !== id || S.dirty) return; if (next.count !== p.count) return void location.reload();
  const changes = [...new Set([...p.state.keys(), ...next.state.keys()])].filter((i) => JSON.stringify(p.state.get(i)) !== JSON.stringify(next.state.get(i))).map((i) => [i, next.state.get(i)]), was = { ...p.features }, now = next.features, keys = [...new Set([...Object.keys(was), ...Object.keys(now)])].filter((k) => k !== 'ground');
  const land = tools.find((t) => t.adopt), ground = await land?.adopt(ed, now.ground), put = (f) => { const g = p.features.ground; p.features = { ...f }; delete p.features.ground; if (g) p.features.ground = g; for (const t of tools) for (const k of keys) t.changed?.(ed, k); };
  p.record('Change from a program', (dir) => { put(dir === 'undo' ? was : now); ground?.(dir); }, changes); put(now); if (now.ground) p.features.ground = now.ground; else delete p.features.ground; p.next = Math.max(p.next, next.next); p.revision = next.revision; p.title = next.title; p.target = next.target; $('title').value = p.title; document.title = `${p.title} - Holoforge`;
  for (const t of tools) await t.adopted?.(ed); rebuild(); drawPanel(true); drawBar(); toast('A program changed this map. Ctrl+Z undoes it.');
}
setInterval(() => { if (!task) adopt().catch(console.error); }, 2000);

async function goHome() {
  if (S.project) { await save(); if (S.dirty) throw new Error('Your last changes could not be saved yet, so the map stays open.'); for (const t of tools) t.closed?.(ed); }
  S.project = S.scene = S.id = null; S.selected.clear(); $('gizmo').replaceChildren(); $('guide').hidden = true; $('editor').hidden = true; $('home').hidden = false; document.title = 'Holoforge'; history.replaceState(null, '', location.pathname); await home.refresh();
}

// ---------- interface ----------
const current = () => tools.find((t) => t.key === S.tool);
function useTool(key) { const next = tools.find((t) => t.key === key && (!t.available || t.available(ed))) ?? tools[0]; if (S.tool !== next.key) current()?.leave?.(ed); S.tool = next.key; next.enter?.(ed); if (S.project) steps(); drawRail(); drawPanel(true); drawBar(); paint(); $('panel').scrollTop = 0; }
function drawRail() { $('rail').replaceChildren(...tools.filter((t) => !t.available || t.available(ed)).map((t) => el('button', { className: t.key === S.tool ? 'on' : '', onclick: () => useTool(t.key) }, icon(t.ico), el('span', { textContent: t.label })))); }
function drawPanel(force = false) {
  const p = $('panel'), a = document.activeElement; if (!S.project || ed.hold || (force !== true && p.contains(a) && (a.type === 'number' || a.type === 'range' || a.type === 'color' || a.type === 'search' || a.type === 'text' || a.type === 'textarea'))) return;
  const top = p.scrollTop; p.replaceChildren(...[current().draw(ed)].flat().filter(Boolean)); p.scrollTop = top;
}
function drawBar() {
  $('btn-undo').disabled = !S.project?.past.length; $('btn-redo').disabled = !S.project?.future.length; const t = current(); $('hint').textContent = t?.hint ?? ''; $('hint').hidden = !t?.hint; $('modes').hidden = !t?.handles;
  const mode = (key, label, ico, n) => button(label, () => { S.mode = key; drawBar(); paint(); }, { ico, title: `${label} (${n})`, cls: S.mode === key ? 'on' : '' }), flag = (key, label, ico, title) => { const b = button(label, () => { S[key] = !S[key]; drawBar(); }, { ico, title }); b.setAttribute('aria-pressed', S[key]); return b; };
  $('modes').replaceChildren(mode('move', 'Move', 'move', 1), mode('rotate', 'Rotate', 'rotate', 2), mode('scale', 'Scale', 'scale', 3), el('i'), flag('follow', 'Ground', 'drop', 'Follow the ground when you drag an object'), flag('snap', 'Snap', 'magnet', 'Move in steps of 0.5 m, turn in steps of 15°'));
}

// Some tools finish their work only when it is needed, such as the loading screen movie.
async function prepare(progress) { for (const t of tools) await t.prepare?.(ed, progress); }
// A picture of the map as it is seen now, for the server list of Kyber.
async function cover() {
  const light = tools.find((t) => t.during), take = () => { const { style } = canvas, was = style.cssText, brush = renderer.brush; renderer.brush = null; try { return coverPicture((w, h) => { const dpr = Math.min(window.devicePixelRatio || 1, 1.5); Object.assign(style, { width: `${w / dpr}px`, height: `${h / dpr}px` }); renderer.draw(S.camera, S.layers, () => 0); return canvas; }); } finally { style.cssText = was; renderer.brush = brush; paint(); } };
  return light && ed.scene('light') ? light.during(ed, take) : take();
}
const setTarget = (target) => { if (JSON.stringify(S.project.target) === JSON.stringify(target)) return; S.project.target = target; touched(false); };
async function exportMod() {
  const { S: { id, map, name } } = ed; await exportWizard(ed, { cover, setTarget, map: home.findMap(map), async make(progress) {
    await prepare(progress); await save(); if (S.dirty) throw new Error('Your changes could not be saved yet, so nothing was exported.');
    const r = await runJob(null, '', () => api(`/projects/${id}/export`, { method: 'POST' }), progress); steps('export'); return r;
  }, async reload() { await loadMap(map, name); await openProject(id); } });
}
const steps = (made) => drawGuide(ed, exportMod, made);
function help() {
  const rows = [['Hold right mouse', 'Look around'], ['W A S D, Q E', 'Fly, down and up. Shift is faster'], ['Mouse wheel', 'Fly toward the pointer'], ['Click, Shift+click', 'Select one, select more'], ['Alt+click', 'Select without its water or lights'], ['Drag an object', 'Move it along the ground'], ['1, 2, 3', 'Handles for moving, turning and resizing'], ['Arrow keys', 'Move 10 cm. Shift: 1 m'], ['Page Up, Page Down', 'Raise, lower'], ['[ and ]', 'Turn 15°. Shift: 1°'], ['Ctrl+D', 'Copy'], ['Delete', 'Remove'], ['F', 'Go to the selected object'], ['Ctrl+Z, Ctrl+Y', 'Undo, redo']];
  show('Controls', [el('dl', {}, ...rows.flatMap(([a, b]) => [el('dt', { textContent: a }), el('dd', { textContent: b })]))], [{ label: 'Close', value: null, primary: true }]);
}

async function sameBytes(answer, blob) { const [a, b] = await Promise.all([answer.arrayBuffer(), new Response(blob).arrayBuffer()]), x = new Uint8Array(a), y = new Uint8Array(b); return x.length === y.length && x.every((v, i) => v === y[i]); }

// What the tools may use.
export const ed = { setTarget: (t) => setTarget(t),
  hold: false, S, get renderer() { return renderer; }, paint, change, transform, spin, resize, reset, lift, remove, copy, putBack, drop, select, lookAt, family, pivot, rebuild, touched, useTool, hasTool: (key) => { const t = tools.find((x) => x.key === key); return Boolean(t && (!t.available || t.available(ed))); }, drawPanel,
  count, row, itemOf, modelOf, matrixOf, baseOf, nameOf, pretty, layerOf, locked, canCopy, isExtra: (n) => EXTRA.test(n),
  scene: (key) => S.scene?.features?.[key] ?? null, get: (key) => S.project.features[key],
  // redraw: false while a slider is held, so the control under the pointer stays in place.
  // changes: objects that change in the same step.
  set(key, value, label, { merge = null, redraw = true, changes = [] } = {}) { if (!S.project.setFeature(key, value, label, merge, changes)) return; for (const t of tools) t.changed?.(ed, key); if (changes.length) rebuild(); paint(); touched(redraw); },
  record(label, run, changes) { S.project.record(label, run, changes); rebuild(); touched(); },
  seal() { S.project.seal(); drawPanel(true); },
  async upload(data, name) {
    // The same file is stored once; another one with the same name gets a number.
    const base = safeName(name); let file = base; for (let n = 2; ; n++) { const r = await fetch(this.fileUrl(file), { method: 'HEAD' }); if (!r.ok) break; if (+r.headers.get('content-length') === data.size && await sameBytes(await fetch(this.fileUrl(file)), data)) return file; file = base.replace(/(\.\w+)$/, ` ${n}$1`); }
    await api(`/projects/${S.id}/files/${encodeURIComponent(file)}`, { method: 'PUT', body: data }); return file; },
  fileUrl: (file) => `/api/projects/${S.id}/files/${encodeURIComponent(file)}`,
  extra: (tool, names, title = null, note = '') => runJob(title, note, () => api(`/maps/${S.map}/extra/${tool}`, { method: 'POST', body: JSON.stringify({ names }) })),
  mapFile: (f) => api(`/maps/${S.map}/files/${f}`, { raw: true }).then((r) => r.arrayBuffer()),
  pick: (x, y) => renderer.pick(S.camera, x, y, S.layers), screen: (p) => toScreen(renderer.matrices(S.camera).vp, canvas.clientWidth, canvas.clientHeight, p), ray: (x, y) => renderer.ray(S.camera, x, y),
};

// ---------- mouse and keys ----------
const at = (e) => { const r = canvas.getBoundingClientRect(); return [e.clientX - r.left, e.clientY - r.top]; };
const onPlane = (x, y, height) => { const { o, d } = renderer.ray(S.camera, x, y); if (Math.abs(d[1]) < 1e-4) return null; const t = (height - o[1]) / d[1]; return t > 0 && t < 3000 ? [o[0] + d[0] * t, o[2] + d[2] * t] : null; };
const gizmo = new Gizmo($('gizmo'), (p) => toScreen(renderer.matrices(S.camera).vp, canvas.clientWidth, canvas.clientHeight, p), {
  ray: (x, y) => renderer.ray(S.camera, x, y), camera: () => S.camera, point: at, snap: () => S.snap,
  begin() { const ids = editable([...S.selected]); hand = { ids, start: new Map(ids.map((i) => [i, matrixOf(i)])), key: `hand${performance.now()}` }; }, end() { hand = null; S.project?.seal(); drawPanel(true); paint(); },
  move(d) { change('Move', hand.ids.map((id) => withMatrix(id, moved(hand.start.get(id), ...d))), hand.key); },
  spin(r, center) { change('Turn', hand.ids.map((id) => withMatrix(id, spun(hand.start.get(id), r, center))), hand.key); },
  size(k) { const next = hand.ids.map((id) => [id, sizeOf(hand.start.get(id)) * k]); if (next.every(([, s]) => s >= 0.02 && s <= 500)) change('Resize', hand.ids.map((id) => withMatrix(id, resized(hand.start.get(id), k))), hand.key); },
});
canvas.addEventListener('contextmenu', (e) => e.preventDefault());
canvas.addEventListener('pointerdown', (e) => {
  if (!S.scene) return; canvas.focus(); try { canvas.setPointerCapture(e.pointerId); } catch { /* the pointer already went away */ }
  const [x, y] = at(e); if (e.button !== 0) { look = { x: e.clientX, y: e.clientY }; return; } if (current().down) { drag = { tool: current() }; drag.tool.down(ed, x, y, e); return; }
  const hit = renderer.pick(S.camera, x, y, S.layers), id = hit?.id ?? null, group = id == null ? [] : e.altKey ? [id] : family(id); paint(); if (id != null && !current().selects) useTool('objects');
  if (e.shiftKey) { if (id != null) { const off = S.selected.has(id); for (const i of group) if (off) S.selected.delete(i); else S.selected.add(i); } drawPanel(true); return; }
  if (id == null) { S.selected.clear(); drawPanel(true); return; } if (!S.selected.has(id) || e.altKey) S.selected = new Set(group); drawPanel(true); if (!current().handles) return;
  const ids = editable([...S.selected], true), from = onPlane(x, y, hit.point[1]); if (ids.length && from) drag = { x, y, from, height: hit.point[1], ids, start: new Map(ids.map((i) => [i, matrixOf(i)])), on: false, key: `drag${performance.now()}` };
});
canvas.addEventListener('pointermove', (e) => {
  if (!S.scene) return; const [x, y] = at(e);
  if (look) { S.camera.yaw -= (e.clientX - look.x) * 0.0035; S.camera.pitch = Math.max(-1.5, Math.min(1.5, S.camera.pitch - (e.clientY - look.y) * 0.0035)); look = { x: e.clientX, y: e.clientY }; paint(); return; }
  if (current()?.move) current().move(ed, x, y, e, Boolean(drag?.tool)); if (!drag || drag.tool || (!drag.on && Math.hypot(x - drag.x, y - drag.y) < 4)) return; drag.on = true; const to = onPlane(x, y, drag.height); if (!to) return;
  let dx = to[0] - drag.from[0], dz = to[1] - drag.from[1]; if (S.snap) { dx = Math.round(dx * 2) / 2; dz = Math.round(dz * 2) / 2; }
  change('Move', drag.ids.map((id) => { const m = drag.start.get(id), a = renderer.groundAt(m[9], m[11]), b = renderer.groundAt(m[9] + dx, m[11] + dz); return withMatrix(id, moved(m, dx, S.follow && a != null && b != null ? b - a : 0, dz)); }), drag.key);
});
const release = () => { if (drag?.tool) drag.tool.up?.(ed); else if (drag) S.project?.seal(); if (drag) { drag = null; drawPanel(true); } look = null; };
for (const t of ['pointerup', 'pointercancel', 'lostpointercapture']) canvas.addEventListener(t, release);
$('stage').addEventListener('wheel', (e) => { e.preventDefault(); if (!S.scene) return; const { d } = renderer.ray(S.camera, ...at(e)), k = -Math.sign(e.deltaY) * (e.shiftKey ? 40 : 10); for (let i = 0; i < 3; i++) S.camera.pos[i] += d[i] * k; paint(); }, { passive: false });

const typing = () => { const a = document.activeElement; return /^(INPUT|TEXTAREA|SELECT)$/.test(a?.tagName) && !['checkbox', 'range', 'color'].includes(a.type); };
window.addEventListener('keydown', (e) => {
  if ($('dialog').open || !S.scene || typing()) return; const ctrl = e.ctrlKey || e.metaKey, act = (fn) => { e.preventDefault(); fn(); };
  if (!ctrl && current()?.pressed?.(ed, e.code)) return e.preventDefault();
  if (ctrl) { if (e.code === 'KeyZ') act(() => step(e.shiftKey ? 'redo' : 'undo')); else if (e.code === 'KeyY') act(() => step('redo')); else if (e.code === 'KeyD') act(copy); else if (e.code === 'KeyS') act(guard(() => save())); return; }
  if (/^(Key[WASDQE]|Shift(Left|Right))$/.test(e.code)) { S.keys.add(e.code); return; } if (document.activeElement?.type === 'range' && /^(Arrow|Page)/.test(e.code)) return;
  const nudge = (r, f) => { const s = Math.round(S.camera.yaw / (Math.PI / 2)) * (Math.PI / 2), a = M.right(s), b = M.forward(s, 0), k = e.shiftKey ? 1 : 0.1; transform('Nudge', (m) => moved(m, (a[0] * r + b[0] * f) * k, 0, (a[2] * r + b[2] * f) * k), 'nudge'); }, turn = (deg) => { const a = (deg * Math.PI) / 180, c = Math.cos(a), s = Math.sin(a); if (S.selected.size) spin([c, 0, -s, 0, 1, 0, s, 0, c]); }, mode = (m) => () => { S.mode = m; drawBar(); paint(); };
  const keys = { Delete: remove, Backspace: remove, KeyF: () => { const id = [...S.selected][0]; if (id != null) lookAt(id); }, KeyH: help, Escape: () => select([]), Digit1: mode('move'), Digit2: mode('rotate'), Digit3: mode('scale'), BracketLeft: () => turn(e.shiftKey ? -1 : -15), BracketRight: () => turn(e.shiftKey ? 1 : 15), PageUp: () => lift(e.shiftKey ? 1 : 0.25), PageDown: () => lift(e.shiftKey ? -1 : -0.25), ArrowLeft: () => nudge(-1, 0), ArrowRight: () => nudge(1, 0), ArrowUp: () => nudge(0, 1), ArrowDown: () => nudge(0, -1) };
  if (keys[e.code]) act(keys[e.code]);
});
window.addEventListener('keyup', (e) => { S.keys.delete(e.code); if (/^(Arrow|Page)/.test(e.code)) S.project?.seal(); }); window.addEventListener('blur', () => { S.keys.clear(); release(); });

// ---------- frame loop: draws only when something changed ----------
let last = performance.now(), failures = 0, size = '';
function frame(now) {
  requestAnimationFrame(frame); const dt = Math.min(0.1, (now - last) / 1000); last = now; if (!S.scene || !$('loading').hidden || renderer.gl.isContextLost()) return;
  const on = (k) => (S.keys.has(k) ? 1 : 0), go = on('KeyW') - on('KeyS'), side = on('KeyD') - on('KeyA'), up = on('KeyE') - on('KeyQ'), c = S.camera;
  if (go || side || up) { const f = M.forward(c.yaw, c.pitch), r = M.right(c.yaw), v = ((on('ShiftLeft') || on('ShiftRight') ? 120 : 28) * dt) / Math.max(1, Math.hypot(go, side)); for (let i = 0; i < 3; i++) c.pos[i] = Math.max(-12000, Math.min(12000, c.pos[i] + (f[i] * go + r[i] * side) * v)); c.pos[1] += up * v; paint(); }
  current()?.frame?.(ed, dt); const now2 = `${canvas.clientWidth}x${canvas.clientHeight}@${devicePixelRatio}`; if (!stale && now2 === size) return;
  try {
    stale = false; size = now2; const mark = current()?.faint ? 2 : 1; renderer.draw(c, S.layers, (id) => (S.selected.has(id) ? mark : 0)); failures = 0; gizmo.draw(current()?.handles && !drag?.on && ![...S.selected].some(locked) ? pivot() : null, S.mode); current()?.overlay?.(ed, $('gizmo'));
    $('st-pos').textContent = `X ${c.pos[0].toFixed(0)}  Y ${c.pos[1].toFixed(0)}  Z ${c.pos[2].toFixed(0)}`; $('st-count').textContent = `${(count() + S.project.copies).toLocaleString('en')} objects`;
  } catch (e) { stale = true; if (failures++ === 0) console.error(e); if (failures === 30) banner('The 3D view has a problem. Your changes are saved. Reload this page to continue.'); }
}

// ---------- work for a program, in a hidden window ----------
const task = new URLSearchParams(location.search).get('task');
async function work() {
  const send = (what, body) => fetch(`/api/task/${task}/${what}`, { method: 'POST', body });
  try {
    const t = await api(`/task/${task}`); renderer = new GameRenderer(canvas); await openProject(location.hash.slice(1)); for (const x of tools) await x.ready?.();
    if (t.kind === 'prepare') { await prepare(() => {}); const p = S.project.target; if (p?.kind === 'new' && !p.cover) setTarget({ ...p, cover: await putCover(ed, await cover()) }); await save(); if (S.dirty) throw new Error('The finished pictures could not be saved.'); return await send('done', 'ok'); }
    // The camera stands at "from" and looks at "to", or goes to an object.
    if (t.object !== undefined) lookAt(t.object); if (t.from) S.camera.pos = t.from.slice(); if (t.to) { const d = t.to.map((v, i) => v - S.camera.pos[i]), l = Math.hypot(...d) || 1; S.camera.yaw = Math.atan2(d[0], d[2]); S.camera.pitch = Math.asin(d[1] / l); }
    if (t.select) S.selected = new Set(t.select); if (t.gameLight) { S.tool = 'light'; const l = tools.find((x) => x.key === 'light'); await l.show?.(ed); } if (t.boundary) tools.find((x) => x.key === 'boundary').reveal(ed, t.boundary);
    Object.assign(canvas.style, { width: `${t.width}px`, height: `${t.height}px`, position: 'fixed', zIndex: 9 }); renderer.showHelpers = false; await new Promise((r) => setTimeout(r, 50)); renderer.draw(S.camera, S.layers, (id) => (S.selected.has(id) ? 1 : 0));
    await send('done', await new Promise((r) => canvas.toBlob(r, 'image/png')));
  } catch (e) { await send('failed', e.message); }
}

// ---------- start ----------
canvas.addEventListener('webglcontextlost', (e) => { e.preventDefault(); banner('The graphics driver was reset. Restoring the view…'); });
canvas.addEventListener('webglcontextrestored', guard(async () => { if (S.scene) { renderer.init(); for (const t of tools) await t.restored?.(ed); rebuild(); } banner(); toast('3D view restored. Nothing was lost.'); }));
window.addEventListener('beforeunload', (e) => { if (S.dirty || S.saving) { save(); e.preventDefault(); } });
window.addEventListener('error', (e) => { if (e.error) toast(`Something went wrong, but your changes are kept: ${e.message}`, true); });
window.addEventListener('unhandledrejection', (e) => { console.error(e.reason); toast(`Something went wrong, but your changes are kept: ${e.reason?.message ?? e.reason}`, true); });
$('bar-buttons').replaceChildren(Object.assign(button('Undo', () => step('undo'), { ico: 'undo', only: true, title: 'Undo (Ctrl+Z)' }), { id: 'btn-undo' }), Object.assign(button('Redo', () => step('redo'), { ico: 'redo', only: true, title: 'Redo (Ctrl+Y)' }), { id: 'btn-redo' }), Object.assign(button('Steps', () => { guideOff(ed, !$('guide').hidden); steps(); }, { ico: 'steps', only: true, title: 'Show or hide the steps' }), { id: 'btn-steps' }), button('Controls', help, { ico: 'help', only: true, title: 'Controls (H)' }), button('Export mod', guard(exportMod), { ico: 'export', cls: 'primary', title: 'Make a mod file for Kyber' }));
$('btn-home').onclick = guard(goHome);
$('title').onchange = (e) => { if (!S.project) return; const p = S.project, was = p.title; p.title = e.target.value.trim() || was; e.target.value = p.title; if (p.target?.kind === 'new' && p.target.name === cleanName(was)) p.target = { ...p.target, name: cleanName(p.title) }; document.title = `${S.project.title} - Holoforge`; touched(false); }; $('title').onkeydown = (e) => { if (e.key === 'Enter') e.target.blur(); };

if (task) work(); else guard(async () => {
  await home.start({ project: openProject, create }); try { renderer = new GameRenderer(canvas); } catch (e) { $('home-note').textContent = e.message; return; }
  requestAnimationFrame(frame); const wanted = location.hash.slice(1); try { await home.refresh(); } catch (e) { $('home-note').textContent = e.message; throw e; } if (wanted && !isBusy()) await openProject(wanted);
})();
