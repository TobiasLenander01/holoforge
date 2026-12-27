// Shaping the ground: height changes in metres on a 1 m grid, kept in tiles of 64 x 64. No drawing in here.
// Typical use:  const g = new Ground(baseFrom(scene.terrain, floats), info);  g.begin();  g.brush('raise', x, z, { radius, strength }, seconds) ...  const change = g.end();  g.undo(change)

const SIDE = 64, MAGIC = 0x31445247, clamp = (x, a, b) => Math.max(a, Math.min(b, x)), key = (x, z) => x + ',' + z;

// The original ground from scene.terrain and terrain.bin (as Float32Array). Uses the finest grid that covers a point; NaN = no ground.
// A height of exactly 0 is how the game marks a hole (a cave entrance, a cellar), so that counts as no ground too.
export function baseFrom(grids, floats) {
  const list = [...grids].sort((a, b) => a.step - b.step).map(g => ({ ...g, at: g.offset / 4 }));
  return (x, z) => {
    for (const g of list) {
      const u = (x - g.x) / g.step, v = (z - g.z) / g.step, i = Math.floor(u), j = Math.floor(v), fx = u - i, fz = v - j; if (i < 0 || j < 0 || i + (fx > 0) >= g.size || j + (fz > 0) >= g.size) continue;
      const p = g.at + j * g.size + i, a = floats[p]; if (fx === 0 && fz === 0) { if (a > 0) return a; if (a === 0) return NaN; continue; }
      const r = fx > 0 ? 1 : 0, d = fz > 0 ? g.size : 0; if (a === 0 || floats[p + r] === 0 || floats[p + d] === 0 || floats[p + d + r] === 0) return NaN; const h = (a * (1 - fx) + floats[p + r] * fx) * (1 - fz) + (floats[p + d] * (1 - fx) + floats[p + d + r] * fx) * fz; if (h === h) return h;
    }
    return NaN;
  };
}

// Holes were made for the buildings of a map. Empty land has none, so they get the height of the coarser ground around them.
export function fillHoles(grids, floats) {
  for (let i = 0; i < floats.length; i++) if (floats[i] === 0) floats[i] = NaN; const base = baseFrom(grids, floats); for (const g of grids) for (let z = 0, p = g.offset / 4; z < g.size; z++) for (let x = 0; x < g.size; x++, p++) if (!(floats[p] > 0)) { const h = base(g.x + x * g.step, g.z + z * g.step); if (h === h) floats[p] = h; } return floats;
}

// Soft edge of a brush: 1 in the middle, 0 at the rim. hardness 0..1 is how much of it is fully strong.
export const falloff = (t, hardness = 0.3) => { if (t >= 1) return 0; if (t <= hardness) return 1; const s = (1 - t) / (1 - hardness); return s * s * (3 - 2 * s); };

const hash = (x, z) => { let h = Math.imul(x, 374761393) ^ Math.imul(z, 668265263); h = Math.imul(h ^ h >>> 13, 1274126177); return ((h ^ h >>> 16) >>> 0) / 4294967295 * 2 - 1; };
function wave(x, z) { const i = Math.floor(x), j = Math.floor(z), u = x - i, v = z - j, s = u * u * (3 - 2 * u), t = v * v * (3 - 2 * v); return (hash(i, j) * (1 - s) + hash(i + 1, j) * s) * (1 - t) + (hash(i, j + 1) * (1 - s) + hash(i + 1, j + 1) * s) * t; }
// Natural bumps, about -1..1. size = distance between the biggest ones in metres.
export function bumps(x, z, size) { let sum = 0, amount = 0.55; for (let o = 0, s = size; o < 4 && s >= 2; o++, s /= 2, amount /= 2) sum += wave(x / s + o * 17.3, z / s - o * 9.1) * amount; return sum; }

export class Ground {
  // info: features.ground (lowest, highest)
  constructor(base, info = {}) { this.base = base; this.lowest = (info.lowest ?? 0) + 0.1; this.highest = (info.highest ?? 1e6) - 0.1; this.tiles = new Map(); this.bases = new Map(); this.stroke = null; }

  tile(x, z) { return this.tiles.get(key(x, z)); }
  baseTile(x, z) { const k = key(x, z); let b = this.bases.get(k); if (!b) { b = new Float32Array(SIDE * SIDE); for (let j = 0; j < SIDE; j++) for (let i = 0; i < SIDE; i++) b[j * SIDE + i] = this.base(x * SIDE + i, z * SIDE + j); this.bases.set(k, b); if (this.bases.size > 600) this.bases.delete(this.bases.keys().next().value); } return b; }
  cell(x, z) { const t = this.tile(x >> 6, z >> 6); return t ? t[(z & 63) * SIDE + (x & 63)] : 0; }

