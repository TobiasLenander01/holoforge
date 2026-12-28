// Where a mod puts a project: on a planet of its own, or in place of a map of the game. Kept in project.json as "target".
//  { kind: "new", name, path, modes, menus, cover, about?, places? }      { kind: "replace", level, planet? }
// places: own names for the command posts, the area and the planet it lies on, such as { A: 'Boulder Field', area: 'Thawing Forest', planet: 'Alderaan' }. Without it the game shows the names of the map it started as.
// about: the description on the loading screen and in the menus. Without it, empty land gets a plain sentence with its name, because the map it started as tells another story.
// planet: the last settings for a planet of its own, so that changing your mind loses nothing. The exporter doesn't get it.
import { sortModes } from './modes.js';

export const NAME_MAX = 40, ABOUT_MAX = 330, COVER = { width: 1920, height: 1080 }; // what Kyber can show
const ID = /^[A-Za-z][A-Za-z0-9_]{0,39}$/, LEVEL = /^[\w]+(\/[\w]+)*$/, MODE = /^[A-Za-z][A-Za-z0-9]{0,40}$/, FILE = /^[\w][\w .()-]{0,100}\.jpe?g$/i;
export const cleanName = (s) => String(s ?? '').replace(/[\u0000-\u001f\u007f]+/g, ' ').replace(/\s+/g, ' ').trim().slice(0, NAME_MAX).trim();
// Longer texts, such as the description. The game's own have up to 324 letters.
const flat = (s) => String(s ?? '').replace(/[\u0000-\u001f\u007f]+/g, ' ').replace(/\s+/g, ' ').trim();
export const cleanAbout = (s) => flat(s).slice(0, ABOUT_MAX).trim();
export const plainAbout = (t) => `The battle for ${t.places?.planet ?? t.name} has begun.`;
// What the game shows for this planet. bare: it is made of empty land.
export const aboutOf = (t, bare) => t.about ?? (bare ? plainAbout(t) : undefined);
// The names in their usual order, or null when something in them makes no sense. An empty list gives undefined.
const PLACES = ['A', 'B', 'C', 'D', 'E', 'F', 'G', 'H', 'area', 'planet'];
export function checkPlaces(places) {
  if (places === undefined) return undefined; if (!places || typeof places !== 'object' || Array.isArray(places) || !Object.entries(places).every(([k, v]) => PLACES.includes(k) && typeof v === 'string' && v && cleanName(v) === v)) return null;
  const list = PLACES.filter((k) => Object.hasOwn(places, k)).map((k) => [k, places[k]]); return list.length ? Object.fromEntries(list) : undefined;
}
// Changes some of the names. null takes a name away again, or all of them.
export function newPlaces(change, old) {
  if (change === undefined) return old; if (change === null) return undefined; if (typeof change !== 'object' || Array.isArray(change)) throw new Error('"places" needs names, such as { "A": "Boulder Field", "area": "Thawing Forest" }.');
  const next = { ...old }; for (const [k, v] of Object.entries(change)) { if (!PLACES.includes(k)) throw new Error(`There is no place "${k}". Command posts are A to H, "area" is the name of the whole area, and "planet" that of the planet, above the name of the map while it loads.`); if (v === null) { delete next[k]; continue; } if (typeof v !== 'string' || !cleanName(v)) throw new Error(`The place "${k}" needs a name.`); if (v.trim().length > NAME_MAX) throw new Error(`The name of "${k}" is longer than ${NAME_MAX} letters.`); next[k] = cleanName(v); }
  return checkPlaces(next) ?? undefined;
}
export const pathOf = (id) => `Custom/Levels/${id}/${id}`;
export const idOf = (path) => path.split('/').at(-1);

// The id of a planet, made from its name. taken: ids that others use already; big and small letters count as the same.
export function planetId(name, taken = []) {
  const used = new Set([...taken].map((t) => t.toLowerCase())); let id = String(name ?? '').normalize('NFKD').replace(/[\u0300-\u036f']/g, '').replace(/[^A-Za-z0-9]+/g, '_').replace(/^_+|_+$/g, ''); if (!/^[A-Za-z]/.test(id)) id = `Planet_${id}`; id = id.slice(0, 36).replace(/_+$/, '');
  let free = id; for (let n = 2; used.has(free.toLowerCase()); n++) free = `${id}_${n}`; return free;
}

function planet(t) {
  const id = typeof t.path === 'string' ? idOf(t.path) : '', name = cleanName(t.name), places = checkPlaces(t.places); if (places === null) return null;
  if (!name || name !== t.name || !ID.test(id) || t.path !== pathOf(id) || !Array.isArray(t.modes) || !t.modes.length || !t.modes.every((m) => typeof m === 'string' && MODE.test(m)) || typeof t.menus !== 'boolean' || !(t.cover === null || (typeof t.cover === 'string' && FILE.test(t.cover))) || !(t.about === undefined || (typeof t.about === 'string' && t.about && cleanAbout(t.about) === t.about))) return null;
  return { kind: 'new', name, path: t.path, modes: sortModes(t.modes), menus: t.menus, cover: t.cover, ...(t.about ? { about: t.about } : {}), ...(places ? { places } : {}) };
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
export function newPlanet({ name, modes, menus, cover, about, places }, { play, taken = [], old = null }) {
  const title = cleanName(name ?? old?.name); if (!title) throw new Error('The planet needs a name.'); if (!play?.length) throw new Error('This map can\'t become a planet of its own yet. It can replace a map of the game.');
  const wanted = sortModes(modes ?? old?.modes ?? play), not = modes && wanted.find((m) => !play.includes(m)); if (not) throw new Error(`This map has no mode "${not}". It has ${play.join(', ')}.`); const list = wanted.filter((m) => play.includes(m)); if (!list.length) throw new Error('Choose at least one game mode.');
  if (about !== undefined && about !== null && typeof about !== 'string') throw new Error('The description needs to be a text.'); if (about && flat(about).length > ABOUT_MAX) throw new Error(`The description is longer than ${ABOUT_MAX} letters.`); const text = about === undefined ? old?.about : cleanAbout(about);
  const names = newPlaces(places, old?.places); return { kind: 'new', name: title, path: old?.path ?? pathOf(planetId(title, taken)), modes: list, menus: menus ?? old?.menus ?? true, cover: cover === undefined ? old?.cover ?? null : cover, ...(text ? { about: text } : {}), ...(names ? { places: names } : {}) };
}
