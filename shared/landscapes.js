// New land for a whole playing field: replaces the ground the map came with by a shape made from a few settings. The same settings always give the same land.
// Around the playing field it runs smoothly into the land that was there, which stays as the horizon.
import { Ground } from './groundtools.js';
import { putBackAll } from './terrain.js';

// height: metres from the low to the high places. size: metres from one shape to the next. rough: 0 to 1. Each: [usual, least, most].
export const LANDS = {
  plain: { name: 'Flat plain', text: 'Wide, even ground with a few soft swells.', height: [2, 0, 8], size: [160, 60, 400], rough: 0.15 },
  hills: { name: 'Rolling hills', text: 'Soft hills with hollows between them.', height: [16, 4, 40], size: [130, 60, 300], rough: 0.25 },
  dunes: { name: 'Dunes', text: 'Long waves of sand, steep on one side.', height: [8, 2, 20], size: [75, 40, 200], rough: 0.1 },
  valley: { name: 'Valley', text: 'A level floor between two long slopes.', height: [45, 10, 90], size: [120, 60, 220], rough: 0.3 },
  mountains: { name: 'Mountains', text: 'An open plain with mountains all around.', height: [80, 20, 140], size: [110, 60, 220], rough: 0.35 },
  crater: { name: 'Crater', text: 'A wide bowl with a rim, like after an impact.', height: [40, 10, 80], size: [120, 70, 200], rough: 0.3 },
  mesas: { name: 'Table mountains', text: 'Flat ground with steep, flat-topped rocks around it.', height: [45, 10, 90], size: [110, 60, 220], rough: 0.3 },
};
export const STEEP = 32; // degrees: the steepest ground where people walk
const SPOT = 20, NEAR = 10, FULL = 190, BAND = 140, EDGE = 90, RAD = Math.PI / 180; // metres; SPOT in degrees
const clamp = (x, a, b) => Math.max(a, Math.min(b, x)), step01 = (t) => { const s = clamp(t, 0, 1); return s * s * (3 - 2 * s); }, step2 = (t) => { const s = clamp(t, 0, 1); return s * s * s * (s * (s * 6 - 15) + 10); };

// Complete settings from some of them; what is missing gets its usual value. Throws a readable error.
export function landOf(v = {}) {
  const kind = v.kind ?? 'plain', l = Object.hasOwn(LANDS, kind) && LANDS[kind]; if (!l) throw new Error(`"kind" is ${Object.keys(LANDS).join(', ')}.`);
  const num = (k, usual, a, b) => { const x = v[k] ?? usual; if (typeof x !== 'number' || !(x >= a && x <= b)) throw new Error(`"${k}" of ${l.name.toLowerCase()} needs a number from ${a} to ${b}.`); return x; };
  return { kind, height: num('height', ...l.height), size: num('size', ...l.size), rough: num('rough', l.rough, 0, 1), seed: Math.floor(num('seed', 1, 0, 1e9)) };
}

