// How far players may go. A mode has one outline for each team and stage; crossing it shows "Return to the battle".
// scene.features.boundary = { outlines: [{ id, mode, uses: [{ stage, team, who }], points: [[x, z], ...] }], starts: { mode: [[x, z, kind], ...] } }
// The project keeps { outlines: { id: points } }, only for those that were changed.
import { modeName } from './modes.js';

export const LIMITS = { fewest: 3, most: 200, area: 50 }; // as in game/ModTool/Feature.Boundary.cs
const NAMES = { FantasyBattle: 'Galactic Assault', HeroArena: 'Heroes Versus Villains', HeroesVsVillains: 'Heroes Versus Villains', HvsV: 'Heroes Versus Villains', TeamDeathmatch: 'Blast', Mode9: 'CO-OP Attack and Defend' };
export const groupName = (mode) => NAMES[mode] ?? modeName(mode);
const NEAR = 150; // metres from the battle up to which a starting place belongs to it

// ---------- one outline ----------
export const areaOf = (p) => p.reduce((s, [x, z], i) => { const [u, v] = p[(i + 1) % p.length]; return s + x * v - u * z; }, 0) / 2;
const side = (a, b, q) => (b[0] - a[0]) * (q[1] - a[1]) - (b[1] - a[1]) * (q[0] - a[0]);
// Why the game could not use this outline, or null.
export function wrong(p) {
  if (!Array.isArray(p) || !p.every((q) => Array.isArray(q) && q.length === 2 && q.every((v) => Number.isFinite(v) && Math.abs(v) <= 20000))) return 'needs a list of corners, each [x, z]';
  const n = p.length; if (n < LIMITS.fewest || n > LIMITS.most) return `needs ${LIMITS.fewest} to ${LIMITS.most} corners`;
  for (let i = 0; i < n; i++) for (let k = i + 2; k < n; k++) { if (i === 0 && k === n - 1) continue; const a = p[i], b = p[(i + 1) % n], u = p[k], v = p[(k + 1) % n]; if (side(a, b, u) * side(a, b, v) < 0 && side(u, v, a) * side(u, v, b) < 0) return 'crosses itself'; }
  return Math.abs(areaOf(p)) < LIMITS.area ? 'is too small' : null;
}
const toEdge = (x, z, [ax, az], [bx, bz]) => { const dx = bx - ax, dz = bz - az, t = Math.max(0, Math.min(1, ((x - ax) * dx + (z - az) * dz) / (dx * dx + dz * dz || 1))); return Math.hypot(x - ax - dx * t, z - az - dz * t); };
// Metres to the outline, below zero inside.
export function distance(p, x, z) {
  let d = Infinity, inside = false; for (let i = 0, k = p.length - 1; i < p.length; k = i++) { const a = p[i], b = p[k]; d = Math.min(d, toEdge(x, z, a, b)); if (a[1] > z !== b[1] > z && x < ((b[0] - a[0]) * (z - a[1])) / (b[1] - a[1]) + a[0]) inside = !inside; } return inside ? -d : d;
}
export const nearestOn = (p, x, z) => { let best = null; for (let i = 0; i < p.length; i++) { const a = p[i], b = p[(i + 1) % p.length], dx = b[0] - a[0], dz = b[1] - a[1], t = Math.max(0, Math.min(1, ((x - a[0]) * dx + (z - a[1]) * dz) / (dx * dx + dz * dz || 1))), q = [a[0] + dx * t, a[1] + dz * t], d = Math.hypot(x - q[0], z - q[1]); if (!best || d < best.d) best = { d, at: q, edge: i }; } return best; };

