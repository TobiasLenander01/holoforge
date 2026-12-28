// Small building blocks for the interface: elements, icons, messages, dialogs and server calls.
export const $ = (id) => document.getElementById(id);
export const el = (tag, props = {}, ...kids) => { const { style, data, ...rest } = props, e = Object.assign(document.createElement(tag), rest); if (style) Object.assign(e.style, style); if (data) Object.assign(e.dataset, data); e.append(...kids.flat(Infinity).filter((k) => k != null && k !== false)); return e; };

const PATHS = {
  move: 'M12 2v20M2 12h20M12 2l-3 3M12 2l3 3M12 22l-3-3M12 22l3-3M2 12l3-3M2 12l3 3M22 12l-3-3M22 12l-3 3',
  rotate: 'M20 12a8 8 0 1 1-2.6-5.9M20 3v5h-5',
  scale: 'M4 20h7v-7H4zM14 10l6-6M15 4h5v5M11 4H4v5M20 13v7h-5',
  cube: 'M12 2.5l8.5 4.7v9.6L12 21.5l-8.5-4.7V7.2zM3.5 7.2L12 12l8.5-4.8M12 12v9.5',
  boundary: 'M4 5v15M12 4v15M20 5v15M4 9l8-1.5 8 1.5M4 15l8-1.5 8 1.5',
  model: 'M12 2.5l7 4v4M5 10.5v-4l7-4M5 6.5l7 4 7-4M12 10.5v5M8.5 18.5L12 22l3.5-3.5M12 22v-7',
  up: 'M12 20V5M6 11l6-6 6 6M4 20h16', down: 'M12 4v15M6 13l6 6 6-6M4 4h16', smooth: 'M2 15c4 0 4-7 10-7s6 7 10 7', flat: 'M3 14h18M7 18h10M12 3v7M9 7l3 3 3-3',
  ground: 'M2 19l6.5-11 4 6.5L15 11l7 8zM6.7 11l1.8 1.5 1.8-1.5',
  water: 'M12 3s6.5 7 6.5 11.5a6.5 6.5 0 0 1-13 0C5.500 10 12 3 12 3zM9 15.500a3 3 0 0 0 3 3',
  texture: 'M3 4h18v16H3zM3 16l5-5 4 4 3-3 6 6M15.500 8.500h.01',
  light: 'M12 8a4 4 0 1 0 0 8 4 4 0 0 0 0-8zM12 2v2.500M12 19.500V22M2 12h2.500M19.500 12H22M4.900 4.900l1.800 1.800M17.300 17.300l1.800 1.800M4.900 19.100l1.800-1.800M17.300 6.700l1.800-1.800',
  music: 'M9 18V5l11-2v13M9 18a3 3 0 1 1-6 0 3 3 0 0 1 6 0zM20 16a3 3 0 1 1-6 0 3 3 0 0 1 6 0z',
  planet: 'M12 5.500a6.500 6.500 0 1 0 0 13 6.500 6.500 0 0 0 0-13zM6.500 8.600C3 11 1.300 13.500 2 15c1 2 6.500 1 12-1.500S23 7 22 5.500c-.7-1.200-3-1-6 0',
  undo: 'M4 9h10a6 6 0 0 1 0 12h-3M4 9l5-5M4 9l5 5', redo: 'M20 9H10a6 6 0 0 0 0 12h3M20 9l-5-5M20 9l-5 5',
  help: 'M12 2.500a9.500 9.500 0 1 0 0 19 9.500 9.500 0 0 0 0-19zM9.300 9.500a2.800 2.800 0 1 1 4 2.500c-.9.400-1.300 1-1.300 2M12 17.300h.01',
  export: 'M12 15V3M12 3L7.500 7.500M12 3l4.500 4.500M4 14v6h16v-6', back: 'M15 4l-8 8 8 8', chevron: 'M6 9l6 6 6-6',
  search: 'M10.500 4a6.500 6.500 0 1 0 0 13 6.500 6.500 0 0 0 0-13zM15.500 15.500L21 21', trash: 'M4 6h16M9 6V3.500h6V6M6 6l1 15h10l1-15M10 10v7M14 10v7',
  copy: 'M8 8h12v12H8zM16 8V4H4v12h4', drop: 'M12 3v11M12 14l-4-4M12 14l4-4M4 20h16', reset: 'M4 12a8 8 0 1 0 2.600-5.900M4 3v5h5',
  play: 'M7 4l13 8-13 8z', stop: 'M6 6h12v12H6z', plus: 'M12 4v16M4 12h16', upload: 'M12 16V4M12 4L7 9M12 4l5 5M4 20h16', lock: 'M5 11h14v10H5zM8 11V7.500a4 4 0 0 1 8 0V11',
  folder: 'M3 6h6l2 2.500h10V19H3z',
  library: 'M3 3h7v7H3zM14 3h7v7h-7zM3 14h7v7H3zM14 17.500h7M17.500 14v7',
  dice: 'M4 4h16v16H4zM8.500 8.500h.01M15.500 8.500h.01M12 12h.01M8.500 15.500h.01M15.500 15.500h.01', camera: 'M3 7h4l2-3h6l2 3h4v13H3zM12 9.500a3.700 3.700 0 1 0 0 7.400 3.700 3.700 0 0 0 0-7.400z', steps: 'M10 6h11M10 12h11M10 18h11M3 6l1.500 1.500L7 5M3 12l1.500 1.500L7 11M3 18l1.500 1.500L7 17', next: 'M9 4l8 8-8 8',
  layers: 'M12 3l9 5-9 5-9-5zM3 12.500l9 5 9-5M3 16.500l9 5 9-5', magnet: 'M5 4v8a7 7 0 0 0 14 0V4h-4.500v8a2.500 2.500 0 0 1-5 0V4zM5 8h4.500M14.500 8H19', mute: 'M4 9v6h4l5 4V5L8 9zM17 9l5 6M22 9l-5 6', check: 'M4 12.500l5 5L20 6.500', close: 'M5 5l14 14M19 5L5 19', focus: 'M4 9V4h5M15 4h5v5M20 15v5h-5M9 20H4v-5M12 10a2 2 0 1 0 0 4 2 2 0 0 0 0-4z',
};
export function icon(name) {
  const s = document.createElementNS('http://www.w3.org/2000/svg', 'svg'); s.setAttribute('viewBox', '0 0 24 24'); s.setAttribute('class', 'icon'); s.setAttribute('aria-hidden', 'true');
  const p = document.createElementNS('http://www.w3.org/2000/svg', 'path'); p.setAttribute('d', PATHS[name] ?? ''); s.append(p); return s;
}
// A button with an icon, a label, or both.
export const button = (label, onclick, { ico, title, cls = '', disabled = false, only = false } = {}) => { const b = el('button', { onclick, title: title ?? (only ? label : ''), className: cls, disabled, type: 'button' }, ico && icon(ico), !only && el('span', { textContent: label })); if (only) b.setAttribute('aria-label', label); return b; };

