// Replaces the pictures on models and on the ground, or changes their colours.
import { el, button, section, slider, check, colour, muted, group, pickFile, toast, guard } from '../ui.js';
import { ROLES, canAdjust, channelParts, shortName, texturesOfMesh, usageText, searchTextures, adjustPixels, textureEdit, NO_ADJUST } from '/shared/textures.js';
import { selectionHead } from './objects.js';

let known = {}, query = '', open = null, shown = new Map(), pixels = new Map(), work = Promise.resolve(), busy = false;
const edits = (ed) => ed.get('textures') ?? {}, list = (ed) => ed.scene('textures').list, find = (ed, name) => list(ed).find((t) => t.name === name), png = (name, alpha = '') => `/api/extra/textures/${known[name].file}${alpha}.png`;
function put(ed, name, change, label, opts) { const all = { ...edits(ed) }, e = change && textureEdit({ ...all[name], ...change }); if (e) all[name] = e; else delete all[name]; ed.set('textures', Object.keys(all).length ? all : undefined, label, opts); }

// The original pictures come out of the game once, then stay on this computer.
let turn = Promise.resolve();
const fetchPreviews = (ed, names) => { const p = turn.then(() => fetchNow(ed, names)); turn = p.catch(() => {}); return p; };
async function fetchNow(ed, names) {
  const read = async () => { const r = await fetch('/api/extra/textures/previews.json', { cache: 'no-store' }); if (r.ok) known = { ...known, ...await r.json() }; }; let missing = names.filter((n) => !known[n]); if (!missing.length) return; await read(); missing = names.filter((n) => !known[n]);
  // An export or another map may be busy with the game files; wait for it.
  for (let n = 0; missing.length; n++) try { await ed.extra('textures', missing); await read(); for (const m of missing) known[m] ??= { error: 'This picture could not be read.' }; return; } catch (e) { if ((e.status !== 409 && !/still busy/.test(e.message)) || n > 200) { for (const m of missing) known[m] ??= { error: e.message }; throw e; } await new Promise((r) => setTimeout(r, 3000)); if (!ed.S.project) return; }
}
async function load(url) {
  const r = await fetch(url); if (!r.ok) throw new Error('A picture of this map is missing.'); let b; try { b = await createImageBitmap(await r.blob(), { premultiplyAlpha: 'none', colorSpaceConversion: 'none' }); } catch { throw new Error('The picture could not be read. Use PNG or JPG.'); }
  const k = Math.min(1, 1024 / Math.max(b.width, b.height)), c = new OffscreenCanvas(Math.max(1, Math.round(b.width * k)), Math.max(1, Math.round(b.height * k))), x = c.getContext('2d'); x.drawImage(b, 0, 0, c.width, c.height); return x.getImageData(0, 0, c.width, c.height);
}
// The picture as the game will show it. The fourth channel, such as the outline of leaves, stays the game's.
async function compose(ed, name, edit) {
  const key = `${name}|${edit.file ?? ''}`; let base = pixels.get(key);
  if (!base) { await fetchPreviews(ed, [name]); const p = known[name]; if (p?.error && !edit.file) return null; base = await load(edit.file ? ed.fileUrl(edit.file) : png(name)); if (p?.alpha) { const a = await load(png(name, '-a')); for (let y = 0; y < base.height; y++) for (let x = 0; x < base.width; x++) base.data[(y * base.width + x) * 4 + 3] = a.data[(Math.floor(y * a.height / base.height) * a.width + Math.floor(x * a.width / base.width)) * 4]; } pixels.set(key, base); if (pixels.size > 24) pixels.delete(pixels.keys().next().value); }
  const out = new ImageData(new Uint8ClampedArray(base.data), base.width, base.height); if (edit.adjust) adjustPixels(out.data, edit.adjust); return out;
}
// Brings the 3D view in line with the project. Runs one after another; a newer change skips older ones.
function sync(ed) { work = work.then(() => update(ed)).catch((e) => { console.error(e); toast(e.message, true); }); return work; }
async function update(ed) {
  const s = ed.scene('textures'); if (!s || !ed.S.project) return; const now = edits(ed), want = new Map(); for (const [name, e] of Object.entries(now)) { const t = find(ed, name); if (t?.role === 'color' && t.preview >= 0) want.set(t.preview, [name, e]); }
  for (const index of [...shown.keys()]) if (!want.has(index)) { ed.renderer.replaceTexture(index, null); shown.delete(index); }
  for (const [index, [name, e]] of want) { const k = JSON.stringify(e); if (shown.get(index) === k || JSON.stringify(edits(ed)[name]) !== k) continue; const image = await compose(ed, name, e); if (image && ed.S.project) { ed.renderer.replaceTexture(index, image); shown.set(index, k); } } ed.paint();
}

