// Brings the user's own models (GLB or OBJ) onto the map.
import { el, button, section, muted, group, toast, guard, show } from '../ui.js';
import { importModel, drawable, COLLISION, LIMIT } from '/shared/ownmodels.js';
import { readSource, buildModel } from '/shared/modelfile.js';
import { forward } from '../math.js';
import { isAsset } from '/shared/project.js';
import { selectionHead, transformPanel } from './objects.js';

let loaded = new Map(); // model id -> file it was read from
const all = (ed) => ed.get('models')?.models ?? [], round = (v) => (v < 10 ? +v.toFixed(2) : Math.round(v));
const placed = (ed, id) => [...ed.S.project.state].filter(([, v]) => v.model === id).map(([i]) => i);
const files = (accept) => new Promise((ok) => { const i = el('input', { type: 'file', accept, multiple: true }); i.onchange = () => ok([...i.files]); i.oncancel = () => ok([]); i.click(); });

async function bring(ed, m) {
  const get = async (f) => { const r = await fetch(ed.fileUrl(f)); if (!r.ok) throw new Error(`A file of your model "${m.name}" is missing.`); return r; }, d = drawable(new Uint8Array(await (await get(m.file)).arrayBuffer())), images = new Map();
  for (const s of d.sections) if (s.texture && !images.has(s.texture)) images.set(s.texture, await createImageBitmap(await (await get(m.pictures?.[s.texture] ?? s.texture)).blob()));
  const mesh = ed.renderer.addMesh({ name: m.name, ...d, sections: d.sections.map((s) => ({ ...s, image: images.get(s.texture) })) }), old = ed.S.items.findIndex((i) => i.model === m.id), item = { name: m.name, model: m.id, parts: [{ mesh, m: null }] }; if (old < 0) ed.S.items.push(item); else ed.S.items[old] = item; loaded.set(m.id, m.file);
}
// Loads what the project uses and the view does not have yet.
async function sync(ed) { let fresh = false; for (const m of all(ed)) if (loaded.get(m.id) !== m.file) { await bring(ed, m); fresh = true; } if (fresh) ed.rebuild(); }

const spot = (ed) => { const { S, renderer } = ed, c = renderer.canvas, hit = ed.pick(c.clientWidth / 2, c.clientHeight / 2); if (hit && Math.hypot(...hit.point.map((v, i) => v - S.camera.pos[i])) < 400) return hit.point; const f = forward(S.camera.yaw, 0), x = S.camera.pos[0] + f[0] * 20, z = S.camera.pos[2] + f[2] * 20; return [x, renderer.groundAt(x, z) ?? S.camera.pos[1] - 5, z]; };
const room = (ed) => { if (ed.S.project.summary().models >= LIMIT.placed) throw new Error(`A map can hold ${LIMIT.placed} of your own objects.`); };
const newObject = (ed, model) => [ed.S.project.next++, { model, m: [1, 0, 0, 0, 1, 0, 0, 0, 1, ...spot(ed)].map(Math.fround) }];
function place(ed, m) { room(ed); const o = newObject(ed, m.id); ed.change(`Place ${m.name}`, [o]); ed.select([o[0]]); }

