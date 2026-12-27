// The user's changes to one game map. The game's own objects are 0..count-1; copies and placed models get higher numbers.
// Only differences are stored, so the map itself is never altered.
import { checkTarget } from './target.js';

export const PROJECT_VERSION = 2, MAX_COPIES = 5000;
// Objects from other maps are kept like the user's own models, under this name plus the game's name.
export const ASSET = 'asset:', isAsset = (model) => typeof model === 'string' && model.startsWith(ASSET);
const soundMatrix = (m) => Array.isArray(m) && m.length === 12 && m.every((v) => Number.isFinite(v) && Math.abs(v) < 100000)
  && [0, 3, 6].every((r) => { const l = Math.hypot(m[r], m[r + 1], m[r + 2]); return l > 1e-3 && l < 10000; });
const same = (a, b) => a === b || (a && b && a.i === b.i && a.model === b.model && Boolean(a.removed) === Boolean(b.removed) && (a.m === b.m || (a.m && b.m && a.m.every((v, k) => v === b.m[k]))));

export class Project {
  // base: "bare" starts from the empty land of the map, without its scenery; null is the whole map. target: where the mod puts it (see target.js).
  constructor({ level, game, count, title = 'My map', base = null, target = null }) {
    // features: one entry per tool (music, light, ...). Values are replaced, never edited in place, so undo stays exact.
    Object.assign(this, { level, game, count, title, base, target, revision: 0, features: {}, oldMusic: null });
    this.state = new Map(); this.next = count; this.past = []; this.future = [];
  }

  // state: undefined = as in the game; {m} = moved; {removed} = taken out; {i, m} = a copy of object i; {model, m} = the user's own model.
  source(id) { return id < this.count ? id : this.state.get(id)?.i; }
  put(id, value) { if (value) this.state.set(id, value); else this.state.delete(id); }

  // changes: [[id, value], ...] as one undo step. key: repeated steps with the same key merge (a drag, a slider).
  change(label, changes, key = null) {
    const list = changes.filter(([id, v]) => !same(this.state.get(id), v)); if (!list.length) return false;
    const last = this.past.at(-1), merge = key && last?.key === key && !this.future.length && list.every(([id]) => last.before.has(id));
    const step = merge ? last : { label, key, before: new Map(list.map(([id]) => [id, this.state.get(id)])), after: new Map() };
    for (const [id, v] of list) { step.after.set(id, v); this.put(id, v); }
    if (!merge) { this.past.push(step); if (this.past.length > 300) this.past.shift(); }
    this.future.length = 0; return true;
  }
  // changes: objects that change in the same step, as in change().
  setFeature(name, value, label, key = null, changes = []) {
    const before = this.features[name]; if (JSON.stringify(before) === JSON.stringify(value) && !changes.length) return false;
    const last = this.past.at(-1), merge = key && last?.key === key && last.feature === name && !this.future.length;
    if (merge) last.value = value; else { this.past.push({ label, key, feature: name, old: before, value, before: new Map(changes.map(([id]) => [id, this.state.get(id)])), after: new Map(changes) }); for (const [id, v] of changes) this.put(id, v); if (this.past.length > 300) this.past.shift(); }
    this.apply(name, value); this.future.length = 0; return true;
  }
  apply(name, value) { if (value === undefined) delete this.features[name]; else this.features[name] = value; }
  // For tools that keep their own data, such as the ground: run(dir) is called with 'undo' or 'redo'.
  // changes: objects that change in the same step, as in change().
  record(label, run, changes = []) { this.past.push({ label, run, before: new Map(changes.map(([id]) => [id, this.state.get(id)])), after: new Map(changes) }); for (const [id, v] of changes) this.put(id, v); if (this.past.length > 300) this.past.shift(); this.future.length = 0; }
  seal() { const s = this.past.at(-1); if (s) s.key = null; }
  undo() { const s = this.past.pop(); if (!s) return null; for (const [id, v] of s.before) this.put(id, v); if (s.feature) this.apply(s.feature, s.old); s.run?.('undo'); this.future.push(s); return s; }
  redo() { const s = this.future.pop(); if (!s) return null; for (const [id, v] of s.after) this.put(id, v); if (s.feature) this.apply(s.feature, s.value); s.run?.('redo'); this.past.push(s); return s; }

