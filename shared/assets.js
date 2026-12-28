// The library: everything in the game that can stand on a map. Used by the page and by the API.
import { copyable } from './objects.js';
import { ASSET } from './project.js';

export const ASSET_FORMAT = 2, KINDS = { placed: 2000, kinds: 60 };
const words = (t) => String(t ?? '').toLowerCase().split(/[\s_/]+/).filter(Boolean), split = (n) => n.replace(/([a-z])([A-Z])/g, '$1 $2').replace(/[_/]+/g, ' ');
export const shortName = (name) => name.slice(name.lastIndexOf('/') + 1), key = (name) => shortName(name).toLowerCase();

// The catalogue with what searching needs. catalogue: { maps, categories, list: [{ name, mesh, cat, sub, planet, maps, size, why }] }
export function prepare(catalogue) {
  for (const a of catalogue.list) a.text = ` ${shortName(a.name)} ${split(shortName(a.name))} ${a.cat} ${a.sub ?? ''} ${a.planet ?? ''} `.toLowerCase(); catalogue.byName = new Map(catalogue.list.map((a) => [a.name.toLowerCase(), a])); return catalogue;
}
// Words match the beginning of a word in the name, category or planet: "tree" finds trees, not streets. Falls back to anywhere in the name.
export function search(catalogue, { text = '', cat = null, sub = null, planet = null, map = null } = {}) {
  const w = words(text), fits = (a) => (!cat || a.cat === cat) && (!sub || a.sub === sub) && (!planet || a.planet === planet) && (map === null || a.maps.includes(map)), list = catalogue.list.filter(fits); if (!w.length) return list;
  const starts = list.filter((a) => w.every((x) => a.text.includes(` ${x}`))); return starts.length ? starts : list.filter((a) => w.every((x) => a.text.includes(x)));
}
// { Nature: { count, subs: { Trees: 12 } } } in the order of the catalogue.
export function categories(catalogue, list = catalogue.list) { const out = new Map(catalogue.categories.map((c) => [c, { count: 0, subs: new Map() }])); for (const a of list) { if (!out.has(a.cat)) out.set(a.cat, { count: 0, subs: new Map() }); const c = out.get(a.cat); c.count++; if (a.sub) c.subs.set(a.sub, (c.subs.get(a.sub) ?? 0) + 1); } return new Map([...out].filter(([, c]) => c.count)); }

// How an asset can be placed on this map: { way, why }. way: 'copy' = the map has it, copy object number "i"; 'full' = as in the game;
// 'simple' = same shape and main pictures with a plainer look, because this map lacks the object's own; null = not at all, and why.
export function placing(catalogue, section, here) {
  const have = new Set(section?.refused?.shaders), lacks = (catalogue.shaders ?? []).map((s) => !have.has(s)), no = (why) => ({ way: null, why: why[0].toLowerCase() + why.slice(1) });
  return (a) => {
    if (here.has(a.name)) return { way: 'copy', why: null, i: here.get(a.name) }; if (a.why) return no(a.why); if (!section?.possible) return no(section?.why ?? 'This map can\'t take objects from other maps.');
    if (!(a.shaders ?? []).some((s) => lacks[s])) return { way: 'full', why: null }; return (a.simple && section.simple) || (a.leaves && section.leaves) ? { way: 'simple', why: null } : no(section.refused?.reasons?.[0] ?? 'This map lacks what it needs to be drawn.');
  };
}
// Best first: what the map has, then as in the game, simpler, and not possible.
const ORDER = ['copy', 'full', 'simple', null];
export const byLook = (list, way) => { const groups = ORDER.map(() => []); for (const a of list) groups[ORDER.indexOf(way(a).way)].push(a); return { list: groups.flat(), can: groups[0].length + groups[1].length + groups[2].length }; };
// Assets this map has already: name -> an object to copy. The scene knows short names only, so the catalogue has to list this map for the asset too.
export function copiesHere(scene, nocopy, catalogue) {
  const short = new Map(), out = new Map(), map = catalogue.maps.findIndex((m) => m.toLowerCase() === shortName(scene.level).toLowerCase()); if (map < 0) return out;
  scene.objects.forEach((o, i) => { const k = scene.items[o[2]].name.toLowerCase(); if (!short.has(k) && scene.items[o[2]].parts.length && copyable(scene, nocopy, o)) short.set(k, i); });
  const names = new Map(); for (const a of catalogue.list) if (a.maps.includes(map)) names.set(key(a.name), [...names.get(key(a.name)) ?? [], a.name]); for (const [k, list] of names) if (list.length === 1 && short.has(k)) out.set(list[0], short.get(k)); return out;
}

// ".asset" files: "BFAS", version, header length, JSON header, then data.
export function readAsset(bytes) {
  const v = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength); if (bytes.length < 12 || v.getUint32(0, true) !== 0x53414642 || v.getUint32(4, true) !== 1) throw new Error('This preview is damaged.');
  const n = v.getUint32(8, true), h = JSON.parse(new TextDecoder().decode(bytes.subarray(12, 12 + n))), at = 12 + n, part = (offset, size) => bytes.slice(at + offset, at + offset + size);
  return { name: h.name, box: h.box, vertices: part(h.vertices.offset, h.vertices.count * 16), indices: new Uint32Array(part(h.indices.offset, h.indices.count * 4).buffer), sections: h.sections, textures: h.textures.map((t) => ({ ...t, data: part(t.offset, t.size) })) };
}
export { ASSET };
