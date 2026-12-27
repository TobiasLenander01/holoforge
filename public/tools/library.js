// The library: objects from every map of the game, with pictures, to search and place.
import { $, el, button, section, muted, group, toast, guard, api, runJob } from '../ui.js';
import { prepare, search, categories, placing, byLook, copiesHere, readAsset, shortName, KINDS, ASSET } from '/shared/assets.js';
import { isAsset } from '/shared/project.js';
import { forward } from '../math.js';

const PAGE = 60; let book = null, look = { text: '', cat: null, sub: null, planet: null, map: null }, shown = PAGE, way = () => ({ way: null, why: '' }), known = {}, pictures = new Map(), files = new Map(), wall = null, watcher = null, wanted = new Set(), busy = false, urgent = 0, loaded = new Set();
const name = (a) => shortName(a.name).replace(/^(O|PF|S\d*|MS)_/i, '').replace(/_/g, ' '), used = (ed) => [...new Set([...ed.S.project.state.values()].filter((v) => isAsset(v.model)).map((v) => v.model.slice(ASSET.length)))];

const learn = (ed) => { if (book && ed.S.scene) way = placing(book, ed.scene('assets'), copiesHere(ed.S.scene, ed.S.nocopy, book)); };
async function openBook() { if (book) return; const r = await fetch('/api/assets'); if (r.ok) { book = prepare(await r.json()); return; } await runJob('Making the library', 'Holoforge looks through all maps of the game. This happens once.', () => api('/assets', { method: 'POST' })); book = prepare(await api('/assets')); }

// ---------- shapes and pictures from the game ----------
async function preview(ed, names) {
  const read = async () => { const r = await fetch('/api/extra/assets/previews.json', { cache: 'no-store' }); if (r.ok) known = { ...known, ...await r.json() }; }; if (names.some((n) => !known[n])) await read(); const missing = names.filter((n) => !known[n]); if (!missing.length) return;
  for (let n = 0; ; n++) try { await ed.extra('assets', missing); await read(); for (const m of missing) known[m] ??= { error: 'The game has no shape for it.' }; return; } catch (e) { if ((e.status !== 409 && !/still busy/.test(e.message)) || n > 900) { for (const m of missing) known[m] ??= { error: e.message }; throw e; } await new Promise((r) => setTimeout(r, 400)); if (!ed.S.project) return; }
}
async function shape(n) { if (files.has(n)) return files.get(n); const k = known[n]; if (!k?.file) return null; const r = await fetch(`/api/extra/assets/${k.file}`); if (!r.ok) return null; const a = readAsset(new Uint8Array(await r.arrayBuffer())); files.set(n, a); if (files.size > 40) files.delete(files.keys().next().value); return a; }
// Draws pictures for the cards that are on screen, a handful at a time.
async function drawCards(ed) {
  if (busy) return; busy = true;
  try { while (wanted.size && wall && ed.S.project) { if (urgent) { await new Promise((r) => setTimeout(r, 300)); continue; } const names = [...wanted].slice(0, 24); for (const n of names) wanted.delete(n); await preview(ed, names); for (const n of names) { if (!ed.S.project) return; const a = await shape(n); pictures.set(n, a ? ed.renderer.snapshot(a, 176) : null); for (const c of wall?.querySelectorAll('.asset') ?? []) if (c.dataset.name === n) picture(c, n); } await new Promise((r) => setTimeout(r)); } } catch (e) { console.error(e); toast(e.message, true); } finally { busy = false; }
}
function picture(card, n) { const p = pictures.get(n), box = card.firstChild; if (p) { const c = el('canvas', { width: p.width, height: p.height }); c.getContext('2d').drawImage(p, 0, 0); box.replaceChildren(c); } else if (p === null) box.replaceChildren(el('small', { textContent: 'No picture' })); }

