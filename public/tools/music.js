// Every track that can play on the map: listen, change, silence, or fill them all with one song.
import { el, button, section, slider, check, muted, group, pickFile, toast, guard, clock } from '../ui.js';
import { fillAll, silenceAll, migrateOldMusic, modSize, otherMaps } from '/shared/music.js';
import { xasToWav } from '/shared/xas.js';

const audio = new Audio(), heard = new Map(), ACCEPT = '.mp3,.wav,.flac,.m4a';
let playing = null, open = null, until = 0, again = null;
audio.onended = () => stop(); audio.ontimeupdate = () => { if (until && audio.currentTime >= until) stop(); };
function stop() { audio.pause(); playing = null; until = 0; again?.(); }

const data = (ed) => ed.get('music') ?? { tracks: {} };
const changed = (edits) => Object.keys(edits.tracks ?? {}).length;
function put(ed, next, label, opts) { const empty = !Object.keys(next.tracks).length; ed.set('music', empty ? undefined : next, label, opts); }
const setTrack = (ed, t, edit, label, opts) => { const d = data(ed), tracks = { ...d.tracks }; if (edit) tracks[t.id] = edit; else delete tracks[t.id]; put(ed, { ...d, tracks }, label, opts); };
const lengthOf = (url) => new Promise((resolve, reject) => { const a = new Audio(); a.preload = 'metadata'; a.onloadedmetadata = () => resolve(a.duration); a.onerror = () => reject(new Error('This music file can\'t be read. Use an MP3, WAV, FLAC or M4A file.')); a.src = url; });
async function choose(ed) {
  const f = await pickFile(ACCEPT); if (!f) return null; if (!/\.(mp3|wav|flac|m4a)$/i.test(f.name)) throw new Error('Use an MP3, WAV, FLAC or M4A file.');
  const url = URL.createObjectURL(f); let seconds; try { seconds = await lengthOf(url); } finally { URL.revokeObjectURL(url); } if (seconds < 5) throw new Error('This file is too short. Music needs to be at least 5 seconds long.'); toast('Adding music…'); return { file: await ed.upload(f, f.name), seconds };
}
const withSong = (d, s) => ({ ...d, songs: { ...d.songs, [s.file]: s.seconds } });
function fill(ed, how) {
  const d = data(ed), all = fillAll(ed.scene('music'), how.file, d.songs?.[how.file] ?? how.seconds ?? 0, { mode: how.mode, volume: how.volume, cues: how.cues, heroes: how.cues, modes: how.modes == null ? null : [how.modes] });
  put(ed, { ...withSong(d, { file: how.file, seconds: how.seconds }), fill: how, tracks: all.tracks }, 'One song for everything');
}

async function play(ed, t) {
  if (playing === t.id) return stop(); stop(); const e = data(ed).tracks[t.id]; let url, start = 0, volume = 1;
  const own = e?.same ? data(ed).tracks[e.same] : e;
  if (own?.file) { url = ed.fileUrl(own.file); start = own.start ?? 0; volume = own.volume ?? 1; }
  else {
    if (!heard.has(t.id)) {
      const get = (c) => fetch(`/api/extra/music/${c}.xas`).then((r) => (r.ok ? r.arrayBuffer() : null)); let parts = await Promise.all(t.chunks.map(get));
      if (parts.some((p) => !p)) { toast(`Getting "${t.name}" from the game…`); await ed.extra('music', t.chunks); parts = await Promise.all(t.chunks.map(get)); }
      if (parts.some((p) => !p)) throw new Error('This track could not be read from the game.');
      if (heard.size > 24) { const [k, u] = heard.entries().next().value; URL.revokeObjectURL(u); heard.delete(k); }
      heard.set(t.id, URL.createObjectURL(new Blob([xasToWav(parts.map((p) => new Uint8Array(p)), { offset: t.offset ?? 0, maxSeconds: 300 })], { type: 'audio/wav' })));
    }
    url = heard.get(t.id);
  }
  audio.src = url; audio.volume = Math.min(1, volume * 0.6); await new Promise((r, x) => { audio.onloadedmetadata = r; audio.onerror = () => x(new Error('This track can\'t be played.')); }); audio.currentTime = Math.min(start, Math.max(0, audio.duration - 1));
  until = own?.file && !own.long ? start + t.seconds : 0; playing = t.id; await audio.play(); again?.();
}

