// Sky, sun, fog and colours of the map.
import { el, button, section, slider, check, colour, muted, group, pickFile, guard } from '../ui.js';
import { lightState, fromSlider, toSlider, pictureColors, matchPicture, matchSun, lookValues } from '/shared/lightpreview.js';
import { MOODS, mainLook, looksFor, edited, setLight, setSky, setFarShadows, setMood } from '/shared/lightedit.js';
import { readHdr, hdrToPixels } from '/shared/hdr.js';
import { toHex, fromHex, strengthOf } from '../colour.js';

let current = null, all = true, more = false, always = false, held = null, shownSky = '', skyTex = null; const pictures = new Map();
const UK = (s) => s?.replace(/([Cc])olor/g, '$1olour');
const look = (ed) => ed.scene('light').looks.find((l) => l.id === current) ?? mainLook(ed.scene('light')), targets = (ed) => looksFor(ed.scene('light'), look(ed), all);
const put = (ed, values, label, opts) => ed.set('light', setLight(ed.scene('light'), ed.get('light'), targets(ed), values), label, opts);

// The user's picture as a canvas, with its main colours. Only the upper half when it is very wide.
async function picture(ed, file) {
  if (pictures.has(file)) return pictures.get(file); const r = await fetch(ed.fileUrl(file)); if (!r.ok) throw new Error('Your sky picture is missing from the project.'); const blob = await r.blob(); let source;
  if (/\.hdr$/i.test(file)) { const h = readHdr(new Uint8Array(await blob.arrayBuffer())); source = await createImageBitmap(new ImageData(hdrToPixels(h), h.width, h.height)); } else source = await createImageBitmap(blob).catch(() => { throw new Error('The picture could not be read. Use PNG, JPG or HDR.'); });
  const scaled = (w) => { const c = el('canvas', { width: Math.min(w, source.width) }); c.height = Math.max(1, Math.round((c.width * source.height) / source.width)); c.getContext('2d', { willReadFrequently: true }).drawImage(source, 0, 0, c.width, c.height); return c; };
  if (source.width < 64 || source.height < 32) throw new Error('This picture is too small for a sky. Use one that is at least 2048 pixels wide.');
  const canvas = scaled(4096), small = scaled(512), out = { canvas, upper: source.width >= source.height * 3, wide: source.width / source.height, colours: pictureColors(small.getContext('2d').getImageData(0, 0, small.width, small.height).data, small.width, small.height), url: URL.createObjectURL(blob), hdr: /\.hdr$/i.test(file) };
  pictures.set(file, out); return out;
}
async function apply(ed) {
  if (!ed.scene('light') || !ed.renderer) return; if (ed.S.tool !== 'light' && !always) { ed.renderer.setLook({}); return ed.paint(); }
  const l = look(ed), edits = ed.get('light'), own = edits?.skies?.[l.id], pic = own && await picture(ed, own.file), key = own?.file ?? l.sky?.image ?? '';
  if (key !== shownSky) {
    const old = skyTex; shownSky = key; skyTex = null; if (pic) skyTex = ed.renderer.picture(pic.canvas); else if (key) skyTex = ed.renderer.picture(await createImageBitmap(new Blob([await ed.mapFile(key)])));
    if (old && old !== skyTex) ed.renderer.gl.deleteTexture(old); if (skyTex) { const gl = ed.renderer.gl; gl.bindTexture(gl.TEXTURE_2D, skyTex); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE); }
  }
  // Interiors have no sun of their own, so they are shown in the light of the main weather.
  const base = l.values.sunStrength == null ? mainLook(ed.scene('light')) : l, joined = { ...base, sky: l.sky ?? base.sky, fogCurve: l.fogCurve ?? base.fogCurve, values: { ...base.values, ...l.values } }, s = lightState(joined, { ...edited(edits, base), ...edited(edits, l) }, pic?.colours, own?.brightness ?? 1);
  // The game's camera settings differ a lot between maps. The original light is shown at a normal brightness, and changes compared with that.
  const first = lightState(joined), bright = (v) => v[0] * 0.2126 + v[1] * 0.7152 + v[2] * 0.0722, k = 0.62 / Math.max(1e-4, bright(first.skyColor) + 0.55 * bright(first.sunColor)), x = (v) => v.map((q) => q * k);
  ed.renderer.setLook({ film: true, sun: s.sunDirection, sunColour: x(s.sunColor), up: x(s.skyColor), down: x(s.groundColor), fog: x(s.fog?.color ?? s.horizon), fogScale: s.fog?.start ?? 0, fogPower: s.fog?.end ?? 0, fogCurve: s.fog?.curve ?? [0, 0, 0, 0], groundFog: s.heightFog ? [s.heightFog.top, s.heightFog.depth, s.heightFog.sight] : [0, 1, 0],
    skyTop: x(s.top), brightness: s.grade.brightness, contrasts: s.grade.contrast, saturations: s.grade.saturation, hue: s.grade.hue, vignette: s.vignette, sky: skyTex && s.picture ? { tex: skyTex, gain: s.picture.gain * k, turn: s.picture.turn, from: s.picture.from, to: s.picture.to, bottom: pic ? (pic.upper ? 0 : -1) : s.picture.from, top: pic ? 1 : s.picture.to, level: pic ? 0 : l.sky?.level ?? 0 } : null }); ed.paint();
}

