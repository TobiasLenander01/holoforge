// Move, turn, resize, copy and remove what stands on the map.
import { el, button, section, check, muted, group } from '../ui.js';
import { anglesOf, sizeOf, spinTo, moved, isAsset } from '/shared/project.js';

const PARTS = { Mode1: 'Supremacy', Mode9: 'Co-Op', HeroesVsVillains: 'Heroes vs Villains', GameModes: 'Shared by all modes' };
let query = '';

// A number with a letter in front. Dragging the letter sideways changes the value.
function field(ed, letter, cls, value, step, set, disabled) {
  const digits = step < 1 ? 2 : 1, text = (v) => String(+v.toFixed(digits)), i = el('input', { type: 'number', step, value: text(value), disabled, ariaLabel: letter }), handle = el('b', { className: cls, textContent: letter, title: 'Drag sideways to change' });
  i.onchange = () => { const v = Number(i.value); if (i.value === '' || !Number.isFinite(v) || Math.abs(v) > 50000) i.value = text(value); else set(v); }; i.onkeydown = (e) => { if (e.key === 'Enter') i.blur(); }; i.onblur = () => setTimeout(() => ed.drawPanel()); i.onfocus = () => i.select();
  handle.onpointerdown = (e) => { if (disabled) return; e.preventDefault(); const x = e.clientX, key = `field${performance.now()}`; let v = value; handle.setPointerCapture(e.pointerId); ed.hold = true;
    handle.onpointermove = (m) => { v = value + Math.round((m.clientX - x) / 2) * step; set(v, key); i.value = text(v); }; handle.onpointerup = handle.onpointercancel = () => { handle.onpointermove = null; ed.hold = false; ed.seal(); }; };
  return el('label', { className: 'field', onclick: (e) => { if (e.target === handle) e.preventDefault(); } }, handle, i);
}

// Position, rotation and scale of what is selected. Used by every tool that works with objects.
export function transformPanel(ed) {
  const { S } = ed, id = [...S.selected][0], m = ed.matrixOf(id), a = anglesOf(m), stuck = [...S.selected].every(ed.locked), base = ed.baseOf(id), own = id < ed.count(), same = (x, y) => Math.abs(x - y) < 1e-4;
  const place = (k) => (v, key) => { const d = [0, 0, 0]; d[k] = v - ed.matrixOf(id)[9 + k]; ed.transform('Move', (x) => moved(x, ...d), key); }, turn = (k) => (v, key) => { const now = ed.matrixOf(id), next = a.slice(); next[k] = v; ed.spin(spinTo(now, next), key); };
  const resetButton = (label, fn, off) => button(label, fn, { ico: 'reset', disabled: stuck || off });
  return [
    section('Position', 'move', [el('div', { className: 'xyz' }, ['X', 'Y', 'Z'].map((l, k) => field(ed, l, l.toLowerCase(), m[9 + k], 0.05, place(k), stuck))), group(resetButton('Reset position', ed.reset.position, !own || [9, 10, 11].every((k) => same(m[k], base[k]))), button('Put on ground', ed.drop, { ico: 'drop', disabled: stuck }))]),
    section('Rotation', 'rotate', [el('div', { className: 'xyz' }, ['X', 'Y', 'Z'].map((l, k) => field(ed, l, l.toLowerCase(), a[k], 1, turn(k), stuck))), group(resetButton('Reset rotation', ed.reset.rotation, anglesOf(base).every((v, k) => Math.abs(v - a[k]) < 0.01)))]),
    section('Scale', 'scale', [field(ed, 'Size', 's', sizeOf(m), 0.01, (v, key) => { if (v > 0) ed.resize(v / sizeOf(ed.matrixOf(id)), key); }, stuck), group(resetButton('Reset size', ed.reset.size, same(sizeOf(m), sizeOf(base))))]),
  ];
}
export function selectionHead(ed) {
  const { S } = ed, ids = [...S.selected], id = ids[0], own = ed.family(id), one = ids.length === 1 || (ids.length === own.length && own.every((i) => S.selected.has(i))), s = one && S.project.state.get(id), layer = one && ed.layerOf(id);
  return el('header', {}, el('h2', { textContent: one ? ed.pretty(ed.nameOf(id)) : `${ids.length} objects selected` }), one && muted([layer && (PARTS[layer.group] ?? layer.group.replace(/_/g, ' ')), ids.length > 1 && 'with its water or lights', isAsset(ed.modelOf(id)) ? 'from the library' : ed.modelOf(id) ? 'your model' : id >= ed.count() ? 'a copy' : s && 'changed', ed.locked(id) && 'locked, so it can\'t be changed'].filter(Boolean).join(', ')),
    el('div', { className: 'actions' }, button('Copy', ed.copy, { ico: 'copy', title: 'Copy (Ctrl+D)' }), button('Remove', ed.remove, { ico: 'trash', title: 'Remove (Delete)' }), button('Go to', () => ed.lookAt(id), { ico: 'focus', title: 'Go to it (F)' }), button('Put back', ed.putBack, { ico: 'reset', title: 'Return it to how the game has it', disabled: !ids.some((i) => i < ed.count() && S.project.state.has(i)) })));
}