function row(ed, t) {
  const d = data(ed), e = d.tracks[t.id], scene = ed.scene('music'), status = !e ? clock(t.seconds) : e.silent ? 'Silent' : e.same ? 'Same song as another track' : `${e.file}${e.long ? ', whole song' : ''}`;
  const line = el('div', { className: 'track' },
    button(playing === t.id ? 'Stop' : 'Listen', guard(() => (e?.silent ? toast('This track is silent now.') : play(ed, t))), { ico: playing === t.id ? 'stop' : 'play', only: true, cls: playing === t.id ? 'on' : '' }),
    el('div', { title: 'Click for more', onclick: () => { open = open === t.id ? null : t.id; ed.drawPanel(true); }, style: { cursor: 'pointer' } }, el('b', { textContent: t.name }), el('small', { textContent: status, className: e ? 'new' : '' })),
    el('span', { className: 'row' }, button('Choose another song', guard(async () => { const s = await choose(ed); if (!s) return; const now = data(ed); put(ed, { ...withSong(now, s), tracks: { ...now.tracks, [t.id]: { file: s.file, start: 0, volume: 1 } } }, 'Change track'); open = t.id; ed.drawPanel(true); }), { ico: 'upload', only: true }),
      e?.silent || e ? button('Use the original again', () => { stop(); setTrack(ed, t, null, 'Original track'); }, { ico: 'reset', only: true }) : button('Silence', () => { stop(); setTrack(ed, t, { silent: true }, 'Silence track'); }, { ico: 'mute', only: true })));
  if (open === t.id) {
    const others = otherMaps(scene, t, ed.S.scene.level), songs = d.songs ?? {}, long = Math.max(0, (songs[e?.file] ?? 0) - 1), key = `track${t.id}`, live = (v) => setTrack(ed, t, { ...data(ed).tracks[t.id], ...v }, 'Track settings', { merge: key, redraw: false });
    line.append(el('div', { className: 'more' }, muted([`Plays for ${clock(t.seconds)}`, t.loop && 'then repeats', t.modes && `only in ${t.modes.map((m) => scene.modes[m]).join(' and ')}`].filter(Boolean).join(', ') + (others.length ? `. Also heard on ${others.length} other map${others.length > 1 ? 's' : ''} while the mod is on.` : '.')),
      e?.file && [slider('Start in the song', e.start ?? 0, { max: Math.max(1, long), step: 0.5, show: (v) => clock(v), onInput: (v) => live({ start: v }), onDone: () => ed.seal() }), slider('Loudness', e.volume ?? 1, { max: 2, step: 0.05, show: (v) => `${Math.round(v * 100)}%`, reset: 1, onInput: (v) => { live({ volume: v }); if (playing === t.id) audio.volume = Math.min(1, v * 0.6); }, onDone: () => ed.seal() }),
        t.long && check('Play the whole song (not tested in the game yet)', Boolean(e.long), (on) => { const next = { ...e }; if (on) next.long = true; else delete next.long; setTrack(ed, t, next, 'Track length'); })],
      !e && button('Silence this track', () => setTrack(ed, t, { silent: true }, 'Silence track'), { ico: 'mute' })));
  }
  return line;
}