async function add(ed) {
  const list = all(ed); if (list.length >= LIMIT.models) throw new Error(`A map can hold ${LIMIT.models} different models.`); room(ed); const chosen = await files('.glb,.obj,.mtl,.png,.jpg,.jpeg'); if (!chosen.length) return;
  const data = await Promise.all(chosen.map(async (f) => ({ name: f.name, bytes: new Uint8Array(await f.arrayBuffer()) }))), source = readSource(data), { report } = buildModel(source, { scale: 1 }), tall = report.size[1];
  const name = el('input', { type: 'text', value: report.name.replace(/[_-]+/g, ' ').slice(0, 60), ariaLabel: 'Name' }), height = el('input', { type: 'number', min: 0.01, step: 0.1, value: round(tall), ariaLabel: 'Height in metres' }), size = muted(''), solid = el('select', {}, Object.entries(COLLISION).map(([v, t]) => el('option', { value: v, textContent: t, selected: v === 'box' })));
  const paint = () => { const k = height.value / tall; size.textContent = `${report.size.map((v) => round(v * k)).join(' × ')} m (width × height × depth). A soldier is 1.8 m tall.`; }; height.oninput = paint; paint();
  const field = (t, i) => el('label', { className: 'pick' }, el('span', { textContent: t }), i);
  if (!await show('Add your model', [field('Name', name), tall > 1e-4 ? field('Height in metres', height) : null, size, field('In the game', solid), muted(`${report.triangles.toLocaleString('en')} triangles, ${report.materials} ${report.materials === 1 ? 'material' : 'materials'}.`), ...report.notes.map(muted)].filter(Boolean), [{ label: 'Cancel', value: false }, { label: 'Add', value: true, primary: true }])) return;
  const wanted = +height.value, scale = tall > 1e-4 ? wanted / tall : 1; if (!(scale > 0)) throw new Error('The height needs to be a number above 0.');
  const { entry } = await importModel(data, list, { name: name.value.trim(), scale, collision: solid.value }, (n, bytes) => ed.upload(new Blob([bytes]), n)); await bring(ed, entry); const o = newObject(ed, entry.id);
  ed.set('models', { models: [...all(ed), entry] }, `Add ${entry.name}`, { changes: [o] }); ed.select([o[0]]); toast(`${entry.name} is on the map. Drag it into place.`);
}
function forget(ed, m) { const rest = all(ed).filter((x) => x.id !== m.id), gone = placed(ed, m.id).map((id) => [id, undefined]); ed.S.selected.clear(); ed.set('models', rest.length ? { models: rest } : undefined, `Remove ${m.name}`, { changes: gone }); }
const edit = (ed, m, change, label) => ed.set('models', { models: all(ed).map((x) => (x.id === m.id ? { ...x, ...change } : x)) }, label);

export default {
  key: 'models', label: 'Your models', ico: 'model', handles: true, selects: true, available: (ed) => Boolean(ed.scene('models')), hint: 'Add a GLB or OBJ file, then drag it into place.',
  async opened(ed) { loaded = new Map(); if (ed.scene('models')) await sync(ed); }, closed() { loaded.clear(); }, async restored(ed) { loaded.clear(); for (let i = ed.S.items.length - 1; i >= ed.S.scene.items.length; i--) if (!isAsset(ed.S.items[i].model)) ed.S.items.splice(i, 1); await sync(ed); },
  changed(ed, key) { if (key === 'models') guard(sync)(ed); }, adopted: (ed) => sync(ed),
  draw(ed) {
    const s = ed.scene('models'), list = all(ed), one = [...ed.S.selected].find((id) => ed.modelOf(id) && !isAsset(ed.modelOf(id)));
    return [one !== undefined ? selectionHead(ed) : el('header', {}, el('h2', { textContent: 'Your models' }), muted('Bring your own 3D objects onto the map: buildings, rocks, trees, statues.')),
      !s.possible ? el('div', { className: 'body' }, muted(`This map can't take your own models: ${s.why}`)) : [
        section('Models in this project', 'model', [list.map((m) => { const n = placed(ed, m.id).length; return el('div', { className: 'own' }, el('div', { className: 'own-head' }, el('b', { textContent: m.name }), el('small', { textContent: `${n}× on the map` })), el('select', { ariaLabel: 'In the game', onchange: (e) => edit(ed, m, { collision: e.target.value }, 'Solid or not') }, Object.entries(COLLISION).map(([v, t]) => el('option', { value: v, textContent: t, selected: (m.collision ?? 'none') === v }))),
          group(button('Place', guard(() => place(ed, m)), { ico: 'plus' }), n > 0 && button('Go to', () => ed.select([placed(ed, m.id)[0]], true), { ico: 'focus', only: true }), button('Remove', () => forget(ed, m), { ico: 'trash', only: true }))); }),
        group(button('Add model…', guard(() => add(ed)), { ico: 'upload', cls: 'primary' })), muted('GLB, or OBJ together with its MTL and pictures. Up to 8 materials. Glass and glowing parts become solid.')])], ...(one !== undefined ? transformPanel(ed) : [])].flat();
  },
};