// Smooth noise, about -1 to 1, that is different for every seed.
function noiseOf(seed) {
  let s = (seed * 2654435761 + 1013904223) >>> 0; const rnd = () => { s = s + 0x6D2B79F5 | 0; let t = Math.imul(s ^ s >>> 15, 1 | s); t = t + Math.imul(t ^ t >>> 7, 61 | t) ^ t; return ((t ^ t >>> 14) >>> 0) / 4294967296; };
  const p = Uint8Array.from({ length: 512 }, (_, i) => i & 255), gx = new Float64Array(256), gz = new Float64Array(256); for (let i = 255; i > 0; i--) { const j = Math.floor(rnd() * (i + 1)), t = p[i]; p[i] = p[j]; p[j] = t; } p.copyWithin(256, 0, 256);
  for (let i = 0; i < 256; i++) { const a = rnd() * Math.PI * 2; gx[i] = Math.cos(a); gz[i] = Math.sin(a); }
  const at = (x, z) => {
    const i = Math.floor(x), j = Math.floor(z), u = x - i, v = z - j, a = i & 255, b = j & 255, s0 = u * u * u * (u * (u * 6 - 15) + 10), t0 = v * v * v * (v * (v * 6 - 15) + 10), g = (q, du, dv) => gx[q] * du + gz[q] * dv, c0 = p[a], c1 = p[a + 1];
    const n0 = g(p[c0 + b], u, v), n1 = g(p[c1 + b], u - 1, v), n2 = g(p[c0 + b + 1], u, v - 1), n3 = g(p[c1 + b + 1], u - 1, v - 1), k = n0 + (n1 - n0) * s0; return (k + (n2 + (n3 - n2) * s0 - k) * t0) * 1.5;
  };
  const sum = (x, z, n) => { let v = 0, a = 1, all = 0; for (let o = 0; o < n; o++, a /= 2, x = x * 2 + 19.7, z = z * 2 - 7.3) { v += at(x, z) * a; all += a; } return v / all * 1.25; };
  return { at, sum, sharp: (x, z, n) => { let v = 0, a = 1, all = 0; for (let o = 0; o < n; o++, a /= 2, x = x * 2 + 5.1, z = z * 2 + 31.7) { v += (1 - Math.min(1, Math.abs(at(x, z)) * 1.6)) * a; all += a; } return v / all; }, turn: rnd() * Math.PI * 2 };
}

// ---------- where the land goes ----------
function hullOf(points) {
  const p = [...points].sort((a, b) => a[0] - b[0] || a[1] - b[1]), half = (list) => { const h = []; for (const q of list) { while (h.length > 1 && (h.at(-1)[0] - h.at(-2)[0]) * (q[1] - h.at(-2)[1]) - (h.at(-1)[1] - h.at(-2)[1]) * (q[0] - h.at(-2)[0]) <= 0) h.pop(); h.push(q); } h.pop(); return h; };
  const hull = [...half(p), ...half(p.reverse())]; return hull.length ? hull : [points[0]];
}
// Metres from a hull, negative inside.
export function outside(hull, x, z) {
  let best = Infinity, inside = hull.length > 2; for (let i = 0; i < hull.length; i++) { const a = hull[i], b = hull[(i + 1) % hull.length], ex = b[0] - a[0], ez = b[1] - a[1], l = ex * ex + ez * ez, t = l ? clamp(((x - a[0]) * ex + (z - a[1]) * ez) / l, 0, 1) : 0, d = Math.hypot(x - a[0] - ex * t, z - a[1] - ez * t); if (d < best) best = d; if (ex * (z - a[1]) - ez * (x - a[0]) < 0) inside = false; }
  return inside ? -best : best;
}
// The playing field of a map: a hull around the places where players start and fight, or, when these are not known, a circle in the middle.
export function fieldOf(scene) {
  const fine = (scene.terrain ?? []).filter((g) => g.step <= 2), use = fine.length ? fine : (scene.terrain ?? []).slice(0, 1), areas = use.map((g) => [g.x, g.z, g.x + (g.size - 1) * g.step, g.z + (g.size - 1) * g.step]); if (!areas.length) return null;
  const room = (x, z) => Math.max(...areas.map((a) => Math.min(x - a[0], z - a[1], a[2] - x, a[3] - z))), spots = (scene.features?.ground?.spots ?? []).filter((s) => Array.isArray(s) && s.length >= 3 && s.slice(0, 3).every(Number.isFinite) && room(s[0], s[2]) > 0);
  let points = spots.map((s) => [s[0], s[2]]), hull = points.length > 2 ? hullOf(points) : [];
  if (hull.length < 3) { const a = areas[0], r = Math.min(a[2] - a[0], a[3] - a[1]) * 0.24, s = scene.start, ok = s && room(s[0], s[2]) > r + EDGE, cx = ok ? s[0] : (a[0] + a[2]) / 2, cz = ok ? s[2] : (a[1] + a[3]) / 2; hull = hullOf(Array.from({ length: 24 }, (_, i) => [cx + Math.cos(i * Math.PI / 12) * r, cz + Math.sin(i * Math.PI / 12) * r])); points = hull; }
  // The long side of the field, for valleys.
  let sx = 0, sz = 0; for (const p of hull) { sx += p[0]; sz += p[1]; } sx /= hull.length; sz /= hull.length; let xx = 0, xz = 0, zz = 0; for (const p of hull) { xx += (p[0] - sx) ** 2; xz += (p[0] - sx) * (p[1] - sz); zz += (p[1] - sz) ** 2; }
  const angle = Math.atan2(2 * xz, xx - zz) / 2, c = Math.cos(angle), s = Math.sin(angle), us = hull.map((p) => p[0] * c + p[1] * s), vs = hull.map((p) => p[1] * c - p[0] * s), mid = (l) => (Math.min(...l) + Math.max(...l)) / 2, u = mid(us), v = mid(vs);
  const reach = FULL + BAND, box = [Math.min(...hull.map((p) => p[0])) - reach, Math.min(...hull.map((p) => p[1])) - reach, Math.max(...hull.map((p) => p[0])) + reach, Math.max(...hull.map((p) => p[1])) + reach], all = areas.reduce((a, b) => [Math.min(a[0], b[0]), Math.min(a[1], b[1]), Math.max(a[2], b[2]), Math.max(a[3], b[3])]);
  return { hull, spots, center: [u * c - v * s, u * s + v * c], angle, wide: (Math.max(...vs) - Math.min(...vs)) / 2, box: [Math.max(box[0], all[0]), Math.max(box[1], all[1]), Math.min(box[2], all[2]), Math.min(box[3], all[3])], room };
}
// A made-up place, for showing a land before a map is read from the game.
export const SAMPLE = { terrain: [{ x: -520, z: -520, size: 1041, step: 1 }], start: [0, 0, 0], features: { ground: { lowest: 0, highest: 1000, spots: [[-110, 0, -230, 0], [110, 0, -230, 0], [130, 0, 0, 1], [-130, 0, 0, 1], [-110, 0, 230, 0], [110, 0, 230, 0], [0, 0, 0, 1]] } } };
export const sampleBase = (x, z) => 300 + Math.sin(x / 170) * 14 + Math.cos(z / 140 + x / 400) * 12;

