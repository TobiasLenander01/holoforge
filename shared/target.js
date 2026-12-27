// Where a mod puts a project: on a planet of its own, or in place of a map of the game. Kept in project.json as "target".
//  { kind: "new", name, path, modes, menus, cover }      { kind: "replace", level, planet? }
// planet: the last settings for a planet of its own, so that changing your mind loses nothing. The exporter doesn't get it.
import { sortModes } from './modes.js';

export const NAME_MAX = 40, COVER = { width: 1920, height: 1080 }; // what Kyber can show
const ID = /^[A-Za-z][A-Za-z0-9_]{0,39}$/, LEVEL = /^[\w]+(\/[\w]+)*$/, MODE = /^[A-Za-z][A-Za-z0-9]{0,40}$/, FILE = /^[\w][\w .()-]{0,100}\.jpe?g$/i;
export const cleanName = (s) => String(s ?? '').replace(/[\u0000-\u001f\u007f]+/g, ' ').replace(/\s+/g, ' ').trim().slice(0, NAME_MAX).trim();
export const pathOf = (id) => `Custom/Levels/${id}/${id}`;
export const idOf = (path) => path.split('/').at(-1);

// The id of a planet, made from its name. taken: ids that others use already; big and small letters count as the same.
export function planetId(name, taken = []) {
  const used = new Set([...taken].map((t) => t.toLowerCase())); let id = String(name ?? '').normalize('NFKD').replace(/[\u0300-\u036f']/g, '').replace(/[^A-Za-z0-9]+/g, '_').replace(/^_+|_+$/g, ''); if (!/^[A-Za-z]/.test(id)) id = `Planet_${id}`; id = id.slice(0, 36).replace(/_+$/, '');
  let free = id; for (let n = 2; used.has(free.toLowerCase()); n++) free = `${id}_${n}`; return free;
}

function planet(t) {
  const id = typeof t.path === 'string' ? idOf(t.path) : '', name = cleanName(t.name);
  if (!name || name !== t.name || !ID.test(id) || t.path !== pathOf(id) || !Array.isArray(t.modes) || !t.modes.length || !t.modes.every((m) => typeof m === 'string' && MODE.test(m)) || typeof t.menus !== 'boolean' || !(t.cover === null || (typeof t.cover === 'string' && FILE.test(t.cover)))) return null;
  return { kind: 'new', name, path: t.path, modes: sortModes(t.modes), menus: t.menus, cover: t.cover };
}
// The same target with only what belongs in it, or null when it makes no sense.
export function checkTarget(t) {
  if (!t || typeof t !== 'object') return null; if (t.kind === 'new') return planet(t);
  if (t.kind !== 'replace' || typeof t.level !== 'string' || !LEVEL.test(t.level)) return null; const own = t.planet === undefined ? undefined : planet({ ...t.planet, kind: 'new' }); if (own === null) return null;
  return { kind: 'replace', level: t.level, ...(own ? { planet: own } : {}) };
}
export const forExport = (t) => { const { planet: _, ...rest } = t; return rest; };
export const planetOf = (t) => (t?.kind === 'new' ? t : t?.planet ?? null);

// A planet of its own from what was chosen, the rest from before. The id stays once there is one: the same planet in every new version of the mod.
// play: the modes this map can offer.
export function newPlanet({ name, modes, menus, cover }, { play, taken = [], old = null }) {
  const title = cleanName(name ?? old?.name); if (!title) throw new Error('The planet needs a name.'); if (!play?.length) throw new Error('This map can\'t become a planet of its own yet. It can replace a map of the game.');
  const wanted = sortModes(modes ?? old?.modes ?? play), not = modes && wanted.find((m) => !play.includes(m)); if (not) throw new Error(`This map has no mode "${not}". It has ${play.join(', ')}.`); const list = wanted.filter((m) => play.includes(m)); if (!list.length) throw new Error('Choose at least one game mode.');
  return { kind: 'new', name: title, path: old?.path ?? pathOf(planetId(title, taken)), modes: list, menus: menus ?? old?.menus ?? true, cover: cover === undefined ? old?.cover ?? null : cover };
}
