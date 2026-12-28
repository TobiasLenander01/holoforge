// The planet in the menu and on the loading screen.
import { el, button, section, slider, check, colour, muted, group, pickFile, toast, guard } from '../ui.js';
import { PlanetPreview, portraitPng, recordPlanetMovie, kindOf } from '/shared/planetvideo.js';
import { checkMovie } from '/shared/webm.js';
import { toHex, fromHex, strengthOf } from '../colour.js';
import { newPlanet, cleanName, plainAbout, NAME_MAX, ABOUT_MAX } from '/shared/target.js';

const LOOKS = { map: { turn: 0, tilt: 0, shade: 1 }, picture: { turn: 0, tilt: 0, shade: 0 } };
let canvas = null, preview = null, image = null, bin = null, view = 'menu', shown = '';
const get = (ed) => ed.get('planet') ?? {};
// "source" and "loading" are the editor's own notes; the exporter reads texture, tint, atmosphere and movie.
function put(ed, next, label, opts) { const n = Object.fromEntries(Object.entries({ ...get(ed), ...next }).filter(([, v]) => v !== undefined)); ed.set('planet', Object.keys(n).length ? n : undefined, label, opts); }
const recipe = (d) => JSON.stringify([d.source?.file, d.source?.kind, d.source?.turn, d.source?.tilt, d.source?.shade, d.view ?? 'horizon']);
const options = (d) => { const { kind, turn, tilt, shade } = d.source; return { kind, shade, portrait: { turn, tilt }, movie: { turn, tilt: kind === 'map' ? tilt - 40 : tilt, view: d.view ?? 'horizon' } }; };
const bitmap = async (blob) => { try { return await createImageBitmap(blob); } catch { throw new Error('The picture could not be read. Use PNG or JPG.'); } };

async function show3d(ed) {
  const s = ed.scene('planet'), d = get(ed); if (!s) return;
  if (!preview) { canvas = el('canvas', { width: 640, height: 640, className: 'planet-view' }); preview = new PlanetPreview(canvas); bin ??= new Uint8Array(await ed.mapFile('planet.bin')); if (!preview.setSection(s, bin)) toast('This graphics card can\'t show the original planet picture.', true); shown = ''; }
  const want = d.source ? recipe(d) : ''; if (want !== shown) { if (d.source) { const r = await fetch(ed.fileUrl(d.source.file)); if (!r.ok) throw new Error('Your planet picture is missing from the project.'); image = await bitmap(await r.blob()); } else image = null; preview.setPicture(image, image ? options(d) : {}); shown = want; }
  preview.setColours({ tint: d.tint, atmosphere: d.atmosphere }); size(ed);
}
function size(ed) { const wide = view === 'loading' && image; if (!wide && view === 'loading') view = 'menu'; canvas.width = wide ? 640 : 640; canvas.height = wide ? 360 : 640; preview.view = view; if (wide) preview.play(); else { preview.stop(); preview.draw(0); } }
const portrait = async (ed, source) => ed.upload(await portraitPng(image, { kind: source.kind, turn: source.turn, tilt: source.tilt, shade: source.shade, size: ed.scene('planet').texture.width, cut: ed.scene('planet').texture.cut }), `planet-portrait-${Date.now().toString(36)}.png`);
const apply = async (ed, change, label) => { const d = get(ed), source = { ...d.source, ...change }; put(ed, { source, texture: await portrait(ed, source), tint: d.tint ?? [1, 1, 1], loading: d.loading ?? true }, label); await show3d(ed); };