// ---------- the shapes ----------
// Metres above the level of the land. u, v: from the middle, along and across the field. q: metres outside the field. d: metres to the nearest start place.
function shapeOf({ kind, height: H, size: S, rough }, noise, field) {
  const { at, sum, sharp, turn } = noise, c = Math.cos(turn), s = Math.sin(turn), small = (x, z) => rough * sum(x / 30, z / 30, 2) * 1.6, floor = (x, z) => sum(x / S / 1.3, z / S / 1.3, 2) * Math.min(3, H * 0.06);
  const crag = (x, z) => rough * H * 0.35 * (sharp(x / 45, z / 45, 2) - 0.5); // for slopes that nobody has to climb
  return {
    plain: (u, v) => sum(u / S, v / S, 2) * H * 0.7 + small(u, v),
    hills(u, v) { const a = u + at(u / S / 1.9, v / S / 1.9 + 9) * S * 0.5, b = v + at(u / S / 1.9 - 5, v / S / 1.9) * S * 0.5; return H * step01(0.5 + (at(a / S, b / S) + at(a / S * 2.1 + 3, b / S * 2.1) * 0.22) * 0.75) + small(u, v); },
    dunes(u, v) {
      const a = (u * c + v * s) / S + at(u / S / 2.4, v / S / 2.4) * 0.75, f = a - Math.floor(a), wave = f < 0.68 ? step01(f / 0.68) : step01((1 - f) / 0.32); return H * wave * (0.35 + 0.65 * clamp(0.6 + sum(u / S / 1.7 + 40, v / S / 1.7, 2) * 0.8, 0, 1)) + small(u, v) * 0.5;
    },
    valley(u, v) { const bend = at(u / S / 2.6, 3.7) * Math.min(S, 90) * 0.4, w = step2((Math.abs(v - bend) - field.wide * 0.8) / (S * 1.15)); return H * w * (0.85 + 0.3 * sum(u / S, v / S, 2)) + crag(u, v) * w * 1.4 + floor(u, v) + small(u, v); },
    mountains(u, v, q) {
      const a = u + at(u / 90, v / 90 + 5) * 24, b = v + at(u / 90 - 8, v / 90) * 24, w = step01((q + 5) / Math.max(90, S)); return w * H * (0.12 + sharp(a / S / 1.7, b / S / 1.7, 3) ** 1.6 * (0.75 + 0.45 * at(u / S / 3, v / S / 3))) + crag(u, v) * w * 0.5 + floor(u, v) + small(u, v);
    },
    crater(u, v, q) { const r = q - at(u / S, v / S) * 14, top = S * 0.55, rim = r < top ? step01((r + S * 0.15) / (top + S * 0.15)) ** 1.3 : 0.3 + 0.7 * (1 - step01((r - top) / (S * 0.9))); return H * rim * (0.86 + 0.24 * sum(u / 70, v / 70, 2)) + crag(u, v) * rim * 0.8 + floor(u, v) + small(u, v); },
    mesas(u, v, q, d) { const n = sum(u / S, v / S, 3) + step01(q / 60) * 0.22, far = step01((d - 30) / 40) * step01((q - 12) / 30), one = step01((n - 0.2) / 0.09), two = step01((n - 0.48) / 0.07); return H * far * (one * 0.62 + two * 0.38) + crag(u, v) * one * far * 0.25 + floor(u, v) + small(u, v); },
  }[kind];
}