function control(ed, s) {
  const l = look(ed), mine = edited(ed.get('light'), l), was = l.values[s.key], now = lookValues(l, mine)[s.key], key = `light ${s.key}`, label = UK(s.label), hint = UK([s.hint, l.off?.includes(s.key) && !(s.key in mine) ? 'Not set by this weather; the number is the game\'s usual one.' : ''].filter(Boolean).join(' ')), live = (v) => put(ed, { [s.key]: v }, label, { merge: key, redraw: false }), done = () => ed.seal(), mark = (n) => { if (s.key in mine) n.classList.add('changed'); return n; };
  const text = (v) => `${Number.isInteger(s.step) || Math.abs(v) >= 100 ? Math.round(v).toLocaleString('en') : +v.toFixed(2)}${s.unit ? (/^[°×]/.test(s.unit) ? '' : ' ') + s.unit : ''}`, line = (name, value, orig, set) => slider(name, toSlider(s, value), { max: 1, step: s.log ? 0.002 : Math.min(0.01, s.step / (s.max - s.min)), show: (p) => text(Math.abs(p - toSlider(s, value)) < 1e-6 ? value : fromSlider(s, p)), reset: toSlider(s, orig), title: hint, onInput: (p) => set(fromSlider(s, p)), onDone: done }), mean = (v) => v.reduce((a, b) => a + b, 0) / v.length;
  if (s.kind === 'switch') return mark(check(label, now, (v) => { put(ed, { [s.key]: v }, label); }, hint));
  if (s.kind === 'number') return mark(line(label, now, was, live));
  if (s.kind === 'color') return mark(colour(label, toHex(now), (v) => live(fromHex(v, Math.min(1, strengthOf(now)))), done, hint));
  if (s.kind === 'tint') return mark(el('div', { className: 'body-in' }, colour(label, toHex(now), (v) => live([...fromHex(v), Math.max(0.3, lookValues(l, edited(ed.get('light'), l))[s.key][3])]), done, hint), slider(`${label}, amount`, now[3], { show: (v) => `${Math.round(v * 100)}%`, reset: was[3], onInput: (v) => live([...lookValues(l, edited(ed.get('light'), l))[s.key].slice(0, 3), v]), onDone: done })));
  if (s.kind === 'pair') return mark(el('div', { className: 'body-in' }, ['east and west', 'north and south'].map((n, k) => line(`${label}, ${n}`, now[k], was[k], (v) => { const p = lookValues(l, edited(ed.get('light'), l))[s.key].slice(); p[k] = v; live(p); }))));
  return mark(line(label, mean(now), mean(was), (v) => { const m = mean(now); live(now.map((x) => (m > 1e-6 ? (x / m) * v : v))); })); // three numbers, one slider
}

