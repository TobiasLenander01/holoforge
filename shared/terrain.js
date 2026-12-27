// Shaping the ground along a point or a path, and what moves along with it. Used by the page and by the API.
import { Ground, falloff, bumps, join } from './groundtools.js';

export const areaOf = (tiles) => tiles.reduce((a, t) => join(a, { x0: t.x * 64 - 1, z0: t.z * 64 - 1, x1: t.x * 64 + 64, z1: t.z * 64 + 64 }), null);
export const putBackAll = (ground) => ({ tiles: [...ground.tiles].map(([k, t]) => { const [x, z] = k.split(',').map(Number); return { x, z, before: t.slice(), after: null }; }) });

// Objects standing on the ground go up and down with it. objects: [[id, x, y, z]]; gives [[id, metres up]].
export function followers(ground, change, objects, near = 2) {
  const a = areaOf(change.tiles), out = [];
  for (const [id, x, y, z] of objects) { if (x < a.x0 || x > a.x1 || z < a.z0 || z > a.z1) continue; const up = Ground.moved(change, x, z); if (Math.abs(up) > 0.005 && Math.abs(y - (ground.height(x, z) - up)) < near) out.push([id, up]); }
  return out;
}

// An object that is back where the game had it needs no change of its own any more.
export const isOriginal = (m, original) => original.every((v, i) => Math.abs(v - m[i]) < (i > 8 ? 0.02 : 1e-4));

// How far a point is from a path, and how far along it (0 to 1).
function along(path, x, z) {
  let best = Infinity, part = 0, before = 0, total = 0; const lengths = path.slice(1).map((p, i) => Math.hypot(p[0] - path[i][0], p[1] - path[i][1])); for (const l of lengths) total += l;
  if (path.length === 1) return [Math.hypot(x - path[0][0], z - path[0][1]), 0];
  for (let i = 0; i < lengths.length; i++) { const [ax, az] = path[i], [bx, bz] = path[i + 1], l = lengths[i], t = l ? Math.max(0, Math.min(1, ((x - ax) * (bx - ax) + (z - az) * (bz - az)) / (l * l))) : 0, d = Math.hypot(x - ax - (bx - ax) * t, z - az - (bz - az) * t); if (d < best) { best = d; part = total ? (before + l * t) / total : 0; } before += l; }
  return [best, part];
}
// One whole change at once. path: [[x, z], ...]; one point makes a round spot. Gives the change for undo, or null.
//  raise, lower   metres in the middle            natural   metres of the biggest bumps, size = metres between them
//  flatten        level: a height, or [from, to] for a ramp along the path; missing: the height at the first point (and at the last)     smooth    strength 0 to 1
export function shape(ground, { brush, path, radius = 10, soft = 0.7, metres = 2, level, strength = 1, size = 20 }) {
  const hard = Math.max(0, Math.min(1, 1 - soft)), xs = path.map((p) => p[0]), zs = path.map((p) => p[1]), x0 = Math.ceil(Math.min(...xs) - radius), x1 = Math.floor(Math.max(...xs) + radius), z0 = Math.ceil(Math.min(...zs) - radius), z1 = Math.floor(Math.max(...zs) + radius);
  const ends = level === undefined ? [ground.height(...path[0]), ground.height(...path.at(-1))] : Array.isArray(level) ? level : [level, level]; if (brush === 'flatten' && !ends.every(Number.isFinite)) throw new Error('There is no ground at the start or end of that path.');
  ground.begin(); for (let round = 0; round < (brush === 'smooth' ? Math.ceil(6 * strength) : 1); round++) {
    const reach = Math.max(1, Math.min(12, Math.round(radius / 8))), next = []; // smoothing reads every height before writing any
    for (let z = z0; z <= z1; z++) for (let x = x0; x <= x1; x++) {
      const [d, t] = along(path, x, z), f = falloff(d / radius, hard); if (f <= 0) continue; const h = ground.height(x, z); if (h !== h) continue; let to = h;
      if (brush === 'smooth') { let s = 0, n = 0; for (const [i, j] of [[0, 0], [reach, 0], [-reach, 0], [0, reach], [0, -reach], [reach, reach], [-reach, reach], [reach, -reach], [-reach, -reach]]) { const v = ground.height(x + i, z + j); if (v === v) { s += v; n++; } } to = h + (s / n - h) * f; }
      else if (brush === 'flatten') to = h + (ends[0] + (ends[1] - ends[0]) * t - h) * f * strength; else if (brush === 'natural') to = h + bumps(x, z, size) * metres * f; else if (brush === 'raise' || brush === 'lower') to = h + (brush === 'lower' ? -metres : metres) * f; else throw new Error('Brushes are raise, lower, smooth, flatten and natural.');
      next.push(x, z, to);
    }
    for (let i = 0; i < next.length; i += 3) ground.put1(next[i], next[i + 1], next[i + 2]);
  }
  return ground.end();
}