  get copies() { let n = 0; for (const id of this.state.keys()) if (id >= this.count) n++; return n; }
  summary() {
    let moved = 0, removed = 0, copied = 0, models = 0, assets = 0;
    for (const [id, v] of this.state) if (isAsset(v.model)) assets++; else if (v.model) models++; else if (id >= this.count) copied++; else if (v.removed) removed++; else moved++;
    return { moved, removed, copied, models, assets };
  }

  toJSON() {
    const edits = [], copies = [], placed = [], assets = [];
    for (const [id, v] of [...this.state].sort((a, b) => a[0] - b[0])) if (isAsset(v.model)) assets.push({ asset: v.model.slice(ASSET.length), m: v.m }); else if (v.model) placed.push({ model: v.model, m: v.m }); else if (id >= this.count) copies.push({ i: v.i, m: v.m }); else edits.push(v.removed ? { i: id, remove: true } : { i: id, m: v.m });
    const features = { ...this.features }; if (features.models) features.models = { ...features.models, placed }; if (assets.length) features.assets = { placed: assets };
    return { version: PROJECT_VERSION, level: this.level, game: this.game, count: this.count, title: this.title, revision: this.revision, ...(this.base ? { base: this.base } : {}), ...(this.target ? { target: this.target } : {}), edits, copies, features, ...(this.oldMusic ? { music: this.oldMusic } : {}) };
  }

  static parse(raw) {
    if (!raw || typeof raw !== 'object' || ![1, PROJECT_VERSION].includes(raw.version)) throw new Error('This file is not a map project from this editor.');
    if (typeof raw.level !== 'string' || !Number.isInteger(raw.count) || raw.count < 1 || !Number.isInteger(raw.game)) throw new Error('This map project is damaged.');
    const target = raw.target == null ? null : checkTarget(raw.target); if (![undefined, null, 'bare'].includes(raw.base) || (raw.target != null && !target)) throw new Error('This map project is damaged.');
    const p = new Project({ level: raw.level, game: raw.game, count: raw.count, title: String(raw.title ?? '').slice(0, 60).trim() || 'My map', base: raw.base ?? null, target });
    p.revision = Number.isInteger(raw.revision) ? raw.revision : 0;
    // Version 1 had one song for everything. The page turns it into track changes once it knows the map's tracks.
    if (raw.music?.file) p.oldMusic = { file: String(raw.music.file), volume: Number.isFinite(raw.music.volume) ? raw.music.volume : 1 };
    if (!Array.isArray(raw.edits) || !Array.isArray(raw.copies) || raw.copies.length > MAX_COPIES) throw new Error('This map project is damaged.');
    const inside = (i) => Number.isInteger(i) && i >= 0 && i < raw.count;
    for (const e of raw.edits) { if (!inside(e.i) || p.state.has(e.i) || !(e.remove === true || soundMatrix(e.m))) throw new Error('This map project is damaged.'); p.state.set(e.i, e.remove ? { removed: true } : { m: e.m }); }
    for (const c of raw.copies) { if (!inside(c.i) || !soundMatrix(c.m)) throw new Error('This map project is damaged.'); p.state.set(p.next++, { i: c.i, m: c.m }); }
    if (raw.features !== undefined) {
      if (!raw.features || typeof raw.features !== 'object' || Array.isArray(raw.features)) throw new Error('This map project is damaged.');
      p.features = structuredClone(raw.features); const models = p.features.models;
      if (models) {
        const known = new Set((models.models ?? []).map((m) => m.id));
        for (const c of models.placed ?? []) { if (!known.has(c.model) || !soundMatrix(c.m)) throw new Error('This map project is damaged.'); p.state.set(p.next++, { model: c.model, m: c.m }); }
        delete models.placed;
      }
      for (const c of p.features.assets?.placed ?? []) { if (typeof c.asset !== 'string' || !soundMatrix(c.m)) throw new Error('This map project is damaged.'); p.state.set(p.next++, { model: ASSET + c.asset, m: c.m }); }
      delete p.features.assets;
    }
    return p;
  }
}

