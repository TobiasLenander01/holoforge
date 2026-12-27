// The first screen: continue one of your maps, or pick a map from the game to start from.
import { $, el, button, api, show, toast, guard, title, ago, muted } from './ui.js';
import { showFolders } from './setup.js';
import { Planets } from './planets.js';

const KINDS = [['All maps', () => true], ['Supremacy', (m) => m.modes.includes('SUPREMACY')], ['Galactic Assault', (m) => m.modes.includes('GALACTIC ASSAULT')], ['Heroes vs Villains', (m) => m.modes.includes('HEROES VS VILLAINS')], ['Starfighter', (m) => /\/Space\//.test(m.level)]];
const kindOf = (m) => KINDS.slice(1).filter(([, f]) => f(m)).map(([n]) => n)[0] ?? title(m.modes[0] ?? 'Other');
let maps = [], projects = [], planets = null, picked = null, kind = 0, open = null;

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
  $('home-note').textContent = ''; picked = maps.find((x) => x.id === picked?.id) ?? maps.find((x) => x.name === 'Naboo_03') ?? maps[0]; draw();
}
const globe = (m) => el('canvas', { className: 'globe', data: { picture: m?.picture ?? -1 } });
const paint = (root) => { for (const c of root.querySelectorAll('[data-picture]')) planets.draw(c, +c.dataset.picture); };

function draw() {
  $('mine').hidden = !projects.length;
  $('project-list').replaceChildren(...projects.map((p) => {
    const m = maps.find((x) => x.id === p.map), what = [m && mapName(m), p.changes ? `${p.changes} object${p.changes > 1 ? 's' : ''} changed` : null, ago(p.changed)].filter(Boolean).join(' · ');
    return el('div', { className: 'project' }, el('button', { className: 'open', onclick: guard(() => open.project(p.id)) }, globe(m), el('span', {}, el('b', { textContent: p.title }), el('small', { textContent: what }))), button('Delete', guard(() => remove(p)), { ico: 'trash', only: true, cls: 'quiet' }));
  }));
  $('kinds').replaceChildren(...KINDS.map(([n], i) => el('button', { textContent: n, className: i === kind ? 'on' : '', onclick: () => { kind = i; draw(); } })));
  const q = $('map-search').value.trim().toLowerCase(), list = maps.filter((m) => KINDS[kind][1](m) && `${m.title} ${m.planet} ${m.name}`.toLowerCase().includes(q)).sort((a, b) => (a.planet ?? '').localeCompare(b.planet ?? '') || a.name.localeCompare(b.name));
  $('map-list').replaceChildren(...(list.length ? list.map((m) => el('button', { className: `map${m === picked ? ' on' : ''}`, data: { id: m.id }, ondblclick: guard(() => open.create(m)), onclick: () => { picked = m; for (const b of $('map-list').children) b.classList.toggle('on', b.dataset.id === m.id); detail(); } }, globe(m), el('small', { className: 'planet', textContent: title(m.planet) || 'Space' }), el('b', { textContent: mapName(m) }), el('small', { textContent: kindOf(m) }))) : [muted('No map has that name.')]));
  detail(); requestAnimationFrame(() => paint($('home')));
}
function detail() {
  const m = picked; if (!m) return; $('big-globe').dataset.picture = m.picture; planets.draw($('big-globe'), m.picture);
  $('detail-text').replaceChildren(el('small', { className: 'planet', textContent: title(m.planet) || 'Space' }), el('h2', { textContent: mapName(m) }), el('p', { textContent: m.description ?? '' }),
    el('dl', {}, el('dt', { textContent: 'Played in' }), el('dd', { textContent: m.modes.map(title).join(', ') || 'Unknown' }), el('dt', { textContent: 'File name' }), el('dd', { textContent: m.name })),
    button('Use this map', guard(() => open.create(m)), { cls: 'primary big', ico: 'plus' }), muted(m.loaded ? 'Your changes go into a mod. The game itself stays as it is.' : 'The first time takes about a minute. The game itself stays as it is.'));
}
async function remove(p) {
  if (!await show(`Delete ${p.title}?`, 'It disappears from this list. The files are moved to game\\deleted-projects, so nothing is lost for good.', [{ label: 'Cancel', value: false }, { label: 'Delete', value: true, primary: true }])) return;
  await api(`/projects/${p.id}`, { method: 'DELETE' }); toast(`${p.title} was deleted.`); await refresh();
}
$('map-search').oninput = draw; window.addEventListener('resize', () => { if (!$('home').hidden && planets) paint($('home')); });
export const findMap = (id) => maps.find((m) => m.id === id);
export const drawGlobe = (canvas, picture) => planets?.draw(canvas, picture);

