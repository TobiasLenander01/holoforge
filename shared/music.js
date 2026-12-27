// Helpers for the music editor. "section" is scene.features.music, "edits" is { tracks: { [id]: edit } }.

const MAIN = ['start', 'action', 'high', 'medium', 'tension', 'progress', 'phase', 'end', 'loading'];
const BYTES = 3.27 * 1024 * 1024; // of one minute of stereo sound in a mod
const round = v => Math.round(v * 100) / 100;

// One song for everything. songSeconds: its length.
//  mode 'continue': each track carries on where the one before it stopped (the round starts with the start of the song).
//  mode 'restart':  every track starts at the beginning of the song.
//  cues / heroes:   'silent' (they would clash with the song), 'keep' or 'fill'.
//  loading:         also the loading screen.     modes: only tracks of these game modes (numbers in section.modes).
//  share:           all background tracks play one full-length copy of the song. Small mod, but not proven in the game yet.
export function fillAll(section, file, songSeconds, { mode = 'continue', volume = 1, start = 0, cues = 'silent', heroes = 'silent', loading = true, modes = null, share = false } = {}) {
  const tracks = {}, first = {}; let at = start;
  const wanted = t => !modes || !t.modes || t.modes.some(m => modes.includes(m));
  const fill = t => {
    if (share && t.pool !== undefined) {
      if (first[t.pool]) { tracks[t.id] = { same: first[t.pool] }; return; }
      first[t.pool] = t.id; tracks[t.id] = { file, start: 0, volume, long: true }; return;
    }
    tracks[t.id] = { file, start: round(mode === 'continue' && songSeconds > 0 ? at % songSeconds : start), volume }; at += t.seconds;
  };
  const groups = section.groups.map(g => g.id).sort((a, b) => MAIN.indexOf(a) - MAIN.indexOf(b));
  for (const g of groups) for (const t of section.tracks) {
    if (t.group !== g || !wanted(t)) continue;
    const short = g === 'cues' ? cues : g === 'hero' ? heroes : null;
    if (short) { if (short === 'silent') tracks[t.id] = { silent: true }; else if (short === 'fill') fill(t); }
    else if (g === 'loading' ? loading : MAIN.includes(g)) fill(t);
  }
  return { tracks };
}

export function silenceAll(section, groups = null) {
  const tracks = {}; for (const t of section.tracks) if (groups ? groups.includes(t.group) : t.group !== 'menu' && t.group !== 'world') tracks[t.id] = { silent: true };
  return { tracks };
}

// Projects from before had one song for the map: { file, volume }. songSeconds may be unknown (0): then tracks start at the beginning.
export function migrateOldMusic(section, old, songSeconds = 0) {
  if (!old?.file || !section) return null;
  return fillAll(section, old.file, songSeconds, { mode: songSeconds > 0 ? 'continue' : 'restart', volume: old.volume ?? 1 });
}

// Rough size of the new music in the finished mod, in MB. songSeconds: { [file]: seconds }.
export function modSize(section, edits, songSeconds = {}) {
  let bytes = 0; for (const t of section.tracks) {
    const e = edits?.tracks?.[t.id]; if (!e || e.silent || e.same) continue;
    const longer = e.long && t.long ? Math.max(0, (songSeconds[e.file] ?? 0) - (e.start ?? 0) - t.seconds) : 0; bytes += t.kb * 1024 + longer / 60 * BYTES;
  }
  return Math.round(bytes / 1048576);
}

// Problems the exporter would refuse, as short sentences. Empty: fine.
export function checkMusic(section, edits) {
  const byId = new Map(section.tracks.map(t => [t.id, t])), out = [];
  for (const [id, e] of Object.entries(edits?.tracks ?? {})) {
    const t = byId.get(id); if (!t) { out.push('One changed track is not on this map.'); continue; }
    if (e.silent) continue;
    if (e.same) { const o = edits.tracks[e.same]; if (!o || o.silent || o.same || t.pool === undefined || byId.get(e.same)?.pool !== t.pool) out.push(`"${t.name}" cannot play the sound of another track.`); }
    else if (!e.file) out.push(`Choose a music file for "${t.name}".`);
  }
  return out;
}

// Other maps that also hear a change to this track.
export const otherMaps = (section, track, level) => section.shares[track.maps].map(i => section.maps[i]).filter(m => m.toLowerCase() !== level.toLowerCase());