// Open or closed state of each section is remembered for the visit.
const closed = new Set();
export function section(title, ico, body, { open = true, note } = {}) {
  const key = title; if (!open && !section.seen.has(key)) closed.add(key); section.seen.add(key);
  const d = el('details', { className: 'section', open: !closed.has(key) }, el('summary', {}, ico && icon(ico), el('span', { textContent: title }), note && el('small', { textContent: note }), icon('chevron')), el('div', { className: 'body' }, body));
  d.addEventListener('toggle', () => { if (d.open) closed.delete(key); else closed.add(key); }); return d;
}
section.seen = new Set();

export function slider(label, value, { min = 0, max = 1, step = 0.01, show = (v) => v, reset, onInput, onDone, title = '', disabled = false } = {}) {
  const out = el('output', { textContent: show(value) }), i = el('input', { type: 'range', min, max, step, value, disabled, title, ariaLabel: label });
  const paint = () => i.style.setProperty('--at', `${((i.value - min) / (max - min)) * 100}%`); paint();
  i.oninput = () => { paint(); out.textContent = show(+i.value); onInput?.(+i.value); }; i.onchange = () => onDone?.(+i.value);
  if (reset !== undefined) { i.ondblclick = () => { i.value = reset; i.oninput(); i.onchange(); }; i.title = [title, 'Double-click to reset.'].filter(Boolean).join(' '); }
  return el('label', { className: 'slider' }, el('span', { textContent: label }), out, i);
}
export const check = (label, checked, onchange, title = '') => el('label', { className: 'check', title }, el('input', { type: 'checkbox', checked, onchange: (e) => onchange(e.target.checked) }), el('span', { textContent: label }));
export const colour = (label, value, onInput, onDone, title = '') => el('label', { className: 'colour', title }, el('span', { textContent: label }), el('input', { type: 'color', value, oninput: (e) => onInput?.(e.target.value), onchange: (e) => onDone?.(e.target.value) }));
export const muted = (text) => el('p', { className: 'muted', textContent: text });
// Where you are in a task of several steps.
export const stepper = (names, at) => el('ol', { className: 'stepper', ariaLabel: `Step ${at + 1} of ${names.length}` }, names.map((n, i) => { const li = el('li', { className: i < at ? 'done' : i === at ? 'on' : '' }, el('i', {}, i < at ? icon('check') : String(i + 1)), n); if (i === at) li.setAttribute('aria-current', 'step'); return li; }));
export const group = (...kids) => el('div', { className: 'row' }, ...kids);