// ---------- on the map ----------
// Loads the shapes this project uses, so they show up.
async function sync(ed) {
  const need = used(ed).filter((n) => !loaded.has(n)); if (!need.length) return; urgent++; try { await preview(ed, need); } finally { urgent--; } let fresh = false;
  for (const n of need) { const a = await shape(n); if (!ed.S.project || loaded.has(n)) return; loaded.add(n); ed.S.items.push({ name: shortName(n), model: ASSET + n, parts: a ? [{ mesh: ed.renderer.addAsset(a), m: null }] : [] }); fresh = true; if (!a) toast(`${shortName(n)} can't be shown here, but it is in your map.`, true); } if (fresh) ed.rebuild();
}
const spot = (ed) => { const { S, renderer } = ed, c = renderer.canvas, hit = ed.pick(c.clientWidth / 2, c.clientHeight * 0.55); if (hit && Math.hypot(...hit.point.map((v, i) => v - S.camera.pos[i])) < 400) return hit.point; const f = forward(S.camera.yaw, 0), x = S.camera.pos[0] + f[0] * 25, z = S.camera.pos[2] + f[2] * 25; return [x, renderer.groundAt(x, z) ?? S.camera.pos[1] - 5, z]; };
async function place(ed, a) {
  const { way: how, why, i } = way(a); if (!how) throw new Error(`${name(a)} can't be placed here: ${why}`); const at = spot(ed); let value;
  if (how === 'copy') { const m = Array.from(ed.S.transforms.subarray(i * 12, i * 12 + 12)), s = Math.cbrt(Math.abs(m[0] * (m[4] * m[8] - m[5] * m[7]) - m[1] * (m[3] * m[8] - m[5] * m[6]) + m[2] * (m[3] * m[7] - m[4] * m[6]))) || 1; value = { i, m: [s, 0, 0, 0, s, 0, 0, 0, s, ...at] }; }
  else { const n = used(ed); if (ed.S.project.summary().assets >= KINDS.placed) throw new Error(`A map can hold ${KINDS.placed} objects from other maps.`); if (!n.includes(a.name) && n.length >= KINDS.kinds) throw new Error(`A map can hold ${KINDS.kinds} different objects from other maps.`); value = { model: ASSET + a.name, m: [1, 0, 0, 0, 1, 0, 0, 0, 1, ...at] }; }
  value.m = value.m.map(Math.fround); const id = ed.S.project.next++; ed.change(`Place ${name(a)}`, [[id, value]]); ed.useTool('objects'); ed.select([id]); const waiting = value.model && !loaded.has(a.name); if (waiting) guard(sync)(ed); toast(how === 'simple' ? `${name(a)} is on the map, with a simpler look than in the game.` : `${name(a)} is on the map. ${waiting ? 'Its shape appears in a moment.' : 'Drag it into place.'}`);
}

// ---------- the wall of cards over the view ----------
function openWall(ed) { if (!wall) { wall = el('div', { id: 'library' }); $('stage').append(wall); } drawWall(ed); }
function closeWall() { watcher?.disconnect(); watcher = null; wall?.remove(); wall = null; wanted.clear(); }
function drawWall(ed) {
  if (!wall || !book) return; watcher?.disconnect(); wanted.clear(); const hits = search(book, look), { list, can } = byLook(hits, way), top = wall.scrollTop;
  watcher = new IntersectionObserver((seen) => { for (const e of seen) if (e.isIntersecting) { if (e.target.dataset.more) { shown += PAGE; drawWall(ed); return; } if (!pictures.has(e.target.dataset.name)) wanted.add(e.target.dataset.name); } else wanted.delete(e.target.dataset.name); drawCards(ed); }, { root: wall, rootMargin: '150px' });
  const cards = list.slice(0, shown).map((a) => { const { way: how, why } = way(a), c = el('button', { className: `asset${how ? '' : ' off'}`, title: !how ? `Can't be placed here: ${why}` : how === 'simple' ? `Place ${name(a)}. This map lacks its original look, so it gets a simpler one.` : `Place ${name(a)}`, data: { name: a.name }, onclick: guard(() => place(ed, a)) }, el('i'), el('b', { textContent: name(a) }), el('small', { textContent: !how ? 'Not for this map' : [how === 'copy' ? 'On this map' : how === 'simple' ? 'Simpler look' : a.planet, a.size && `${Math.max(...a.size) < 10 ? Math.max(...a.size).toFixed(1) : Math.round(Math.max(...a.size))} m`].filter(Boolean).join(' · ') })); if (pictures.has(a.name)) picture(c, a.name); return c; });
  const more = list.length > shown && el('div', { data: { more: '1' }, className: 'muted', textContent: 'More…' }); wall.replaceChildren(el('p', { className: 'muted', textContent: list.length ? `${list.length.toLocaleString('en')} object${list.length === 1 ? '' : 's'}${can < list.length ? `, ${can.toLocaleString('en')} of them fit this map` : ''}. Click one to place it.` : 'Nothing found. Try another word or category.' }), el('div', { className: 'assets' }, cards), ...(more ? [more] : [])); wall.scrollTop = top; for (const c of cards) watcher.observe(c); if (more) watcher.observe(more);
}
function change(ed, next, panel = true) { look = { ...look, ...next }; shown = PAGE; if (wall) wall.scrollTop = 0; drawWall(ed); if (panel) ed.drawPanel(true); }