async function replace(ed, t) {
  const f = await pickFile('.png,.jpg,.jpeg'); if (!f) return; let b; try { b = await createImageBitmap(f); } catch { throw new Error('The picture could not be read. Use PNG or JPG.'); }
  if (Math.max(b.width, b.height) > 16384) throw new Error('That picture is larger than 16384 pixels.'); if (Math.abs(b.width / b.height / (t.w / t.h) - 1) > 0.02) toast(`The original is ${t.w} × ${t.h}. Your picture has another shape, so it will be stretched.`);
  put(ed, t.name, { file: await ed.upload(f, f.name) }, 'Replace picture');
}
const hex = (v) => `#${v.map((x) => Math.round(Math.max(0, Math.min(1, x)) * 255).toString(16).padStart(2, '0')).join('')}`, unhex = (h) => [1, 3, 5].map((i) => +(parseInt(h.slice(i, i + 2), 16) / 255).toFixed(3));
function card(ed, t) {
  const s = ed.scene('textures'), i = s.list.indexOf(t), e = edits(ed)[t.name], a = { ...NO_ADJUST, ...e?.adjust }, p = known[t.name], on = open === t.name, size = `${t.w} × ${t.h}`;
  const adjust = (key, v, opts) => put(ed, t.name, { adjust: { ...a, ...edits(ed)[t.name]?.adjust, [key]: v } }, 'Picture colours', opts), level = (label, key) => slider(label, a[key], { min: 0, max: 2, step: 0.01, reset: 1, show: (v) => `${Math.round(v * 100)}%`, onInput: (v) => adjust(key, v, { merge: `tex-${t.name}-${key}`, redraw: false }), onDone: () => ed.seal() });
  return el('div', { className: `tex${e ? ' edited' : ''}${on ? ' on' : ''}` }, el('button', { className: 'tex-head', title: t.name, onclick: () => { open = on ? null : t.name; ed.drawPanel(true); if (!on) guard(fetchPreviews)(ed, [t.name]).then(() => ed.drawPanel(true)); } },
    e?.file ? el('img', { src: ed.fileUrl(e.file), alt: '' }) : p?.file ? el('img', { src: png(t.name), alt: '' }) : el('i', { className: 'tex-none' }), el('span', {}, el('b', { textContent: ROLES[t.role].name }), el('small', { textContent: shortName(t) }), e && el('em', { textContent: e.file ?? 'Changed' }))),
  on && el('div', { className: 'body-in' }, muted(`${usageText(s, i)}. ${size} pixels.`), t.why ? muted(`This picture can't be changed, because ${t.why}.`) : [
    group(button(e?.file ? 'Another picture…' : 'Replace picture…', guard(() => replace(ed, t)), { ico: 'upload', cls: e ? '' : 'primary' }), e && button('Original', () => put(ed, t.name, null, 'Original picture'), { ico: 'reset' })),
    t.role === 'color' && canAdjust(t) && [level('Brightness', 'brightness'), level('Contrast', 'contrast'), level('Colourfulness', 'saturation'), colour('Tint', hex(a.tint), (v) => adjust('tint', unhex(v), { merge: `tex-${t.name}-tint`, redraw: false }), () => ed.seal())],
    t.role === 'normal' && e?.file && check('Bumps look inside out', Boolean(e.flipGreen), (v) => put(ed, t.name, { flipGreen: v }, 'Flip bumps'), 'For pictures made for DirectX, where green points down.'),
    t.role !== 'color' && muted(`Holds ${channelParts(t).map((c) => c.holds).join(', ') || 'surface settings'}. The 3D view here shows colours only; the game shows the rest.`)]));
}
function ofSelection(ed) {
  const s = ed.scene('textures'), found = new Map(); for (const id of ed.S.selected) { if (ed.modelOf(id)) continue; for (const p of ed.S.scene.items[ed.row(id)[2]].parts) for (const x of texturesOfMesh(s, p.mesh)) if (!found.has(x.texture)) found.set(x.texture, x); }
  return [...found.keys()].map((i) => s.list[i]).sort((a, b) => ROLES[a.role].order - ROLES[b.role].order);
}