// ---------- several outlines as one ----------
// Everything inside any of the outlines and around the places, made wider or narrower: one outline, never crossing itself.
export function joined(outlines, { places = [], room = 25, wider = 0 } = {}) {
  const ways = []; let loops;
  for (const [x, z] of places) { let best = null; for (const p of outlines) { if (distance(p, x, z) < -room) { best = null; break; } const n = nearestOn(p, x, z); if (!best || n.d < best.d) best = { ...n, from: [x, z] }; } if (best) ways.push([best.from, best.at]); }
  for (let round = 0; round < 12; round++) {
    const f = (x, z) => { let d = Infinity; for (const p of outlines) d = Math.min(d, distance(p, x, z)); for (const [a, b] of ways) d = Math.min(d, toEdge(x, z, a, b) - room); return d - wider; };
    loops = around(f, [...outlines.flat(), ...ways.flat()], Math.max(0, wider) + room + 6); if (!loops.length) return null; if (loops.length === 1 || wider < 0) break;
    const other = loops[1]; let best = null; for (const q of other) { const n = nearestOn(loops[0], ...q); if (!best || n.d < best.d) best = { ...n, from: q }; } ways.push([best.from, best.at]); // parts that lie apart are joined by a way
  }
  for (let off = wider ? 0.5 : 2; off < 40; off *= 1.5) { const p = thinned(loops[0], off).map((q) => q.map((v) => Math.round(v * 10) / 10)); if (p.length <= 60 && !wrong(p)) return p; } return null;
}
// The lines where f is zero, as closed loops, the largest first. Holes are left out.
function around(f, points, margin) {
  const xs = points.map((p) => p[0]), zs = points.map((p) => p[1]), x0 = Math.min(...xs) - margin, z0 = Math.min(...zs) - margin, wide = Math.max(...xs) + margin - x0, long = Math.max(...zs) + margin - z0, step = Math.max(1, Math.max(wide, long) / 240), nx = Math.ceil(wide / step) + 1, nz = Math.ceil(long / step) + 1, v = new Float64Array(nx * nz);
  for (let j = 0; j < nz; j++) for (let i = 0; i < nx; i++) v[j * nx + i] = f(x0 + i * step, z0 + j * step) || 1e-9;
  // Every cell edge with a change of sign has one point; walking with the inside on the left joins them.
  const next = new Map(), at = (key) => { const flat = key % 2 === 0, n = key >> 1, i = n % nx, j = (n - i) / nx, a = v[n], b = v[flat ? n + 1 : n + nx], t = a / (a - b); return flat ? [x0 + (i + t) * step, z0 + j * step] : [x0 + i * step, z0 + (j + t) * step]; };
  for (let j = 0; j < nz - 1; j++) for (let i = 0; i < nx - 1; i++) {
    const n = j * nx + i, c = [v[n] < 0, v[n + 1] < 0, v[n + nx + 1] < 0, v[n + nx] < 0], e = [n * 2, (n + 1) * 2 + 1, (n + nx) * 2, n * 2 + 1], out = [], into = [];
    for (let k = 0; k < 4; k++) if (c[k] !== c[(k + 1) % 4]) (c[k] ? out : into).push(k); if (!out.length) continue;
    if (out.length === 1) next.set(e[out[0]], e[into[0]]); else { const mid = v[n] + v[n + 1] + v[n + nx] + v[n + nx + 1] < 0; for (const k of out) next.set(e[k], e[(k + (mid ? 1 : 3)) % 4]); }
  }
  const loops = []; while (next.size) { const loop = []; let k = next.keys().next().value; while (next.has(k)) { const to = next.get(k); next.delete(k); loop.push(at(k)); k = to; } loops.push(loop); }
  const turn = (p) => Math.sign(areaOf(p)); loops.sort((a, b) => Math.abs(areaOf(b)) - Math.abs(areaOf(a))); return loops.filter((p) => turn(p) === turn(loops[0]) && Math.abs(areaOf(p)) >= LIMITS.area);
}
// Fewer corners; no point of the line moves by more than "off".
function thinned(p, off) {
  const n = p.length; let far = 0; for (let i = 1; i < n; i++) if (Math.hypot(p[i][0] - p[0][0], p[i][1] - p[0][1]) > Math.hypot(p[far][0] - p[0][0], p[far][1] - p[0][1])) far = i;
  const line = [...p, p[0]], keep = new Set([0, far]), todo = [[0, far], [far, n]]; while (todo.length) { const [a, b] = todo.pop(); let best = off, k = -1; for (let i = a + 1; i < b; i++) { const d = toEdge(...line[i], line[a], line[b]); if (d > best) { best = d; k = i; } } if (k > 0) { keep.add(k); todo.push([a, k], [k, b]); } } return [...keep].sort((a, b) => a - b).map((i) => p[i]);
}