  // Height change at any point, exactly as the exporter blends it.
  change(x, z) { const i = Math.floor(x), j = Math.floor(z), u = x - i, v = z - j; if (!u && !v) return this.cell(i, j); return (this.cell(i, j) * (1 - u) + this.cell(i + 1, j) * u) * (1 - v) + (this.cell(i, j + 1) * (1 - u) + this.cell(i + 1, j + 1) * u) * v; }
  height(x, z) { return this.base(x, z) + this.change(x, z); }
  get empty() { return !this.tiles.size; }

  begin() { this.stroke = new Map(); }
  // Everything since begin(), for undo and redo, or null if nothing changed.
  end() {
    const s = this.stroke, tiles = []; this.stroke = null; if (!s) return null;
    for (const [k, before] of s) { const now = this.tiles.get(k); if (!now) continue; if (now.every(v => v === 0)) this.tiles.delete(k); if (before ? before.some((v, i) => v !== now[i]) : now.some(v => v !== 0)) { const [x, z] = k.split(',').map(Number); tiles.push({ x, z, before: before ?? null, after: this.tiles.has(k) ? now.slice() : null }); } }
    return tiles.length ? { tiles } : null;
  }
  undo(change) { return this.put(change, 'before'); }
  redo(change) { return this.put(change, 'after'); }
  put(change, side) { let r = null; for (const t of change.tiles) { if (t[side]) this.tiles.set(key(t.x, t.z), t[side].slice()); else this.tiles.delete(key(t.x, t.z)); r = join(r, { x0: t.x * SIDE - 1, z0: t.z * SIDE - 1, x1: t.x * SIDE + SIDE, z1: t.z * SIDE + SIDE }); } return r; }

  // Sets the height of one whole-metre point during a stroke.
  put1(x, z, height) {
    const tx = x >> 6, tz = z >> 6, k = key(tx, tz), i = (z & 63) * SIDE + (x & 63), b = this.baseTile(tx, tz)[i]; if (b !== b || height !== height) return; let t = this.tiles.get(k); const now = Math.fround(clamp(height, this.lowest, this.highest) - b); if (now === (t ? t[i] : 0)) return;
    if (!t) this.tiles.set(k, t = new Float32Array(SIDE * SIDE)); if (!this.stroke.has(k)) this.stroke.set(k, t.some(v => v !== 0) ? t.slice() : null); t[i] = now;
  }

  // One moment of brushing. kind: raise, lower, smooth, flatten, natural. seconds since the last call.
  // radius 1..80 m; strength: metres per second in the middle (raise, lower, natural) or 0..1 (smooth, flatten); level: height for flatten; size: bump size for natural.
  // Returns the area that changed { x0, z0, x1, z1 } (points needing a new height), or null.
  brush(kind, x, z, { radius = 10, strength = 1, hardness = 0.3, level, size } = {}, seconds = 1 / 60) {
    const own = !this.stroke; if (own) this.begin(); radius = clamp(radius, 1, 80); let x0 = Math.ceil(x - radius), x1 = Math.floor(x + radius), z0 = Math.ceil(z - radius), z1 = Math.floor(z + radius), any = null;
    const soft = kind === 'smooth' ? this.softened(x0, z0, x1, z1, Math.max(1, Math.round(radius / 8))) : null, pace = 1 - Math.exp(-clamp(strength, 0, 1) * 8 * seconds), step = (kind === 'lower' ? -strength : strength) * seconds, wide = x1 - x0 + 1; if (kind === 'flatten' && level === undefined) level = this.height(x, z);
    if (!['raise', 'lower', 'smooth', 'flatten', 'natural'].includes(kind)) throw new Error('Unknown brush: ' + kind);
    for (let tz = z0 >> 6; tz <= z1 >> 6; tz++) for (let tx = x0 >> 6; tx <= x1 >> 6; tx++) {
      const base = this.baseTile(tx, tz), k = key(tx, tz); let t = this.tiles.get(k);
      for (let gz = Math.max(z0, tz * SIDE); gz <= Math.min(z1, tz * SIDE + 63); gz++) for (let gx = Math.max(x0, tx * SIDE); gx <= Math.min(x1, tx * SIDE + 63); gx++) {
        const f = falloff(Math.hypot(gx - x, gz - z) / radius, hardness); if (f <= 0) continue; const i = (gz & 63) * SIDE + (gx & 63), b = base[i]; if (b !== b) continue; const was = t ? t[i] : 0, h = b + was;
        const to = kind === 'smooth' ? h + (soft[(gz - z0) * wide + gx - x0] - h) * pace * f : kind === 'flatten' ? h + (level - h) * pace * f : kind === 'natural' ? h + bumps(gx, gz, size ?? Math.max(6, radius / 2)) * step * f : h + step * f;
        let now = Math.fround((to > h ? Math.min(to, Math.max(h, this.highest)) : Math.max(to, Math.min(h, this.lowest))) - b); if (now === was || now !== now) continue;
        if (!t) this.tiles.set(k, t = new Float32Array(SIDE * SIDE)); if (!this.stroke.has(k)) this.stroke.set(k, t.some(v => v !== 0) ? t.slice() : null); t[i] = now;
        any = any ? (any.x0 = Math.min(any.x0, gx), any.x1 = Math.max(any.x1, gx), any.z0 = Math.min(any.z0, gz), any.z1 = Math.max(any.z1, gz), any) : { x0: gx, z0: gz, x1: gx, z1: gz };
      }
    }
    if (own) this.end(); return any;
  }