export default {
  key: 'textures', label: 'Textures', ico: 'texture', selects: true, faint: true, available: (ed) => Boolean(ed.scene('textures')), hint: 'Click an object to see the pictures on it.',
  async opened(ed) { query = ''; open = null; shown = new Map(); pixels = new Map(); if (Object.keys(edits(ed)).length) sync(ed); }, ready: () => work,
  closed() { shown.clear(); pixels.clear(); }, restored(ed) { shown.clear(); return sync(ed); }, changed(ed, key) { if (key === 'textures') sync(ed); }, adopted: (ed) => sync(ed),
  draw(ed) {
    const s = ed.scene('textures'), mine = ofSelection(ed), changed = Object.keys(edits(ed)).map((n) => find(ed, n)).filter(Boolean), ground = (s.ground ?? []).map((i) => s.list[i]).sort((a, b) => ROLES[a.role].order - ROLES[b.role].order), color = mine.filter((t) => t.role === 'color').map((t) => t.name).filter((n) => !known[n]);
    if (color.length && !busy) { busy = true; guard(fetchPreviews)(ed, color.slice(0, 40)).then(() => { busy = false; if (ed.S.tool === 'textures') ed.drawPanel(true); }); }
    const results = () => { const q = query.trim(); if (q.length < 2) return []; const hits = searchTextures(s, q).slice(0, 40); return hits.length ? hits.map((i) => card(ed, s.list[i])) : [muted('No picture has that name.')]; }, box = el('div', { className: 'texs' }, results()), input = el('input', { type: 'search', placeholder: 'Try wall, grass or metal', ariaLabel: 'Find a picture', value: query, oninput: () => { query = input.value; box.replaceChildren(...results()); } });
    return [ed.S.selected.size ? selectionHead(ed) : el('header', {}, el('h2', { textContent: 'Textures' }), muted('Click an object to see the pictures on it. A changed picture shows everywhere it is used.')),
      ed.S.selected.size > 0 && section('Pictures of this object', 'texture', [mine.length ? el('div', { className: 'texs' }, mine.map((t) => card(ed, t))) : muted([...ed.S.selected].every((id) => ed.modelOf(id)) ? 'Pictures of your own models and of objects from the library can\'t be changed here.' : 'This object has no pictures the editor can read.'), busy && muted('Reading pictures from the game…')]),
      changed.length > 0 && section('Changed pictures', 'check', el('div', { className: 'texs' }, changed.map((t) => card(ed, t)))), section('Find a picture', 'search', [input, box]),
      ground.length > 0 && section('Ground pictures', 'ground', [muted('What lies on the ground. The 3D view here does not show it, the game does.'), el('div', { className: 'texs' }, ground.map((t) => card(ed, t)))], { open: false })];
  },
};