async function choose(ed) {
  const f = await pickFile('.png,.jpg,.jpeg'); if (!f) return; image = await bitmap(f); const kind = kindOf(image.width, image.height), file = await ed.upload(f, f.name); await apply(ed, { file, kind, ...LOOKS[kind] }, 'Planet picture'); ed.drawPanel(true);
}
// What the game shows in words: the map's name, the planet it is on, and the description.
function names(ed) {
  const now = ed.S.project.target; if (now?.kind !== 'new') return section('Name and description', 'planet', [muted('This project takes the place of a map of the game, so it keeps the names of that map. To give it your own, choose "A planet of its own" when you export the mod.')], { open: false });
  const set = (change) => { ed.setTarget(newPlanet(change, { play: ed.S.project.target.modes, old: ed.S.project.target })); ed.drawPanel(true); }, bare = Boolean(ed.S.project.base);
  const line = (label, value, placeholder, title, done) => { const i = el('input', { type: 'text', maxLength: NAME_MAX, value, placeholder, spellcheck: false, onchange: () => done(cleanName(i.value)) }); return el('label', { className: 'pick', title }, el('span', { textContent: label }), i); };
  const about = el('textarea', { rows: 4, maxLength: ABOUT_MAX, value: now.about ?? '', placeholder: bare ? plainAbout(now) : 'The description of the map it started as', onchange: () => set({ about: about.value }) });
  return section('Name and description', 'planet', [line('Name in the game', now.name, '', 'Shown in the menus and on the loading screen', (v) => set(v ? { name: v } : {})), line('Planet it is on', now.places?.planet ?? '', bare ? now.name : ed.scene('planet')?.name ?? '', 'The small line above the name while the map loads', (v) => set({ places: { planet: v || null } })), el('label', { className: 'pick', title: 'Shown on the loading screen and in the menus' }, el('span', { textContent: 'Description' }), about)]);
}
async function ownMovie(ed) { const f = await pickFile('.webm'); if (!f) return; const bytes = new Uint8Array(await f.arrayBuffer()), wrong = checkMovie(bytes); if (wrong) throw new Error(wrong); put(ed, { movie: await ed.upload(f, f.name), movieOf: 'own', loading: true }, 'Loading screen movie'); }