function results(ed) {
  const { S, renderer } = ed, q = query.trim().toLowerCase().split(/\s+/).filter(Boolean); if (!q.length) return [];
  const found = new Map(); S.scene.items.forEach((it, i) => { const n = it.name.toLowerCase(); if (it.parts.length && !ed.isExtra(it.name) && q.every((w) => n.includes(w))) found.set(i, []); });
  for (const id of renderer.byId.keys()) if (!ed.modelOf(id)) { const o = ed.row(id); if (S.layers[o[1]]) found.get(o[2])?.push(id); }
  const hits = [...found].filter(([, ids]) => ids.length).sort((a, b) => a[1].length - b[1].length).slice(0, 60); if (!hits.length) return [muted('No visible object has that name.')];
  return hits.map(([item, ids]) => { let turn = 0, order = null; return el('button', { title: 'Click again for the next one', onclick: () => { const alive = ids.filter((i) => renderer.byId.has(i)), c = S.camera.pos, far = (i) => { const m = ed.matrixOf(i); return Math.hypot(m[9] - c[0], m[11] - c[2]); }; if (!alive.length) return; order ??= alive.sort((a, b) => far(a) - far(b)); ed.select(ed.family(order[turn++ % order.length]), true); } }, el('span', { textContent: ed.pretty(S.scene.items[item].name) }), el('small', { textContent: `${ids.length}×` })); });
}
function parts(ed) {
  const { S, renderer } = ed, groups = new Map(), used = new Set(S.scene.objects.map((o) => o[1])); S.scene.layers.forEach((l, i) => { if (!groups.has(l.group)) groups.set(l.group, []); groups.get(l.group).push(i); });
  return [muted('Parts that load only in some modes or rounds start hidden.'), ...[...groups].filter(([, l]) => l.some((i) => used.has(i))).map(([g, l]) => check(PARTS[g] ?? g.replace(/_/g, ' '), l.some((i) => S.layers[i]), (on) => { for (const i of l) S.layers[i] = on; ed.paint(); })), check('Lights, effects and helpers', renderer.showHelpers, (on) => { renderer.showHelpers = on; ed.paint(); })];
}
function changes(ed) {
  const { S } = ed, { moved: a, removed: b, copied: c, models: d, assets: e } = S.project.summary(), gone = [...S.project.state].filter(([, v]) => v.removed).slice(-30).reverse();
  return [muted(a + b + c + d + e ? [`${a} moved`, `${b} removed`, `${c} copied`, d && `${d} of your models`, e && `${e} from the library`].filter(Boolean).join(', ') : 'Nothing changed yet.'), gone.length > 0 && el('div', { className: 'list' }, gone.map(([id]) => el('button', { title: 'Bring back', onclick: () => { ed.change('Bring back', [[id, undefined]]); ed.select([id], true); } }, el('span', { textContent: ed.pretty(ed.nameOf(id)) }), el('small', { textContent: 'bring back' }))))];
}

export default {
  key: 'objects', label: 'Objects', ico: 'cube', handles: true, selects: true, hint: 'Click an object and drag it. Hold right mouse to look around, W A S D to fly.',
  opened() { query = ''; },
  draw(ed) {
    const list = el('div', { className: 'list' }, results(ed)), box = el('input', { type: 'search', placeholder: 'Try fountain, crate or tree', ariaLabel: 'Find an object', value: query, oninput: () => { query = box.value; list.replaceChildren(...results(ed)); } });
    return [ed.S.selected.size ? selectionHead(ed) : el('header', {}, el('h2', { textContent: 'Nothing selected' }), muted('Click an object to select it, then drag it or its handles. Shift+click selects more.')), ...(ed.S.selected.size ? transformPanel(ed) : []),
      section('Find an object', 'search', [box, list]), section('Your changes', 'check', changes(ed)), section('Show parts of the map', 'layers', parts(ed), { open: false })];
  },
};
