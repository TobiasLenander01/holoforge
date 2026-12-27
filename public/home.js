// The first screen: make a new planet, edit a map of the game, or continue one of your projects.
import { $, el, icon, button, api, show, toast, guard, title, ago, muted, stepper, check } from './ui.js';
import { showFolders } from './setup.js';
import { Planets } from './planets.js';
import { landPicker } from './landpicker.js';
import { bareMaps, groundOf } from '/shared/grounds.js';
import { LANDS } from '/shared/landscapes.js';
import { MODES, modeName, sortModes, offlinePlaces } from '/shared/modes.js';
import { NAME_MAX, cleanName, planetOf, idOf } from '/shared/target.js';

const KINDS = [['All maps', () => true], ['Supremacy', (m) => m.modes.includes('SUPREMACY')], ['Galactic Assault', (m) => m.modes.includes('GALACTIC ASSAULT')], ['Heroes vs Villains', (m) => m.modes.includes('HEROES VS VILLAINS')], ['Starfighter', (m) => /\/Space\//.test(m.level)]];
const kindOf = (m) => KINDS.slice(1).filter(([, f]) => f(m)).map(([n]) => n)[0] ?? title(m.modes[0] ?? 'Other');
let maps = [], projects = [], planets = null, picked = null, kind = 0, open = null;
// making: the planet being made { from: 'land' or 'map', land, map, name }, or null while editing a map of the game.
let making = null;

export const mapName = (m) => title(m.title) || m.name.replace(/_/g, ' ');
export async function start(handlers) { open = handlers; $('home-buttons').replaceChildren(button('Folders', guard(folders), { ico: 'folder', cls: 'quiet', title: 'Where the game and Frosty are' })); stars(); window.addEventListener('resize', stars); }

// The same stars every time, drawn once.
function stars() {
  const c = $('stars'), w = c.width = window.innerWidth, h = c.height = window.innerHeight, g = c.getContext('2d'); let s = 7; const r = () => (s = (s * 16807) % 2147483647) / 2147483647;
  for (let i = 0; i < 420; i++) { const x = r() * w, y = r() * h, a = r() ** 3; g.fillStyle = `rgba(${200 + r() * 55 | 0},${215 + r() * 40 | 0},255,${0.15 + a * 0.75})`; g.beginPath(); g.arc(x, y, 0.4 + a * 1.1, 0, 7); g.fill(); }
}

// Asks for the folders when one of them can't be found (428), then goes on.
async function folders() { const was = JSON.stringify(await api('/folders')), now = await showFolders(); if (!now.game.path || !now.frosty.path || !now.tools || JSON.stringify(now) !== was || !maps.length) await refresh(false); }
export async function refresh(ask = true) {
  $('home-note').textContent = maps.length ? '' : 'Reading the maps from your game…'; let m, p;
  try { [m, p] = [await api('/maps', { waiting: ({ text }) => { $('home-note').textContent = `${text}…`; } }), await api('/projects')]; } catch (e) {
    if (e.status !== 428) throw e; $('home-note').textContent = `${e.message.split('. ')[0]}. Press "Folders" at the top to set it up.`; if (ask) await folders(); return;
  } maps = m.maps; projects = p.projects;
  planets ??= new Planets(m.pictures, await (await api('/maps/pictures.bin', { raw: true })).arrayBuffer());
  $('home-note').textContent = ''; picked = maps.find((x) => x.id === picked?.id) ?? maps.find((x) => x.name === 'Naboo_03') ?? maps[0]; draw(); view('front');
}
// One of the pages of the start screen: front, make (the steps to a new planet) or pick (the maps of the game).
function view(page) { for (const p of ['front', 'make', 'pick']) $(p).hidden = p !== page; $(page).scrollTop = 0; requestAnimationFrame(() => paint($('home'))); }
const globe = (m) => el('canvas', { className: 'globe', data: { picture: m?.picture ?? -1 } });
const paint = (root) => { for (const c of root.querySelectorAll('[data-picture]')) planets.draw(c, +c.dataset.picture); };

// ---------- the front page ----------
const bares = () => bareMaps(maps).filter((m) => m.empty), ownable = () => maps.filter((m) => m.play?.length);
function way(ico, name, text, note, act, off = false) { return el('button', { type: 'button', className: 'way', disabled: off, onclick: act }, el('i', {}, icon(ico)), el('b', { textContent: name }), el('span', { textContent: text }), note && el('small', { textContent: note })); }
function draw() {
  const can = bares().length || ownable().length;
  $('ways').replaceChildren(way('planet', 'Create a new planet', 'Shape your own land, or start from a map of the game.', can ? 'Gets its own place in the game and replaces nothing.' : 'The game tools need to be built again for this. See README.md.', () => origin(), !can),
    way('ground', 'Edit a map of the game', 'Change one of the game\'s maps and play your version.', `${maps.length} maps to choose from.`, () => pickMap(null)));
  $('mine').hidden = !projects.length;
  $('project-list').replaceChildren(...projects.map((p) => {
    const m = maps.find((x) => x.id === p.map || x.empty?.id === p.map), own = p.target?.kind === 'new', what = [own ? 'Own planet' : m && mapName(m), p.changes ? `${p.changes} object${p.changes > 1 ? 's' : ''} changed` : null, ago(p.changed)].filter(Boolean).join(' · ');
    return el('div', { className: 'project' }, el('button', { className: 'open', onclick: guard(() => open.project(p.id)) }, globe(m), el('span', {}, el('b', { textContent: p.title }), el('small', { textContent: what }))), button('Delete', guard(() => remove(p)), { ico: 'trash', only: true, cls: 'quiet' }));
  }));
}

// ---------- a new planet, step by step ----------
const STEPS = ['Start', 'Land', 'Name'];
function page(at, heading, text, body, { back, next, label = 'Next', ico = 'next' }) {
  const h = el('h1', { textContent: heading, tabIndex: -1 }), names = [STEPS[0], making?.from === 'map' ? 'Map' : STEPS[1], STEPS[2]];
  $('make').replaceChildren(el('div', { className: 'make' }, el('div', { className: 'make-top' }, button('Back', back, { ico: 'back', cls: 'quiet' }), stepper(names, at)), el('div', {}, h, text && muted(text)), body, next && el('div', { className: 'row end' }, button(label, next, { ico, cls: 'primary big' })))); view('make'); h.focus();
}
function origin() {
  making ??= {}; const bare = bares().length > 0, many = ownable().length;
  page(0, 'How do you want to start?', null, el('div', { className: 'ways' },
    way('ground', 'From scratch', 'Empty land. You choose hills, dunes, a valley or mountains, and build on it.', bare ? 'Best for a world of your own.' : 'Not possible with these game tools yet.', guard(() => { making = { ...making, from: 'land' }; return landPage(); }), !bare),
    way('copy', 'From a map of the game', 'A complete copy with all its buildings and trees, for you to change.', many ? 'Best to see results quickly.' : 'Not possible with these game tools yet.', () => { making = { ...making, from: 'map' }; pickMap(making); }, !many)), { back: () => { making = null; view('front'); } });
}
async function landPage() {
  // The picture shows the real place once it was read from the game, and until then one that is made up.
  const all = bares(), now = all.find((m) => m.id === making.ground?.id) ?? all[0], { empty } = now; making.ground = now; let scene = null, floats = null;
  if (empty.loaded) try { const get = (f) => api(`/maps/${empty.id}/files/${f}`, { raw: true }); [scene, floats] = await Promise.all([get('scene.json').then((r) => r.json()), get('terrain.bin').then(async (r) => new Float32Array(await r.arrayBuffer()))]); } catch (e) { console.error(e); scene = null; }
  const current = groundOf(now), p = landPicker({ scene, floats, land: making.land, tint: current.tint }); const keep = () => { making.land = p.land; };
  const choice = el('div', { className: 'land-grounds', role: 'radiogroup', ariaLabel: 'Ground' }, ...all.map((m) => { const g = groundOf(m), on = m.id === now.id, [a, b] = g.tint.map((c) => `rgb(${c.map((v) => Math.round(255 * (v * 1.6) ** (1 / 2.2))).join(' ')})`);
    return el('button', { type: 'button', role: 'radio', ariaChecked: String(on), className: on ? 'on' : '', title: `Ground with ${g.text}`, onclick: guard(async () => { if (on) return; keep(); making.ground = m; making.modes = null; await landPage(); $('make').querySelector('.land-grounds .on')?.focus(); }) }, el('i', { style: { background: `linear-gradient(120deg,${a} 55%,${b} 55%)` } }), el('span', { textContent: g.name })); }));
  const places = offlinePlaces(now.play ?? []); if (places) choice.append(muted(`Offline: ${places}.`));
  p.root.querySelector('.land-side').prepend(choice);
  page(1, 'Choose your land', 'You can change every hill of it later.', p.root, { back: () => { keep(); origin(); }, next: () => { keep(); namePage(); } });
}
function namePage() {
  const m = making.map, land = making.from === 'land', source = land ? making.ground : m, target = land ? source.empty : m, play = sortModes(source.play ?? []);
  const used = new Set(projects.map((p) => p.title.toLowerCase())); let free = land ? 'My planet' : `My ${title(m.planet) || 'planet'}`; for (let n = 2, base = free; used.has(free.toLowerCase()); n++) free = `${base} ${n}`;
  const chosen = new Set((making.modes ?? play).filter((id) => play.includes(id))); if (!chosen.size) for (const id of play) chosen.add(id);
  const input = el('input', { type: 'text', id: 'planet-name', maxLength: NAME_MAX, value: making.name ?? free, spellcheck: false }), wrong = el('p', { className: 'warn', role: 'alert' });
  const modesBox = el('div', { className: 'mode-list' }, ...play.map((id) => { const info = MODES[id], c = check(modeName(id), chosen.has(id), (on) => { if (on) chosen.add(id); else chosen.delete(id); making.modes = [...chosen]; wrong.textContent = ''; }), where = info?.offline ? `${info.offline}, and Kyber servers` : 'Kyber servers'; c.lastChild.append(el('small', { textContent: `${where}${info?.players ? `, up to ${info.players} players` : ''}` })); return c; }));
  const go = guard(async () => { const name = cleanName(input.value); if (!name) { wrong.textContent = 'Give your planet a name first.'; return input.focus(); } if (play.length && !chosen.size) { wrong.textContent = 'Choose at least one game mode.'; return; } wrong.textContent = ''; making.name = name; making.modes = [...chosen]; await open.create({ map: target.id, loaded: target.loaded, shown: land ? 'the empty land' : mapName(m), title: name, target: { kind: 'new', ...(play.length ? { modes: [...chosen] } : {}) }, ...(land ? { base: 'bare', land: making.land } : {}) }); making = null; });
  input.onkeydown = (e) => { if (e.key === 'Enter') go(); };
  page(2, 'Name your planet', 'This name and your chosen game modes appear in the game. You can change them later.', el('div', { className: 'naming' }, el('label', { className: 'pick', htmlFor: 'planet-name' }, el('span', { textContent: 'Name' }), input),
    play.length ? el('div', { role: 'group', ariaLabel: 'Game modes' }, el('h3', { textContent: 'Game modes' }), modesBox) : null, wrong,
    el('dl', {}, el('dt', { textContent: 'Starts from' }), el('dd', { textContent: land ? `Empty land: ${groundOf(making.ground).name.toLowerCase()}, ${LANDS[making.land.kind].name.toLowerCase()}` : `${mapName(m)}, ${title(m.planet)}` })), !target.loaded && muted('Holoforge first reads this place from the game. That takes about a minute and happens only once.')),
  { back: land ? guard(landPage) : () => pickMap(making), next: go, label: 'Create planet', ico: 'plus' }); input.focus(); input.select();
}

// ---------- the maps of the game ----------
// For a new planet only maps that can become one are listed.
function pickMap(forPlanet) {
  making = forPlanet; if (making && !picked?.play?.length) picked = ownable()[0]; $('pick-title').textContent = making ? 'Choose a map to start from' : 'Choose a map to edit';
  $('pick-top').replaceChildren(el('div', { className: 'make-top' }, button('Back', () => (making ? origin() : view('front')), { ico: 'back', cls: 'quiet' }), making && stepper([STEPS[0], 'Map', STEPS[2]], 1))); view('pick'); drawMaps(); $('pick-title').focus();
}
const use = guard((m) => { if (making) { making.map = m; return namePage(); } return open.create({ map: m.id, loaded: m.loaded, shown: mapName(m), title: `My ${mapName(m)}` }); });
function drawMaps() {
  const from = making ? ownable() : maps; if (!from.some(KINDS[kind][1])) kind = 0;
  $('kinds').replaceChildren(...KINDS.filter(([, f]) => from.some(f)).map((k) => { const i = KINDS.indexOf(k); return el('button', { textContent: k[0], className: i === kind ? 'on' : '', onclick: () => { kind = i; drawMaps(); } }); }));
  const q = $('map-search').value.trim().toLowerCase(), list = from.filter((m) => KINDS[kind][1](m) && matches(m, q)).sort((a, b) => (a.planet ?? '').localeCompare(b.planet ?? '') || a.name.localeCompare(b.name));
  $('map-list').replaceChildren(...(list.length ? list.map((m) => mapCard(m, m === picked, (e) => { picked = m; for (const b of $('map-list').children) b.classList.toggle('on', b === e.currentTarget); detail(); }, () => use(m))) : [muted('No map has that name.')]));
  detail(); requestAnimationFrame(() => paint($('home')));
}
const matches = (m, q) => `${m.title} ${m.planet} ${m.name}`.toLowerCase().includes(q);
const mapCard = (m, on, onclick, ondblclick = null) => el('button', { type: 'button', className: `map${on ? ' on' : ''}`, data: { id: m.id }, ondblclick, onclick }, globe(m), el('small', { className: 'planet', textContent: title(m.planet) || 'Space' }), el('b', { textContent: mapName(m) }), el('small', { textContent: kindOf(m) }));
function detail() {
  const m = picked; if (!m) return; $('big-globe').dataset.picture = m.picture; planets.draw($('big-globe'), m.picture);
  $('detail-text').replaceChildren(el('small', { className: 'planet', textContent: title(m.planet) || 'Space' }), el('h2', { textContent: mapName(m) }), el('p', { textContent: m.description ?? '' }),
    el('dl', {}, el('dt', { textContent: 'Played in' }), el('dd', { textContent: m.modes.map(title).join(', ') || 'Unknown' }), el('dt', { textContent: 'File name' }), el('dd', { textContent: m.name })),
    button(making ? 'Start from this map' : 'Use this map', () => use(m), { cls: 'primary big', ico: 'plus' }), muted(m.loaded ? 'Your changes go into a mod. The game itself stays as it is.' : 'The first time takes about a minute. The game itself stays as it is.'));
}
// A list of maps to pick one from, for the export. first: the map that comes first. onPick(map).
export function mapPicker(first, chosen, onPick) {
  const list = el('div', { className: 'maps-small', role: 'group', ariaLabel: 'Maps of the game' }), search = el('input', { type: 'search', placeholder: 'Search maps or planets', ariaLabel: 'Search maps or planets' });
  const fill = () => { const q = search.value.trim().toLowerCase(), all = maps.filter((m) => matches(m, q)).sort((a, b) => (b.level === first) - (a.level === first) || (a.planet ?? '').localeCompare(b.planet ?? '') || a.name.localeCompare(b.name)); list.replaceChildren(...(all.length ? all.map((m) => { const b = mapCard(m, m.level === chosen, () => { chosen = m.level; for (const x of list.children) { x.classList.toggle('on', x === b); x.setAttribute('aria-pressed', x === b); } onPick(m); }); b.setAttribute('aria-pressed', m.level === chosen); if (m.level === first) b.append(el('em', { textContent: 'Your project started here' })); return b; }) : [muted('No map has that name.')])); requestAnimationFrame(() => paint(list)); };
  search.oninput = fill; fill(); return el('div', { className: 'map-picker' }, search, list);
}
async function remove(p) {
  if (!await show(`Delete ${p.title}?`, 'It disappears from this list. The files are moved to game\\deleted-projects, so nothing is lost for good.', [{ label: 'Cancel', value: false }, { label: 'Delete', value: true, primary: true }])) return;
  await api(`/projects/${p.id}`, { method: 'DELETE' }); toast(`${p.title} was deleted.`); await refresh();
}
$('map-search').oninput = drawMaps; window.addEventListener('resize', () => { if (!$('home').hidden && planets) paint($('home')); });
export const findMap = (id) => maps.find((m) => m.id === id || m.empty?.id === id);
export const mapOf = (level) => maps.find((m) => m.level === level);
// Ids that a new planet can't have: maps of the game, and planets of other projects.
export const takenIds = (list, but) => [...maps.map((m) => m.name), ...list.filter((p) => p.id !== but).map((p) => planetOf(p.target)?.path).filter(Boolean).map(idOf)];
export const drawGlobe = (canvas, picture) => planets?.draw(canvas, picture);