async function chooseSky(ed) {
  const f = await pickFile('.png,.jpg,.jpeg,.hdr'); if (!f) return; if (!/\.(png|jpe?g|hdr)$/i.test(f.name)) throw new Error('Use a PNG, JPG or HDR picture.');
  const file = await ed.upload(f, f.name), p = await picture(ed, file), sc = ed.scene('light'), looks = targets(ed); let next = setSky(sc, ed.get('light'), looks, { file, brightness: 1, fog: true });
  if (p.colours.sun.clear) for (const l of looks) if (l.values.sunTurn != null) next = setLight(sc, next, [l], matchPicture(p.colours, lookValues(l, edited(next, l)))); ed.set('light', next, 'Sky picture');
}

export default {
  key: 'light', label: 'Sky, light', ico: 'light', hint: 'Drag in the view to move the sun. Hold right mouse to look around.', available: (ed) => Boolean(ed.scene('light')?.looks?.length),
  // Empty land has little else to show its mood, so it always has the light of the game.
  opened(ed) { current = null; all = true; always = Boolean(ed.S.scene.bare); shownSky = ''; skyTex = null; for (const p of pictures.values()) URL.revokeObjectURL(p.url); pictures.clear(); if (always) guard(apply)(ed); },
  show: apply,
  // Calls draw() while the view shows the light of the game, whatever tool is open.
  async during(ed, draw) { const was = always; always = true; try { await apply(ed); return draw(); } finally { always = was; await apply(ed); } },
  restored(ed) { shownSky = ''; skyTex = null; return apply(ed); }, enter: (ed) => guard(apply)(ed), leave(ed) { setTimeout(() => guard(apply)(ed)); }, changed(ed, key) { if (key === 'light') guard(apply)(ed); },
  // Dragging in the view moves the sun.
  down(ed, x, y) { const v = lookValues(look(ed), edited(ed.get('light'), look(ed))); held = v.sunTurn == null ? null : { x, y, turn: v.sunTurn, height: v.sunHeight, key: `sun${performance.now()}` }; },
  move(ed, x, y, e, dragging) { if (!dragging || !held || Math.hypot(x - held.x, y - held.y) < 3) return; put(ed, { sunTurn: (((held.turn - (x - held.x) * 0.25) % 360) + 360) % 360, sunHeight: Math.max(0.5, Math.min(90, held.height - (y - held.y) * 0.15)) }, 'Move the sun', { merge: held.key, redraw: false }); },
  up(ed) { held = null; ed.S.project?.seal(); },
  draw(ed) {
    const sc = ed.scene('light'), edits = ed.get('light'), l = look(ed), bare = ed.S.scene.bare, out = sc.looks.filter((x) => x.kind === 'outdoor' && (!bare || x.main || x === l)), own = edits?.skies?.[l.id], pic = own && pictures.get(own.file), mine = edited(edits, l), sun = pic?.colours.sun.clear, groups = [...new Set(sc.settings.map((s) => s.group))], kinds = [['Weathers', out], ['Parts of the map', sc.looks.filter((x) => x.kind === 'area')], ['Interiors', sc.looks.filter((x) => x.kind === 'interior')], ['Cutscenes', sc.looks.filter((x) => x.kind === 'film')]];
    if (own && !pic) guard(async () => { await picture(ed, own.file); ed.drawPanel(true); })();
    return [el('header', {}, el('h2', { textContent: 'Sky and light' }), sc.looks.length > 1 ? el('select', { ariaLabel: 'What to change', onchange: (e) => { current = e.target.value; guard(apply)(ed); ed.drawPanel(true); } }, kinds.filter(([, list]) => list.length).map(([name, list]) => el('optgroup', { label: name }, list.map((x) => el('option', { value: x.id, textContent: x.name, selected: x === l }))))) : null,
      out.length > 1 && l.kind === 'outdoor' && check('Change all weathers of this map', all, (v) => { all = v; ed.drawPanel(true); }, bare ? 'Your planet always has its main weather.' : 'The game picks one of them when a match starts.'), l.shared?.length ? muted(`Other maps use this light too and change with it: ${l.shared.join(', ').replace(/_/g, ' ')}.`) : null, muted('The view shows this light while you edit it. The game adds shadows and glow, so it looks a bit different there.')),
      l.kind === 'outdoor' && section('Quick moods', 'light', [group(Object.entries(MOODS).map(([k, m]) => button(m.label, () => ed.set('light', setMood(sc, edits, targets(ed), k), m.label)))), group(button('Original light', () => { const next = { ...edits, looks: { ...edits?.looks } }; for (const x of targets(ed)) delete next.looks[x.id]; ed.set('light', setLight(sc, next, [], {}), 'Original light'); }, { ico: 'reset', disabled: !targets(ed).some((x) => edits?.looks?.[x.id]) }))]),
      l.sky && section('Sky picture', 'texture', [el('img', { className: 'sky-pic', alt: 'The sky', src: pic && !pic.hdr ? pic.url : pic ? pic.canvas.toDataURL('image/jpeg', 0.8) : `/api/maps/${ed.S.map}/files/${l.sky.image}` }), l.sky.replace ? [own ? el('p', { className: 'strong', textContent: own.file }) : muted('Use a 360 degree picture, twice as wide as high. PNG, JPG or HDR; HDR gives the best sun.'),
        group(button(own ? 'Another picture…' : 'Choose a picture…', guard(() => chooseSky(ed)), { ico: 'upload', cls: own ? '' : 'primary' }), own && button('Original', () => ed.set('light', setSky(sc, edits, targets(ed), null), 'Original sky'), { ico: 'reset' })),
        pic && pic.wide < 1.6 && el('p', { className: 'warn', textContent: 'This picture is not wide enough to go around the whole sky, so it will look stretched.' }),
        own && slider('Picture brightness', own.brightness ?? 1, { min: 0.1, max: 3, step: 0.05, show: (v) => `${Math.round(v * 100)}%`, reset: 1, onInput: (v) => ed.set('light', setSky(sc, ed.get('light'), targets(ed), { ...own, brightness: v }), 'Picture brightness', { merge: 'skyb', redraw: false }), onDone: () => ed.seal() }),
        sun && l.values.sunTurn != null && [muted('Line up the sun in the picture with the light:'), group(button('Turn the picture', () => put(ed, matchPicture(pic.colours, lookValues(l, mine)), 'Line up the sun'), { title: 'Shadows and soft light keep fitting' }), button('Move the light', () => put(ed, matchSun(pic.colours, lookValues(l, mine)), 'Line up the sun')))]] : muted(`This picture can't be replaced: ${l.sky.why}.`)]),
      ...groups.map((g) => { const list = sc.settings.filter((s) => s.group === g && s.key in l.values), basic = list.filter((s) => more || !s.more), n = list.filter((s) => s.key in mine).length; return basic.length ? section(g === 'Picture' ? 'Camera and colours' : g, { Sun: 'light', Sky: 'planet', Fog: 'layers', Weather: 'water' }[g] ?? 'texture', [g === 'Sun' && (mine.sunTurn != null || mine.sunHeight != null) && muted('Soft bounced light and reflections were made for the original sun and stay as they were.'), basic.map((s) => control(ed, s)),
        g === 'Sun' && sc.farShadows && (ed.S.scene.bare || mine.sunTurn != null || mine.sunHeight != null) && el('label', { className: 'pick' }, el('span', { textContent: 'Shadows far away' }), el('select', { onchange: (e) => ed.set('light', setFarShadows(ed.get('light'), e.target.value), 'Far shadows') }, [['keep', ed.S.scene.bare ? 'None (the stored ones show the old land)' : 'Keep the original ones'], !ed.S.scene.bare && ['off', 'None'], ['live', 'Draw while playing (not tested)']].filter(Boolean).map(([v, t]) => el('option', { value: v, textContent: t, selected: v === (edits?.farShadows ?? 'keep') }))))], { open: g === 'Sun' || g === 'Fog', note: n ? `${n} changed` : '' }) : null; }),
      el('div', { className: 'body tail' }, check('Show more settings', more, (v) => { more = v; ed.drawPanel(true); }), check('Show this light in all tools', always, (v) => { always = v; guard(apply)(ed); }))];
  },
};