export function toast(text, bad = false) { const t = el('div', { className: `toast${bad ? ' bad' : ''}`, textContent: text }); $('toasts').append(t); setTimeout(() => t.remove(), bad ? 9000 : 3500); while ($('toasts').children.length > 4) $('toasts').firstChild.remove(); }
export const guard = (fn) => async (...a) => { try { return await fn(...a); } catch (e) { console.error(e); toast(e.message, true); } };
export function show(title, content, buttons, { locked = false, wide = false } = {}) {
  const dialog = $('dialog');
  return new Promise((resolve) => {
    const row = el('div', { className: 'row end' }, ...buttons.map((b) => button(b.label, () => { if (b.keep) return b.keep(); dialog.close(); resolve(b.value); }, { cls: b.primary ? 'primary' : '' })));
    dialog.className = wide ? 'wide' : ''; dialog.setAttribute('aria-label', title); dialog.replaceChildren(el('h2', { textContent: title }), ...[].concat(content).map((c) => (typeof c === 'string' ? el('p', { textContent: c }) : c)), row);
    dialog.oncancel = (e) => { if (locked) e.preventDefault(); else resolve(null); }; if (!dialog.open) dialog.showModal();
  });
}

// waiting(progress) is called while the server still reads the list of maps (503); then the request is sent again.
export async function api(path, { waiting, ...options } = {}) {
  let r; try { r = await fetch(`/api${path}`, options); } catch { throw Object.assign(new Error('Holoforge is not running. Start it again with "Start Holoforge". Your changes are still open here.'), { offline: true }); }
  if (!r.ok) {
    const e = await r.json().catch(() => ({})); if (r.status === 503 && e.waiting) { waiting?.(e.waiting); await new Promise((ok) => setTimeout(ok, 300)); return api(path, { waiting, ...options }); }
    throw Object.assign(new Error(e.error ?? 'The editor could not do that.'), { status: r.status });
  }
  return options.raw ? r : r.json();
}
// Runs a task on the server and shows its progress.
let busy = false; export const isBusy = () => busy;
// progress(percent, text): shows it somewhere else than in a window of its own.
export async function runJob(title, note, begin, progress = null) {
  if (busy) throw new Error('The editor is still busy. Wait for it to finish.'); busy = true;
  const bar = el('progress', { max: 100, value: 0 }), text = muted('Starting');
  if (title) show(title, [note, bar, text], [], { locked: true });
  try {
    await begin(); let misses = 0;
    for (;;) {
      await new Promise((r) => setTimeout(r, 300)); let j; try { j = await api('/job'); misses = 0; } catch (e) { if (++misses > 5) throw e; continue; }
      bar.value = j.percent; text.textContent = j.text; progress?.(j.percent, j.text); if (j.state === 'done') return j.result; if (j.state === 'failed') throw new Error(j.error); if (!j.state) throw new Error('The editor was restarted. Try again.');
    }
  } finally { busy = false; if (title && $('dialog').open) $('dialog').close(); }
}

// Lets the user pick a file. Resolves to null when nothing was chosen.
export const pickFile = (accept) => new Promise((resolve) => { const i = el('input', { type: 'file', accept }); i.onchange = () => resolve(i.files[0] ?? null); i.oncancel = () => resolve(null); i.click(); });
export const safeName = (name) => name.normalize('NFKD').replace(/[^\w .()-]+/g, '_').replace(/^[^\w]+/, '').slice(-90) || 'file';
export const title = (s) => (s ?? '').toLowerCase().replace(/(^|[\s(/-])([a-z])/g, (_, a, b) => a + b.toUpperCase()).replace(/\bIi\b/g, 'II').replace(/\bVs\b/g, 'vs').replace(/\bMc85\b/g, 'MC85');
export const clock = (s) => `${Math.floor(s / 60)}:${String(Math.floor(s % 60)).padStart(2, '0')}`;
export const ago = (t) => { const m = (Date.now() - t) / 60000; return m < 1 ? 'just now' : m < 60 ? `${Math.floor(m)} min ago` : m < 1440 ? `${Math.floor(m / 60)} h ago` : new Date(t).toLocaleDateString(); };
