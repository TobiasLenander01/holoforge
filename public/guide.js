// The steps from empty land to a mod, on top of the 3D view. Each opens the tool for it. Can be closed, and opened again with the button at the top.
import { $, el, icon, button, guard } from './ui.js';

const STEPS = [
  { name: 'Shape the land', text: 'Hills, paths, craters', tools: ['terrain'], done: ({ features: f }) => f.ground },
  { name: 'Add objects', text: 'Buildings, rocks, plants', tools: ['library', 'objects'], done: (p) => { const s = p.summary(); return s.copied + s.models + s.assets > 0 || (!p.base && s.moved + s.removed > 0); } },
  { name: 'Light and sky', text: 'Time of day, fog, colours', tools: ['light'], done: ({ features: f }) => f.light },
  { name: 'Music', text: 'Your own songs', tools: ['music'], done: ({ features: f }) => f.music },
];
const key = (ed) => `holoforge-steps-${ed.S.id}`;
const read = (ed) => { try { return JSON.parse(localStorage.getItem(key(ed))) ?? {}; } catch { return {}; } }, write = (ed, v) => { try { localStorage.setItem(key(ed), JSON.stringify({ ...read(ed), ...v })); } catch { /* the browser keeps nothing, so the steps show again next time */ } };
export const guideOff = (ed, off) => write(ed, { off });
let drawn = '';

// make(): opens the export. event 'export': a mod was made.
export function drawGuide(ed, make, event) {
  const box = $('guide'), p = ed.S.project; if (!p) { box.hidden = true; return; } if (event) write(ed, { made: true });
  // Planets of their own start with the steps open; for changed maps of the game they are there when asked for.
  const saved = read(ed), off = saved.off ?? !(p.base || p.target?.kind === 'new'); box.hidden = off; if (off) { drawn = ''; return; }
  const list = [...STEPS.map((s) => ({ ...s, tool: s.tools.find((t) => ed.hasTool(t)), ready: Boolean(s.done(p)) })).filter((s) => s.tool).map((s) => ({ ...s, on: ed.S.tool === s.tool, go: () => ed.useTool(s.tool) })), { name: 'Make the mod', text: 'And play it', ready: Boolean(saved.made), go: guard(make) }];
  const now = JSON.stringify([ed.S.id, list.map((s) => [s.name, s.ready, s.on])]); if (now === drawn) return; const had = [...box.querySelectorAll('li button')].indexOf(document.activeElement); drawn = now;
  box.replaceChildren(el('div', { className: 'guide-head' }, el('b', { textContent: 'Your planet in 5 steps' }), button('Close the steps', () => { guideOff(ed, true); drawGuide(ed, make); $('btn-steps')?.focus(); }, { ico: 'close', only: true, cls: 'quiet' })),
    el('ol', {}, list.map((s, i) => { const b = el('button', { type: 'button', className: [s.ready && 'ready', s.on && 'on'].filter(Boolean).join(' '), onclick: s.go }, el('i', {}, s.ready ? icon('check') : String(i + 1)), el('span', {}, el('b', { textContent: s.name }), el('small', { textContent: s.text }))); if (s.ready) b.setAttribute('aria-label', `${s.name}, done`); return el('li', {}, b); })));
  box.firstChild.firstChild.textContent = `Your planet in ${list.length} steps`; if (had >= 0) box.querySelectorAll('li button')[had]?.focus();
}
