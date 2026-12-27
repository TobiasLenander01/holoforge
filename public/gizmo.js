// The handles on a selected object: arrows to move, rings to turn, and a box handle to resize.
import * as M from './math.js';
import { axisSpin } from '/shared/project.js';

const AXES = [[1, 0, 0], [0, 1, 0], [0, 0, 1]], COLOURS = ['#ff5d4d', '#6fd662', '#5aa5ff'], NAMES = ['X', 'Y', 'Z'], NS = 'http://www.w3.org/2000/svg';
const dot = (a, b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2], sub = (a, b) => a.map((v, i) => v - b[i]), add = (a, b, k) => a.map((v, i) => v + b[i] * k);
const svg = (tag, attrs, ...kids) => { const e = document.createElementNS(NS, tag); for (const k in attrs) e.setAttribute(k, attrs[k]); e.append(...kids); return e; };

export class Gizmo {
  // host: { ray(x, y), camera(), point(event), begin(), move(offset), spin(rotation, axis, degrees), size(factor), end(), snap() }
  constructor(root, project, host) {
    this.root = root; this.project = project; this.host = host; this.drag = null;
    root.addEventListener('pointerdown', (e) => { const g = e.target.closest('g[data-axis]'); if (!g || e.button) return; e.preventDefault(); e.stopPropagation(); root.setPointerCapture(e.pointerId); this.grab(+g.dataset.axis, host.point(e)); });
    root.addEventListener('pointermove', (e) => { if (this.drag) this.pull(host.point(e)); });
    for (const t of ['pointerup', 'pointercancel', 'lostpointercapture']) root.addEventListener(t, () => { if (this.drag) { this.drag = null; host.end(); } });
  }
  // Where along the axis the pointer is.
  along(axis, [x, y], from) { const { o, d } = this.host.ray(x, y), w = sub(from, o), b = dot(axis, d), k = 1 - b * b; return k < 1e-4 ? null : (b * dot(d, w) - dot(axis, w)) / k; }
  angle(axis, [x, y]) {
    const { o, d } = this.host.ray(x, y), k = dot(axis, d), c = this.center; if (Math.abs(k) < 0.06) return null; const t = dot(axis, sub(c, o)) / k; if (t < 0) return null;
    const p = sub(add(o, d, t), c), u = axis[1] ? [1, 0, 0] : [0, 1, 0], v = [axis[1] * u[2] - axis[2] * u[1], axis[2] * u[0] - axis[0] * u[2], axis[0] * u[1] - axis[1] * u[0]]; return Math.atan2(dot(p, v), dot(p, u));
  }
  grab(axis, p) {
    const a = AXES[axis], s = this.project(this.center); this.drag = { axis, p, from: this.center.slice(), at: this.along(a, p, this.center), angle: this.angle(a, p), turned: 0, reach: Math.max(20, Math.hypot(p[0] - s[0], p[1] - s[1])), s }; this.host.begin();
  }
  pull(p) {
    const d = this.drag, a = AXES[d.axis], snap = this.host.snap();
    if (this.mode === 'move') { const t = this.along(a, p, d.from); if (t == null || d.at == null) return; let k = t - d.at; if (Math.abs(k) > 3000) return; if (snap) k = Math.round(k / 0.5) * 0.5; this.host.move(a.map((v) => v * k)); }
    else if (this.mode === 'rotate') {
      // When a ring is seen from the side, sideways movement turns it instead.
      const now = this.angle(a, p); let step = now != null && d.angle != null ? now - d.angle : (p[0] - d.p[0]) * 0.01; d.angle = now; d.p = p; if (step > Math.PI) step -= 2 * Math.PI; if (step < -Math.PI) step += 2 * Math.PI; d.turned += step;
      const angle = snap ? Math.round(d.turned / (Math.PI / 12)) * (Math.PI / 12) : d.turned; this.host.spin(axisSpin(a, angle), d.from, angle * 180 / Math.PI);
    } else { let k = Math.max(0.02, Math.hypot(p[0] - d.s[0], p[1] - d.s[1]) / d.reach); if (snap) k = Math.max(0.1, Math.round(k * 10) / 10); this.host.size(k); }
  }
  draw(center, mode) {
    this.center = this.drag && mode !== 'move' ? this.drag.from : center; this.mode = mode; const s = center && this.project(this.center); if (!s || !mode) { if (this.root.firstChild) this.root.replaceChildren(); return; }
    const reach = Math.hypot(...sub(this.center, this.host.camera().pos)) * 0.13, on = (i) => (this.drag?.axis === i ? 'on' : ''), list = [];
    AXES.forEach((a, i) => {
      if (mode === 'rotate') {
        const u = AXES[(i + 1) % 3], v = AXES[(i + 2) % 3], eye = sub(this.host.camera().pos, this.center), front = [], all = [];
        for (let k = 0; k <= 64; k++) { const t = (k / 64) * 2 * Math.PI, r = u.map((q, n) => (q * Math.cos(t) + v[n] * Math.sin(t)) * reach), p = this.project(add(this.center, r, 1)); if (!p) return; const at = `${p[0].toFixed(1)},${p[1].toFixed(1)}`, near = dot(r, eye) > -reach * reach * 0.05; all.push(at); front.push((near && k && front.at(-1) !== '' ? 'L' : near ? 'M' : '') + (near ? at : '')); }
        list.push(svg('g', { 'data-axis': i, class: on(i) }, svg('polyline', { points: all.join(' '), class: 'axis', stroke: COLOURS[i], opacity: 0.25 }), svg('path', { d: front.join(''), class: 'axis', stroke: COLOURS[i] }), svg('path', { d: front.join('') || 'M0,0', class: 'hit' }))); return;
      }
      const e = this.project(add(this.center, a, reach)); if (!e) return; const l = Math.hypot(e[0] - s[0], e[1] - s[1]); if (l < 8) return; const x = (e[0] - s[0]) / l, y = (e[1] - s[1]) / l, line = { x1: s[0], y1: s[1], x2: e[0], y2: e[1] };
      const tip = mode === 'move' ? [[e[0] + x * 14, e[1] + y * 14], [e[0] - y * 6, e[1] + x * 6], [e[0] + y * 6, e[1] - x * 6]] : [[-6, -6], [6, -6], [6, 6], [-6, 6]].map(([a2, b2]) => [e[0] + a2, e[1] + b2]), label = svg('text', { x: e[0] + x * 25 - 4, y: e[1] + y * 25 + 4, fill: COLOURS[i] }); label.textContent = NAMES[i];
      list.push(svg('g', { 'data-axis': i, class: on(i) }, svg('line', { ...line, class: 'axis', stroke: COLOURS[i] }), svg('polygon', { points: tip.map((p) => p.map((q) => q.toFixed(1)).join()).join(' '), class: 'tip', fill: COLOURS[i] }), label, svg('line', { ...line, x2: e[0] + x * 12, y2: e[1] + y * 12, class: 'hit' })));
    });
    this.root.replaceChildren(...list);
  }
}
export const toScreen = (vp, w, h, p) => { const c = [0, 1, 2, 3].map((r) => vp[r] * p[0] + vp[4 + r] * p[1] + vp[8 + r] * p[2] + vp[12 + r]); return c[3] < 0.05 ? null : [(c[0] / c[3] + 1) / 2 * w, (1 - c[1] / c[3]) / 2 * h]; };