export default {
  key: 'planet', label: 'Planet', ico: 'planet', available: (ed) => Boolean(ed.scene('planet')),
  opened() { preview?.dispose(); preview = canvas = image = bin = null; view = 'menu'; shown = ''; },
  closed() { preview?.dispose(); preview = null; }, leave() { preview?.stop(); }, enter(ed) { guard(show3d)(ed).then(() => ed.drawPanel(true)); },
  changed(ed, key) { if (key === 'planet' && ed.S.tool === 'planet') guard(show3d)(ed); },
  // Before exporting: the loading screen movie is made from the picture, unless it already was.
  async prepare(ed, progress) {
    let d = get(ed); const s = ed.scene('planet'), picture = async () => { image ??= await bitmap(await (await fetch(ed.fileUrl(d.source.file))).blob()); };
    if (s && d.source && !d.texture) { progress(0, 'Making the planet picture'); await picture(); put(ed, { texture: await portrait(ed, d.source), tint: d.tint ?? [1, 1, 1] }, 'Planet picture'); d = get(ed); } if (!s?.movie || !d.source || !d.loading || d.movieOf === 'own' || (d.movie && d.movieOf === recipe(d))) return;
    progress(0, 'Making the loading screen movie'); await picture(); const o = options(d);
    const movie = await recordPlanetMovie({ image, kind: o.kind, shade: o.shade, ...o.movie, onProgress: (p) => progress(p * 100, 'Making the loading screen movie') }); put(ed, { movie: await ed.upload(new Blob([movie]), `planet-movie-${Date.now().toString(36)}.webm`), movieOf: recipe(d) }, 'Loading screen movie');
  },
  draw(ed) {
    const s = ed.scene('planet'), d = get(ed), src = d.source, air = { ...s.atmosphere, ...d.atmosphere }, tint = d.tint ?? s.tint ?? [1, 1, 1], others = s.maps.length - 1, colours = (next, merge) => put(ed, next, 'Planet colour', { merge, redraw: false });
    const turn = (key, label, min, max, show = (v) => `${v}°`, step = 1) => slider(label, src[key], { min, max, step, show, onDone: guard((v) => apply(ed, { [key]: v }, label)) });
    return [el('header', {}, el('h2', { textContent: `Planet ${ed.S.project.target?.kind === 'new' ? ed.S.project.target.places?.planet ?? (ed.S.project.base ? ed.S.project.target.name : s.name) : s.name}` }), muted(`Shown in the menu and on the loading screen.${others > 0 ? ` ${others} other map${others > 1 ? 's' : ''} of this planet ${others > 1 ? 'show' : 'shows'} it too.` : ''}`)),
      el('div', { className: 'body planet-box' }, canvas, src && group(...[['menu', 'Menu'], ['loading', 'Loading screen']].map(([k, n]) => button(n, () => { view = k; size(ed); ed.drawPanel(true); }, { cls: view === k ? 'on' : '' })))),
      names(ed),
      s.texture && section('Picture', 'texture', [src ? el('p', { className: 'strong', textContent: src.file }) : muted('Use a picture of a planet, or a flat surface map that is twice as wide as high. PNG or JPG.'),
        group(button(src ? 'Another picture…' : 'Choose a picture…', guard(() => choose(ed)), { ico: 'upload', cls: src ? '' : 'primary' }), src && button('Original', () => { put(ed, { source: undefined, texture: undefined, tint: undefined, movie: d.movieOf === 'own' ? d.movie : undefined, movieOf: d.movieOf === 'own' ? 'own' : undefined, loading: d.movieOf === 'own' ? true : undefined, view: undefined }, 'Original planet'); }, { ico: 'reset' })),
        src && el('label', { className: 'pick' }, el('span', { textContent: 'The picture is' }), el('select', { onchange: guard((e) => apply(ed, { kind: e.target.value, ...LOOKS[e.target.value] }, 'Kind of picture')) }, [['map', 'a flat surface map'], ['picture', 'a finished planet']].map(([v, t]) => el('option', { value: v, textContent: t, selected: v === src.kind })))),
        src && [turn('turn', 'Turn', -180, 180), turn('tilt', 'Tilt', -90, 90), turn('shade', 'Light and shadow', 0, 1, (v) => `${Math.round(v * 100)}%`, 0.05)]]),
      s.texture && section('Colour', 'light', [colour('Planet tint', toHex(tint), (v) => colours({ tint: fromHex(v, strengthOf(tint)) }, 'tint'), () => ed.seal()), slider('Brightness', strengthOf(tint), { max: 2, step: 0.02, show: (v) => `${Math.round(v * 100)}%`, onInput: (v) => { const k = strengthOf(get(ed).tint ?? tint), c = get(ed).tint ?? tint; colours({ tint: c.map((x) => (x / k) * Math.max(0.01, v)) }, 'bright'); }, onDone: () => ed.seal() }),
        s.atmosphere && [colour('Atmosphere', toHex(air.color), (v) => colours({ atmosphere: { ...get(ed).atmosphere, color: fromHex(v, strengthOf(air.color)) } }, 'air'), () => ed.seal()), slider('Atmosphere visibility', air.opacity, { show: (v) => `${Math.round(v * 100)}%`, onInput: (v) => colours({ atmosphere: { ...get(ed).atmosphere, opacity: v } }, 'op'), onDone: () => ed.seal() }), air.strength != null && slider('Atmosphere glow', air.strength, { max: 6, step: 0.05, show: (v) => v.toFixed(1), onInput: (v) => colours({ atmosphere: { ...get(ed).atmosphere, strength: v } }, 'str'), onDone: () => ed.seal() })],
        (d.tint || d.atmosphere) && group(button('Original colours', () => put(ed, { tint: src ? [1, 1, 1] : undefined, atmosphere: undefined }, 'Original colours'), { ico: 'reset' }))]),
      s.movie && section('Loading screen', 'play', [src && d.movieOf !== 'own' && check('Show this planet on the loading screen', d.loading !== false, (on) => put(ed, { loading: on, ...(on ? {} : { movie: undefined, movieOf: undefined }) }, 'Loading screen')),
        src && d.loading !== false && d.movieOf !== 'own' && el('label', { className: 'pick' }, el('span', { textContent: 'View' }), el('select', { onchange: (e) => { put(ed, { view: e.target.value }, 'Loading screen view'); view = 'loading'; guard(show3d)(ed); } }, [['horizon', 'Close to the surface'], ['whole', 'The whole planet']].map(([v, t]) => el('option', { value: v, textContent: t, selected: v === (d.view ?? 'horizon') })))),
        muted(d.movieOf === 'own' ? `Plays your movie ${d.movie}.` : src && d.loading !== false ? 'The movie is made when you export. That takes under a minute.' : 'The game plays a 10 second movie of the planet here.'), group(button('Use my own movie…', guard(() => ownMovie(ed)), { ico: 'upload', title: 'WebM with VP8, 1920 x 1080' }), d.movieOf === 'own' && button('Original movie', () => put(ed, { movie: undefined, movieOf: undefined }, 'Original movie'), { ico: 'reset' }))]),
    ];
  },
};