  // Heights averaged over a square of 2 * reach + 1 metres.
  softened(x0, z0, x1, z1, reach) {
    const w = x1 - x0 + 1 + 2 * reach, h = z1 - z0 + 1 + 2 * reach, a = new Float64Array(w * h), b = new Float64Array(w * h), n = 2 * reach + 1, ow = x1 - x0 + 1, out = new Float32Array(ow * (z1 - z0 + 1));
    for (let tz = z0 - reach >> 6; tz <= z1 + reach >> 6; tz++) for (let tx = x0 - reach >> 6; tx <= x1 + reach >> 6; tx++) { const base = this.baseTile(tx, tz), t = this.tile(tx, tz); for (let z = Math.max(z0 - reach, tz * SIDE); z <= Math.min(z1 + reach, tz * SIDE + 63); z++) for (let x = Math.max(x0 - reach, tx * SIDE); x <= Math.min(x1 + reach, tx * SIDE + 63); x++) { const i = (z & 63) * SIDE + (x & 63); a[(z - z0 + reach) * w + x - x0 + reach] = base[i] + (t ? t[i] : 0); } }
    for (let z = 0; z < h; z++) { let last = a[z * w]; for (let x = 0; x < w; x++) { const i = z * w + x; if (a[i] === a[i]) last = a[i]; else a[i] = last; } }        // missing ground: use the neighbour
    for (let x = 0; x < w; x++) for (let z = 1; z < h; z++) if (a[z * w + x] !== a[z * w + x]) a[z * w + x] = a[(z - 1) * w + x]; for (let z = h - 2; z >= 0; z--) for (let x = 0; x < w; x++) if (a[z * w + x] !== a[z * w + x]) a[z * w + x] = a[(z + 1) * w + x];
    for (let z = 0; z < h; z++) { let s = 0; for (let x = 0; x < w; x++) { s += a[z * w + x]; if (x >= n) s -= a[z * w + x - n]; if (x >= n - 1) b[z * w + x - reach] = s / n; } }
    for (let x = 0; x < ow; x++) { let s = 0; for (let z = 0; z < h; z++) { s += b[z * w + x + reach]; if (z >= n) s -= b[(z - n) * w + x + reach]; if (z >= n - 1) out[(z - n + 1) * ow + x] = s / n; } } return out;
  }

  // How far a change moved the ground at a point: add this to y of objects standing there.
  static moved(change, x, z) {
    const at = (i, j) => { const t = change.tiles.find(q => q.x === i >> 6 && q.z === j >> 6); if (!t) return 0; const p = (j & 63) * SIDE + (i & 63); return (t.after ? t.after[p] : 0) - (t.before ? t.before[p] : 0); };
    const i = Math.floor(x), j = Math.floor(z), u = x - i, v = z - j; return (at(i, j) * (1 - u) + at(i + 1, j) * u) * (1 - v) + (at(i, j + 1) * (1 - u) + at(i + 1, j + 1) * u) * v;
  }

  // The file the exporter reads (ground.bin).
  save() {
    const list = [...this.tiles].filter(([, t]) => t.some(v => v !== 0)).map(([k, t]) => [...k.split(',').map(Number), t]).sort((a, b) => a[1] - b[1] || a[0] - b[0]), size = 8 + SIDE * SIDE * 4, out = new ArrayBuffer(8 + list.length * size), v = new DataView(out); v.setUint32(0, MAGIC, true); v.setInt32(4, list.length, true);
    list.forEach(([x, z, t], n) => { v.setInt32(8 + n * size, x, true); v.setInt32(12 + n * size, z, true); new Float32Array(out, 16 + n * size, SIDE * SIDE).set(t); }); return out;
  }
  load(buffer) {
    const v = new DataView(buffer), n = buffer.byteLength >= 8 && v.getUint32(0, true) === MAGIC ? v.getInt32(4, true) : -1, size = 8 + SIDE * SIDE * 4; if (n < 0 || buffer.byteLength !== 8 + n * size) throw new Error('The ground changes of this project are damaged.');
    this.tiles.clear(); for (let i = 0; i < n; i++) this.tiles.set(key(v.getInt32(8 + i * size, true), v.getInt32(12 + i * size, true)), new Float32Array(buffer.slice(16 + i * size, 8 + (i + 1) * size))); return this;
  }
  clear() { this.tiles.clear(); }
}

export const join = (a, b) => !a ? b : !b ? a : { x0: Math.min(a.x0, b.x0), z0: Math.min(a.z0, b.z0), x1: Math.max(a.x1, b.x1), z1: Math.max(a.z1, b.z1) };
