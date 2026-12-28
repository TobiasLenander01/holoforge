// How far players may go before the game tells them to return to the battle.
import { el, button, section, check, muted, group, toast, guard } from '../ui.js';
import { under } from './terrain.js';
import { modesOf, groupName, labelOf, kindOf, friends, pointsOf, withOutlines, wrong, joined, outside, whole, nearestOn, LIMITS } from '/shared/boundary.js';

const HIGH = 9, GRAB = 13, TEAMS = [[0.95, 0.95, 0.95], [0.25, 0.55, 1], [1, 0.35, 0.25]], CHOSEN = [1, 0.75, 0.15], NS = 'http://www.w3.org/2000/svg';
let mode = null, id = null, corner = -1, drag = null, hover = null, together = false, extra = false, on = false;
const all = (ed) => ed.scene('boundary'), now = (ed, o) => pointsOf(ed.get('boundary'), o), chosen = (ed) => all(ed).outlines.find((o) => o.id === id);
const shown = (ed) => all(ed).outlines.filter((o) => o.mode === mode && (extra || onLand(o) || o.id === id)), mates = (ed) => (together ? friends(all(ed), chosen(ed)) : [chosen(ed)]);
const alike = (ed, o) => { const a = JSON.stringify(now(ed, o)), f = friends(all(ed), o); return f.length > 1 && f.every((x) => JSON.stringify(now(ed, x)) === a); };
const put = (ed, points, label, opts) => ed.set('boundary', withOutlines(all(ed), ed.get('boundary'), Object.fromEntries(mates(ed).map((o) => [o.id, points]))), label, opts);
const onLand = (o) => kindOf(o) === 'ground';
function choose(ed, o) { id = o.id; mode = o.mode; corner = -1; hover = null; together = alike(ed, o); walls(ed); }
function pickMode(ed, m) { mode = m; choose(ed, shown(ed)[0] ?? all(ed).outlines.find((o) => o.mode === m)); }

// Walls that stand on the ground, seen from far away as well.
const ground = (ed, x, z) => ed.renderer.groundAt(x, z) ?? ed.S.scene.start?.[1] ?? 0;
function wall(ed, p, colour, alpha) {
  const v = [], n = []; for (let i = 0; i < p.length; i++) { const a = p[i], b = p[(i + 1) % p.length], k = Math.max(1, Math.min(200, Math.ceil(Math.hypot(b[0] - a[0], b[1] - a[1]) / 6))); for (let s = 0; s <= k; s++) { const x = a[0] + (b[0] - a[0]) * (s / k), z = a[1] + (b[1] - a[1]) * (s / k), y = ground(ed, x, z), at = v.length / 3; v.push(x, y - 1, z, x, y + HIGH, z); if (s < k) n.push(at, at + 1, at + 2, at + 1, at + 3, at + 2); } }
  return { positions: new Float32Array(v), indices: new Uint32Array(n), colour, alpha };
}
function walls(ed) {
  if (!ed.renderer) return; if (!on || !mode) { ed.renderer.setWalls(null); return ed.paint(); } const seen = new Set([JSON.stringify(now(ed, chosen(ed)))]), list = [];
  for (const o of shown(ed)) { const p = now(ed, o), key = JSON.stringify(p); if (seen.has(key)) continue; seen.add(key); const teams = [...new Set(o.uses.map((u) => u.team))]; list.push(wall(ed, p, TEAMS[teams.length === 1 ? teams[0] : 0], 0.22)); }
  list.push(wall(ed, now(ed, chosen(ed)), CHOSEN, 0.5)); ed.renderer.setWalls(list); ed.paint();
}
// What is under the mouse: a corner of the chosen outline, a place on its line, or another outline.
function at(ed, x, y) {
  const p = now(ed, chosen(ed)); let best = null; p.forEach(([a, b], i) => { const s = ed.screen([a, ground(ed, a, b), b]); if (s) { const d = Math.hypot(s[0] - x, s[1] - y); if (d < GRAB && !(best?.d < d)) best = { corner: i, d }; } }); if (best) return best;
  const q = under(ed, x, y); if (!q) return null; const near = (o) => { const n = nearestOn(now(ed, o), q.x, q.z), s = ed.screen([n.at[0], ground(ed, ...n.at), n.at[1]]); return s && Math.hypot(s[0] - x, s[1] - y) < GRAB ? n : null; };
  const mine = near(chosen(ed)); if (mine) return { edge: mine.edge, at: mine.at }; const other = shown(ed).find((o) => o.id !== id && near(o)); return other ? { outline: other } : null;
}
function removeCorner(ed) {
  const p = now(ed, chosen(ed)); if (corner < 0 || !p[corner]) return; const next = p.filter((_, i) => i !== corner), no = wrong(next); if (no) return toast(`This corner has to stay: without it the boundary ${no}.`, true); corner = -1; put(ed, next, 'Remove a corner'); ed.drawPanel(true);
}
function wider(ed, by) { const p = joined([now(ed, chosen(ed))], { wider: by }); if (!p) return toast('That leaves nothing of the boundary.', true); corner = -1; put(ed, p, by > 0 ? 'Wider boundary' : 'Narrower boundary'); }
function above(ed) { const p = now(ed, chosen(ed)), x = p.map((q) => q[0]), z = p.map((q) => q[1]), mid = [(Math.min(...x) + Math.max(...x)) / 2, (Math.min(...z) + Math.max(...z)) / 2], c = ed.S.camera; c.pos = [mid[0], ground(ed, ...mid) + Math.max(Math.max(...x) - Math.min(...x), Math.max(...z) - Math.min(...z)) * 0.95 + 40, mid[1] - 1]; c.yaw = 0; c.pitch = -1.55; ed.paint(); }