export default {
  key: 'music', label: 'Music', ico: 'music', available: (ed) => Boolean(ed.scene('music')),
  // A project from the first version had one song for the whole map.
  async opened(ed) {
    stop(); open = null; for (const u of heard.values()) URL.revokeObjectURL(u); heard.clear(); const p = ed.S.project, scene = ed.scene('music'); if (!p.oldMusic || !scene) return;
    const { file, volume } = p.oldMusic, seconds = await lengthOf(ed.fileUrl(file)).catch(() => 0); p.features.music = { songs: { [file]: seconds }, fill: { file, seconds, mode: seconds ? 'continue' : 'restart', volume, cues: 'silent', modes: null }, ...migrateOldMusic(scene, p.oldMusic, seconds) }; p.oldMusic = null; ed.S.dirty = true;
  },
  closed: stop, leave: stop,
  draw(ed) {
    again = () => { if (ed.S.tool === 'music' && ed.S.project) ed.drawPanel(true); };
    const s = ed.scene('music'), d = data(ed), n = changed(d), how = d.fill, size = modSize(s, d, d.songs ?? {});
    const pick = (label, value, options, onchange) => el('label', { className: 'pick' }, el('span', { textContent: label }), el('select', { onchange: (e) => onchange(e.target.value) }, options.map(([v, t]) => el('option', { value: v, textContent: t, selected: String(v) === String(value) }))));
    const refill = (v) => fill(ed, { ...how, ...v });
    return [el('header', {}, el('h2', { textContent: 'Music' }), muted(n ? `${n} of ${s.tracks.length} tracks changed. Adds about ${size} MB to the mod.` : `${s.tracks.length} tracks can play on this map. The game picks from them during a match.`)),
      section('One song for everything', 'music', [how ? el('p', { className: 'strong', textContent: how.file }) : muted('Your song plays in place of all background music.'),
        group(button(how ? 'Another song…' : 'Choose a song…', guard(async () => { const f = await choose(ed); if (f) fill(ed, { mode: 'continue', volume: 1, cues: 'silent', modes: null, ...how, ...f }); }), { ico: 'upload', cls: how ? '' : 'primary' }), button('Silence all', () => { stop(); put(ed, { ...d, fill: undefined, ...silenceAll(s) }, 'Silence all music'); }, { ico: 'mute' }), n > 0 && button('Original music', () => { stop(); ed.set('music', undefined, 'Original music'); }, { ico: 'reset' })),
        how && [pick('When the next track starts', how.mode, [['continue', 'Continue through the song'], ['restart', 'Start the song from the beginning']], (v) => refill({ mode: v })), pick('Short cues and hero themes', how.cues, [['silent', 'Silent'], ['keep', 'Keep the game\'s own']], (v) => refill({ cues: v })),
          s.modes.length > 1 && pick('Use it in', how.modes ?? '', [['', 'Every mode'], ...s.modes.map((m, i) => [i, `${m} only`])], (v) => refill({ modes: v === '' ? null : +v })), slider('Loudness', how.volume, { max: 2, step: 0.05, show: (v) => `${Math.round(v * 100)}%`, reset: 1, onDone: (v) => refill({ volume: v }) })]]),
      ...s.groups.map((g) => { const list = s.tracks.filter((t) => t.group === g.id), k = list.filter((t) => d.tracks[t.id]).length; return section(g.name, 'layers', [muted(g.info), list.length > 1 && group(button('Change all…', guard(async () => { const f = await choose(ed); if (!f) return; const now = data(ed); put(ed, { ...withSong(now, f), tracks: { ...now.tracks, ...Object.fromEntries(list.map((t) => [t.id, { file: f.file, start: 0, volume: 1 }])) } }, `Change ${g.name}`); }), { ico: 'upload' }), button('Silence', () => put(ed, { ...d, tracks: { ...d.tracks, ...silenceAll(s, [g.id]).tracks } }, `Silence ${g.name}`), { ico: 'mute' }), k > 0 && button('Original', () => { const tracks = { ...d.tracks }; for (const t of list) delete tracks[t.id]; put(ed, { ...d, tracks }, `Original ${g.name}`); }, { ico: 'reset' })), el('div', {}, list.map((t) => row(ed, t)))], { open: false, note: k ? `${k} of ${list.length} changed` : `${list.length}` }); }),
    ];
  },
};