// Heights of the finished land on a grid: { x0, z0, nx, nz, step, heights, level }, NaN where the ground stays as it is. base(x, z): the map's own ground.
export function makeLand(field, settings, base, { step = 1, lowest = 0, highest = 1e6, box = field.box } = {}) {
  const land = landOf(settings), noise = noiseOf(land.seed), shape = shapeOf(land, noise, field), { hull, spots, room } = field, [cx, cz] = field.center, c = Math.cos(field.angle), s = Math.sin(field.angle), H = land.height;
  const x0 = Math.ceil(box[0] / step) * step, z0 = Math.ceil(box[1] / step) * step, nx = Math.floor((box[2] - x0) / step) + 1, nz = Math.floor((box[3] - z0) / step) + 1, n = nx * nz;
  // The level is what most of the field had before, so little earth has to move.
  const old = (spots.length ? spots.map((p) => base(p[0], p[2])) : [[cx, cz], ...hull].map((p) => base(...p))).filter(Number.isFinite).sort((a, b) => a - b), level = clamp(old[old.length >> 1] ?? (lowest + highest) / 2, lowest + 8, Math.max(lowest + 8, highest - H * 1.6 - 8));
  const h = new Float32Array(n), part = new Float32Array(n), limit = new Float32Array(n), near = nearest(spots, x0, z0, nx, nz, step), walk = Math.tan(STEEP * RAD), gentle = Math.tan(SPOT * RAD), free = Math.tan(74 * RAD);
  for (let j = 0, i = 0; j < nz; j++) for (let k = 0; k < nx; k++, i++) {
    const x = x0 + k * step, z = z0 + j * step, b = base(x, z), q = outside(hull, x, z), r = room(x, z), bend = noise.sum(x / 130, z / 130, 2) * 55 + 12; // the edge of the land wanders, so nothing looks cut out
    const w = b === b && r > 0 ? Math.min(1 - step2((q + bend - FULL) / BAND), step2((q < 5 ? r : r - Math.max(0, bend) * 0.8 * step01(q / 60)) / EDGE)) : 0; part[i] = w; if (w <= 0) { h[i] = b; limit[i] = 1e6; continue; }
    const X = x - cx, Z = z - cz, u = X * c + Z * s, v = Z * c - X * s, d = near ? near[i] : Math.max(0, q + 60); h[i] = b + (level + shape(u, v, q, d) - b) * w; limit[i] = d < NEAR ? gentle : walk + (free - walk) * step01((Math.min(q, d) - 18) / 40);
  }
  const even = relax(h, part, limit, nx, nz, step); for (let i = 0; i < n; i++) { if (part[i] <= 0) { h[i] = NaN; continue; } h[i] = clamp(h[i] + (even[i] - h[i]) * step01(part[i] * 12), lowest + 0.2, highest - 0.2); }
  return { x0, z0, nx, nz, step, heights: h, level, part };
}
// Metres to the nearest start place, for each point of the grid.
function nearest(spots, x0, z0, nx, nz, step) {
  if (!spots.length) return null; const d = new Float32Array(nx * nz).fill(1e4); for (const [x, , z] of spots) { const a = Math.round((x - x0) / step), b = Math.round((z - z0) / step); for (let j = Math.max(0, b - 1); j <= Math.min(nz - 1, b + 1); j++) for (let i = Math.max(0, a - 1); i <= Math.min(nx - 1, a + 1); i++) d[j * nx + i] = Math.min(d[j * nx + i], Math.hypot(x0 + i * step - x, z0 + j * step - z)); }
  sweep(d, () => step, nx, nz); return d;
}
// Lowers every point to what its neighbours allow: at most cost(point) metres higher than the one beside it.
function sweep(h, cost, nx, nz) {
  for (const way of [1, -1]) for (let n = nx * nz, t = 0, i = way > 0 ? 0 : n - 1; t < n; t++, i += way) {
    const x = i % nx, first = way > 0 ? x > 0 : x < nx - 1, last = way > 0 ? x < nx - 1 : x > 0, up = i - way * nx, e = cost(i); let v = h[i];
    if (first && h[i - way] + e < v) v = h[i - way] + e; if (up >= 0 && up < n) { if (h[up] + e < v) v = h[up] + e; if (first && h[up - way] + e * Math.SQRT2 < v) v = h[up - way] + e * Math.SQRT2; if (last && h[up + way] + e * Math.SQRT2 < v) v = h[up + way] + e * Math.SQRT2; } if (v < h[i]) h[i] = v;
  }
}
// Takes steepness away where it is too steep: half by cutting the tops, half by filling the hollows.
function relax(h, part, limit, nx, nz, step) {
  const n = nx * nz, low = Float32Array.from(h, (v) => (v === v ? v : 1e6)), high = Float32Array.from(h, (v) => (v === v ? -v : 1e6)), cost = (i) => limit[i] * step; for (let k = 0; k < 2; k++) { sweep(low, cost, nx, nz); sweep(high, cost, nx, nz); }
  const mid = new Float32Array(n), out = new Float32Array(n); for (let i = 0; i < n; i++) mid[i] = (low[i] - high[i]) / 2;
  for (let z = 0, i = 0; z < nz; z++) for (let x = 0; x < nx; x++, i++) { if (part[i] <= 0 || !x || !z || x === nx - 1 || z === nz - 1 || part[i - 1] <= 0 || part[i + 1] <= 0 || part[i - nx] <= 0 || part[i + nx] <= 0) { out[i] = mid[i]; continue; } out[i] = (mid[i] * 4 + (mid[i - 1] + mid[i + 1] + mid[i - nx] + mid[i + nx]) * 2 + mid[i - nx - 1] + mid[i - nx + 1] + mid[i + nx - 1] + mid[i + nx + 1]) / 16; }
  return out;
}

// Gives a map new land in one step. Earlier changes of the ground go away. Returns the change for undo (see groundtools.js), or null.
export function newLand(ground, scene, settings) {
  const field = fieldOf(scene); if (!field) return null; const g = makeLand(field, settings, ground.base, { lowest: ground.lowest, highest: ground.highest }), old = putBackAll(ground).tiles;
  ground.begin(); for (const t of old) { const k = `${t.x},${t.z}`; ground.stroke.set(k, t.before); ground.tiles.get(k).fill(0); }
  for (let j = 0, i = 0; j < g.nz; j++) for (let k = 0; k < g.nx; k++, i++) if (g.heights[i] === g.heights[i]) ground.put1(g.x0 + k, g.z0 + j, g.heights[i]); return ground.end();
}