export default {
  key: 'assets', label: 'Library', ico: 'library', available: (ed) => Boolean(ed.S.scene), hint: '',
  async opened(ed) { loaded = new Set(); learn(ed); this.pending = used(ed).length ? guard(sync)(ed) : null; }, ready() { return this.pending; },
  closed: closeWall, leave: closeWall, enter(ed) { openWall(ed); if (!book) guard(openBook)().then(() => { learn(ed); drawWall(ed); ed.drawPanel(true); }); },
  async restored(ed) { for (let i = ed.S.items.length - 1; i >= ed.S.scene.items.length; i--) if (isAsset(ed.S.items[i].model)) ed.S.items.splice(i, 1); loaded.clear(); await sync(ed); }, adopted: (ed) => sync(ed),
  draw(ed) {
    if (!book) return [el('header', {}, el('h2', { textContent: 'Library' }), muted('Objects from every map of the game.'))];
    const base = search(book, { ...look, cat: null, sub: null }), cats = categories(book, base), planets = [...new Set(book.list.map((a) => a.planet).filter(Boolean))].sort(), box = el('input', { type: 'search', placeholder: 'Try tree, rock or crate', ariaLabel: 'Search the library', value: look.text, oninput: () => { look.text = box.value; clearTimeout(box.wait); box.wait = setTimeout(() => { change(ed, {}, false); lists.replaceChildren(...rows()); }, 180); } });
    const row = (label, n, on, onclick, cls = '') => el('button', { className: `${on ? 'on ' : ''}${cls}`, onclick }, el('span', { textContent: label }), el('small', { textContent: n.toLocaleString('en') }));
    const rows = () => { const b = search(book, { ...look, cat: null, sub: null }), all = categories(book, b); return [row('Everything', b.length, !look.cat, () => change(ed, { cat: null, sub: null })), ...[...all].flatMap(([c, v]) => [row(c, v.count, look.cat === c && !look.sub, () => change(ed, { cat: c, sub: null })), ...(look.cat === c ? [...v.subs].sort((x, y) => y[1] - x[1]).map(([sub, n]) => row(sub, n, look.sub === sub, () => change(ed, { sub }), 'sub')) : [])])]; };
    const lists = el('div', { className: 'cats' }, rows()), pick = (label, first, options, value, set) => el('label', { className: 'pick' }, el('span', { textContent: label }), el('select', { onchange: (e) => set(e.target.value) }, el('option', { value: '', textContent: first }), options.map(([v, t]) => el('option', { value: v, textContent: t, selected: String(value ?? '') === String(v) }))));
    return [el('header', {}, el('h2', { textContent: 'Library' }), muted(`${book.list.length.toLocaleString('en')} objects from every map of the game.`)), el('div', { className: 'body tail' }, box, pick('Planet', 'All planets', planets.map((p) => [p, p]), look.planet, (v) => change(ed, { planet: v || null })), pick('Map', 'All maps', book.maps.map((m, i) => [i, m.replace(/_/g, ' ')]), look.map, (v) => change(ed, { map: v === '' ? null : +v }))), section('Categories', 'layers', [cats.size ? lists : muted('Nothing found.')]), group(muted(''))];
  },
};