// Matrices are 12 numbers: right, up, forward, position.
export const moved = (m, dx, dy, dz) => { const o = m.slice(); o[9] += dx; o[10] += dy; o[11] += dz; return o; };
export function turned(m, angle, cx = m[9], cz = m[11]) {
  const c = Math.cos(angle), s = Math.sin(angle), o = m.slice();
  for (let r = 0; r < 12; r += 3) { const px = r === 9 ? cx : 0, pz = r === 9 ? cz : 0, x = m[r] - px, z = m[r + 2] - pz; o[r] = x * c + z * s + px; o[r + 2] = -x * s + z * c + pz; }
  return o;
}
export const resized = (m, k) => m.map((v, i) => (i < 9 ? v * k : v));

// Rotation shown as X, Y, Z in degrees: roll (Z) first, then pitch (X), then heading (Y).
const DEG = Math.PI / 180;
function rotationRows([ax, ay, az]) {
  const [x, y, z] = [ax * DEG, ay * DEG, az * DEG], cx = Math.cos(x), sx = Math.sin(x), cy = Math.cos(y), sy = Math.sin(y), cz = Math.cos(z), sz = Math.sin(z);
  return [cy * cz + sy * sx * sz, cx * sz, -sy * cz + cy * sx * sz, -cy * sz + sy * sx * cz, cx * cz, sy * sz + cy * sx * cz, sy * cx, -sx, cy * cx];
}
const lengths = (m) => [0, 3, 6].map((r) => Math.hypot(m[r], m[r + 1], m[r + 2]) || 1);
const det = (m) => m[0] * (m[4] * m[8] - m[5] * m[7]) - m[1] * (m[3] * m[8] - m[5] * m[6]) + m[2] * (m[3] * m[7] - m[4] * m[6]);
export function anglesOf(m) {
  const l = lengths(m), s = det(m) < 0 ? -1 : 1, r = [m[0] / l[0] * s, m[1] / l[0] * s, m[2] / l[0] * s], u = m[4] / l[1], f = [m[6] / l[2], m[7] / l[2], m[8] / l[2]];
  const x = Math.asin(Math.max(-1, Math.min(1, -f[1]))), flat = Math.abs(f[1]) > 0.99995;
  return [x, flat ? Math.atan2(-r[2], r[0]) : Math.atan2(f[0], f[2]), flat ? 0 : Math.atan2(r[1], u)].map((v) => { const d = Math.round(v / DEG * 1000) / 1000; return d === 0 ? 0 : d; });
}
export const sizeOf = (m) => Math.cbrt(Math.abs(det(m)));
// spin: 9 numbers applied after the object's own rotation, around a point.
export function spun(m, spin, [cx, cy, cz] = [m[9], m[10], m[11]]) {
  const o = m.slice(), c = [cx, cy, cz];
  for (let r = 0; r < 12; r += 3) { const v = [0, 1, 2].map((k) => m[r + k] - (r === 9 ? c[k] : 0)); for (let k = 0; k < 3; k++) o[r + k] = v[0] * spin[k] + v[1] * spin[3 + k] + v[2] * spin[6 + k] + (r === 9 ? c[k] : 0); }
  return o;
}
// The spin that takes an object from its current angles to new ones.
export function spinTo(m, angles) {
  const a = rotationRows(anglesOf(m)), b = rotationRows(angles), o = [];
  for (let r = 0; r < 3; r++) for (let c = 0; c < 3; c++) o.push(a[r] * b[c] + a[3 + r] * b[3 + c] + a[6 + r] * b[6 + c]);
  return o;
}
export function axisSpin([x, y, z], angle) {
  const c = Math.cos(angle), s = Math.sin(angle), t = 1 - c;
  return [t * x * x + c, t * x * y + s * z, t * x * z - s * y, t * x * y - s * z, t * y * y + c, t * y * z + s * x, t * x * z + s * y, t * y * z - s * x, t * z * z + c];
}