// ---------- the outlines of a map ----------
export const pointsOf = (edits, o) => edits?.outlines?.[o.id] ?? o.points;
const same = (a, b) => a.length === b.length && a.every((q, i) => q[0] === b[i][0] && q[1] === b[i][1]);
// change: { id: points, or null for the game's own }. Gives the new edits, undefined when nothing differs from the game.
export function withOutlines(section, edits, change) {
  const next = { ...edits?.outlines }; for (const [id, p] of Object.entries(change)) { const o = section.outlines.find((x) => x.id === id); if (!o) throw new Error(`This map has no boundary called ${id}.`); if (!p || same(p, o.points)) delete next[id]; else { const no = wrong(p); if (no) throw new Error(`The boundary ${no}.`); next[id] = p; } }
  return Object.keys(next).length ? { outlines: next } : undefined;
}
// What an outline is for: the battle on the ground, the ships over a Supremacy map (all stages after the first), or only aircraft, which need far more room.
export const kindOf = (o) => (o.uses.every((u) => u.who === 'air') ? 'air' : o.mode === 'Mode1' && o.uses.every((u) => u.stage > 1) ? 'ships' : 'ground');
export const modesOf = (section) => [...new Set(section.outlines.map((o) => o.mode))].sort((a, b) => groupName(a).localeCompare(groupName(b)));
export const friends = (section, o) => section.outlines.filter((x) => x.mode === o.mode && kindOf(x) === kindOf(o));
const list = (v) => (v.length > 2 && v.at(-1) - v[0] === v.length - 1 ? `${v[0]} to ${v.at(-1)}` : v.join(' and '));
export function labelOf(section, o) {
  const pick = (k) => [...new Set(o.uses.map((u) => u[k]))].sort(), stages = pick('stage'), teams = pick('team'), who = pick('who'), many = friends(section, o).some((x) => x.uses.some((u) => u.stage !== 1)) || stages.length > 1;
  return [many && `Stage ${list(stages)}`, teams.length === 1 && `team ${teams[0]}`, who.length === 1 && who[0] !== 'foot' && (who[0] === 'air' ? 'aircraft' : 'vehicles')].filter(Boolean).join(', ').replace(/^./, (c) => c.toUpperCase()) || 'Both teams';
}
// Starting places and posts of the mode that belong to this battle.
export function startsOf(section, o, edits) { const all = friends(section, o).flatMap((x) => [x.points, pointsOf(edits, x)]); return kindOf(o) === 'ground' ? (section.starts?.[o.mode] ?? []).filter(([x, z]) => all.some((p) => distance(p, x, z) < NEAR)) : []; }
// Those that lie outside all of its outlines. That a stage or team leaves some out is normal.
export const outside = (section, edits, o) => { const all = friends(section, o).map((x) => pointsOf(edits, x)); return startsOf(section, o, edits).filter(([x, z]) => all.every((p) => distance(p, x, z) > 0)); };
// One boundary for the whole battle: all stages, both teams, and every starting place.
// open: the land is the user's own, without the buildings and cliffs that the dents of the old outlines went around.
export function whole(section, edits, o, open = false) {
  const lines = friends(section, o).map((x) => pointsOf(edits, x)), p = joined(lines, { places: startsOf(section, o, edits) }); if (!p) throw new Error('These boundaries can\'t be joined.'); if (!open) return p;
  const s = [...p, ...lines.flat()].sort((a, b) => a[0] - b[0] || a[1] - b[1]), half = (q) => { const h = []; for (const c of q) { while (h.length > 1 && side(h.at(-2), h.at(-1), c) <= 0) h.pop(); h.push(c); } h.pop(); return h; }; return thinned([...half(s), ...half([...s].reverse())], 1);
}