export default {
  key: 'boundary', label: 'Boundary', ico: 'boundary', available: (ed) => Boolean(ed.scene('boundary')?.outlines?.length), hint: 'Drag a corner, or drag the line to add one. Delete removes a corner. Hold right mouse to look around.',
  opened(ed) { mode = id = null; on = extra = false; if (all(ed)) { const m = modesOf(all(ed)); pickMode(ed, m.includes('Mode1') ? 'Mode1' : m[0]); } }, closed() { mode = id = null; on = false; },
  enter(ed) { on = true; walls(ed); }, leave(ed) { on = false; walls(ed); }, restored: walls,
  changed(ed, key) { if (!mode || (key !== 'boundary' && key !== 'ground')) return; if (corner >= now(ed, chosen(ed)).length) corner = -1; if (!drag) together = alike(ed, chosen(ed)); walls(ed); },
  // For a picture of the map: true shows Supremacy or the first mode, otherwise the mode's id.
  reveal(ed, m) { if (!all(ed)) return; if (modesOf(all(ed)).includes(m)) pickMode(ed, m); on = true; walls(ed); },
  pressed(ed, code) { if (code !== 'Delete' && code !== 'Backspace') return false; removeCorner(ed); return true; },
  down(ed, x, y) {
    const h = at(ed, x, y); corner = -1; if (!h) return ed.drawPanel(true); if (h.outline) { choose(ed, h.outline); return ed.drawPanel(true); }
    drag = { key: `boundary${performance.now()}` }; if (h.corner !== undefined) corner = h.corner; else { const p = now(ed, chosen(ed)).slice(); if (p.length >= LIMITS.most) { drag = null; return toast(`A boundary can have ${LIMITS.most} corners.`, true); } p.splice(h.edge + 1, 0, h.at.map((v) => Math.round(v * 10) / 10)); corner = h.edge + 1; put(ed, p, 'Add a corner', { merge: drag.key, redraw: false }); } ed.paint();
  },
  move(ed, x, y, e, held) {
    if (!mode) return; if (!held || !drag) { hover = at(ed, x, y); return ed.paint(); } const q = under(ed, x, y); if (!q) return;
    const p = now(ed, chosen(ed)).slice(); p[corner] = [Math.round(q.x * 10) / 10, Math.round(q.z * 10) / 10]; if (!wrong(p)) put(ed, p, 'Move the boundary', { merge: drag.key, redraw: false }); // where the line would cross itself, the corner waits
  },
  up(ed) { if (drag) { drag = null; ed.seal(); } },
  overlay(ed, root) {
    if (!on || !mode) return; const draw = (tag, attrs) => { const e = document.createElementNS(NS, tag); for (const k in attrs) e.setAttribute(k, attrs[k]); root.append(e); };
    for (const o of [...shown(ed).filter((x) => x.id !== id), chosen(ed)]) {
      const p = now(ed, o), mine = o.id === id, teams = [...new Set(o.uses.map((u) => u.team))], colour = mine ? '#ffc22e' : `rgb(${TEAMS[teams.length === 1 ? teams[0] : 0].map((v) => v * 255)})`; let d = '', pen = false;
      for (let i = 0; i < p.length; i++) { const a = p[i], b = p[(i + 1) % p.length], k = Math.max(1, Math.min(60, Math.ceil(Math.hypot(b[0] - a[0], b[1] - a[1]) / 12))); for (let n = 0; n <= k; n++) { const x = a[0] + (b[0] - a[0]) * (n / k), z = a[1] + (b[1] - a[1]) * (n / k), s = ed.screen([x, ground(ed, x, z), z]); if (s) d += `${pen ? 'L' : 'M'}${s[0].toFixed(1)},${s[1].toFixed(1)}`; pen = Boolean(s); } }
      if (d) draw('path', { d, fill: 'none', stroke: colour, 'stroke-width': mine ? 2.5 : 1.5, opacity: mine ? 0.9 : 0.55 });
    }
    now(ed, chosen(ed)).forEach(([x, z], i) => { const s = ed.screen([x, ground(ed, x, z), z]); if (s) draw('circle', { cx: s[0], cy: s[1], r: i === corner ? 8 : hover?.corner === i ? 8 : 5.5, fill: i === corner ? '#fff' : '#ffc22e', stroke: '#1a1a1a', 'stroke-width': 2 }); });
    if (hover?.at && !drag) { const s = ed.screen([hover.at[0], ground(ed, ...hover.at), hover.at[1]]); if (s) draw('circle', { cx: s[0], cy: s[1], r: 5, fill: 'none', stroke: '#fff', 'stroke-width': 2 }); }
  },
  draw(ed) {
    const sc = all(ed), o = chosen(ed), out = outside(sc, ed.get('boundary'), o), many = friends(sc, o).length > 1, odd = Boolean(ed.S.scene.bare && many && onLand(o) && !together), mine = ed.get('boundary')?.outlines ?? {}, modes = modesOf(sc), inside = onLand(o);
    const one = () => { const p = whole(sc, ed.get('boundary'), o, Boolean(ed.S.scene.bare)); together = true; corner = -1; put(ed, p, 'One boundary for the whole battle'); };
    return [el('header', {}, el('h2', { textContent: 'Boundary' }), muted('Players who cross it are told to return to the battle. Computer players ignore it.')),
      section('Mode', 'layers', [modes.length > 1 && el('select', { ariaLabel: 'Mode', onchange: (e) => { pickMode(ed, e.target.value); ed.drawPanel(true); } }, modes.map((m) => el('option', { value: m, textContent: groupName(m), selected: m === mode }))),
        out.length > 0 && muted(`${out.length} starting place${out.length === 1 ? ' or post lies' : 's and posts lie'} outside every boundary of this mode.`),
        odd && muted('Each stage and team still has the boundary of the old map. On your own land that often stops players in the middle of the battle.'),
        (many || out.length > 0) && button('One boundary for the whole battle', guard(one), { ico: 'check', cls: out.length || odd ? 'primary' : '', title: 'All stages and both teams get one boundary that holds all of theirs and every starting place' }),
        many && check('Change all stages and teams together', together, (v) => { if (v) guard(one)(); else { together = false; ed.drawPanel(true); } }, 'When this is off, you change only the one that is selected below')]),
      section('Boundaries of this mode', 'boundary', [el('div', { className: 'list' }, shown(ed).map((x) => el('button', { className: x.id === id ? 'on' : '', onclick: () => { choose(ed, x); ed.drawPanel(true); } }, `${labelOf(sc, x)}${mine[x.id] ? ' (changed)' : ''}`))), sc.outlines.some((x) => x.mode === mode && kindOf(x) !== 'ground') && check(mode === 'Mode1' ? 'Show the ships too' : 'Show aircraft too', extra, (v) => { extra = v; if (!v && kindOf(chosen(ed)) !== 'ground') pickMode(ed, mode); walls(ed); ed.drawPanel(true); })]),
      section(`Change ${together ? 'all of them' : labelOf(sc, o).replace(/^./, (c) => c.toLowerCase())}`, 'move', [group(button('Wider', () => wider(ed, 5), { ico: 'plus', title: '5 m further out on all sides' }), button('Narrower', () => wider(ed, -5), { title: '5 m further in on all sides' })),
        group(button('See from above', () => above(ed), { ico: 'camera' }), button('Remove corner', () => removeCorner(ed), { ico: 'trash', disabled: corner < 0, title: 'Click a corner first (Delete)' })),
        button('Put back', () => { corner = -1; ed.set('boundary', withOutlines(sc, ed.get('boundary'), Object.fromEntries(mates(ed).map((x) => [x.id, null]))), 'Original boundary'); }, { ico: 'reset', disabled: !mates(ed).some((x) => mine[x.id]) })]),
      inside && muted('Make sure players can\'t get stuck in places inside the boundary that you don\'t want them to reach.')];
  },
};
