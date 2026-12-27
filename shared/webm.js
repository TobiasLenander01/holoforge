// Reading and writing WebM movies (one video track, no sound). No dependencies.

const ID = { EBML: 0x1A45DFA3, Segment: 0x18538067, SeekHead: 0x114D9B74, Seek: 0x4DBB, SeekID: 0x53AB, SeekPosition: 0x53AC, Info: 0x1549A966, Tracks: 0x1654AE6B, TrackEntry: 0xAE, Video: 0xE0, Cluster: 0x1F43B675, BlockGroup: 0xA0, Cues: 0x1C53BB6B, CuePoint: 0xBB, CueTrackPositions: 0xB7 };
const PARENTS = new Set([ID.EBML, ID.Segment, ID.Info, ID.Tracks, ID.TrackEntry, ID.Video, ID.Audio, ID.Cluster, ID.BlockGroup, ID.Cues, ID.CuePoint, ID.CueTrackPositions, ID.SeekHead, ID.Seek]);

const NEXT = [ID.Cluster, ID.Cues, ID.Info, ID.Tracks, ID.SeekHead, 0x1254C367];

// All elements as { id, at, size, children? }; at: where the contents start.
// A recording made live has clusters without a size; those end where the next one starts.
export function elements(b, from = 0, to = b.length, inOpenCluster = false) {
  const out = []; let p = from;
  while (p < to) {
    if (inOpenCluster && NEXT.some(id => b[p] === id >>> 24 && b[p + 1] === (id >>> 16 & 255) && b[p + 2] === (id >>> 8 & 255) && b[p + 3] === (id & 255))) break;
    const start = p, first = b[p]; let n = 1; while (n <= 4 && !(first & 0x100 >> n)) n++; if (n > 4 || p + n >= to) break;
    let id = 0; for (let i = 0; i < n; i++) id = id * 256 + b[p + i]; p += n;
    let m = 1; while (m <= 8 && !(b[p] & 0x100 >> m)) m++; if (m > 8) break; let size = b[p] & 0xFF >> m, open = size === 0xFF >> m; for (let i = 1; i < m; i++) { size = size * 256 + b[p + i]; open = open && b[p + i] === 255; } p += m;
    let end = open ? to : Math.min(to, p + size); const e = { id, start, at: p, size: end - p, open, cut: !open && p + size > to };
    if (PARENTS.has(id)) { e.children = elements(b, p, end, open && id === ID.Cluster); if (open && id === ID.Cluster) { const last = e.children[e.children.length - 1]; end = last ? last.at + last.size : p; e.size = end - p; } }
    out.push(e); p = end;
  }
  return out;
}

// What a movie holds: { type, codec, width, height, seconds, fps, frames: [{ time (ms), key, at, size }], tracks, alpha, sound }. Throws when it is not a WebM file.
export function parseWebM(b) {
  if (b.length < 32 || b[0] !== 0x1A || b[1] !== 0x45 || b[2] !== 0xDF || b[3] !== 0xA3) throw new Error('This is not a WebM movie.');
  const top = elements(b), segment = top.find(e => e.id === ID.Segment); if (!segment) throw new Error('This movie is damaged.');
  const kids = (e, id) => e?.children?.filter(c => c.id === id) ?? [], kid = (e, id) => kids(e, id)[0];
  const int = (e, or = 0) => { if (!e) return or; let v = 0; for (let i = 0; i < e.size; i++) v = v * 256 + b[e.at + i]; return v; };
  const text = e => e ? String.fromCharCode(...b.subarray(e.at, e.at + e.size)).replace(/\0+$/, '') : '';
  const real = e => { if (!e) return 0; const v = new DataView(b.buffer, b.byteOffset + e.at, e.size); return e.size === 4 ? v.getFloat32(0) : v.getFloat64(0); };
  const info = kid(segment, ID.Info), scale = int(kid(info, 0x2AD7B1), 1000000) / 1e6, tracks = kids(kid(segment, ID.Tracks), ID.TrackEntry), video = tracks.find(t => int(kid(t, 0x83)) === 1), v = kid(video, ID.Video), number = int(kid(video, 0xD7), 1), frames = [];
  if (!video) throw new Error('This movie has no picture.');
  const block = (e, time, simple) => { if ((b[e.at] & 0x7F) !== number) return; const rel = b[e.at + 1] << 24 >> 16 | b[e.at + 2]; frames.push({ time: (time + rel) * scale, key: simple ? (b[e.at + 3] & 0x80) !== 0 : true, at: e.at + 4, size: e.size - 4 }); };
  for (const c of kids(segment, ID.Cluster)) { const time = int(kid(c, 0xE7)); for (const e of c.children) if (e.id === 0xA3) block(e, time, true); else if (e.id === ID.BlockGroup) { const inner = kid(e, 0xA1); if (inner) { block(inner, time, true); frames[frames.length - 1].key = !kid(e, 0xFB); } } }
  const seconds = real(kid(info, 0x4489)) * scale / 1000, last = frames[frames.length - 1]?.time ?? 0;
  return { type: text(kid(top[0], 0x4282)), codec: text(kid(video, 0x86)), width: int(kid(v, 0xB0)), height: int(kid(v, 0xBA)), seconds: seconds || last / 1000, fps: frames.length > 1 ? Math.round((frames.length - 1) / last * 100000) / 100 : 0, frames, tracks: tracks.length, alpha: int(kid(v, 0x53C0)) === 1, sound: tracks.some(t => int(kid(t, 0x83)) === 2), app: text(kid(info, 0x5741)), muxer: text(kid(info, 0x4D80)), scale, order: segment.children.map(e => Object.keys(ID).find(k => ID[k] === e.id) ?? e.id.toString(16)), cut: segment.cut || segment.children.some(e => e.cut), live: segment.open || segment.children.some(e => e.open) };
}

// Writes a movie the way the game's own loading movies are built: a cluster per key frame, known sizes, length and an index at the end.
// frames: [{ data: Uint8Array, time: milliseconds, key: true/false }] in order, the first one a key frame.
export function writeWebM({ width, height, frames, fps = 30, codec = 'V_VP8', app = 'Holoforge' }) {
  if (!frames.length || !frames[0].key) throw new Error('The movie has no first picture.');
  const bytes = v => { const o = []; do { o.unshift(v % 256); v = Math.floor(v / 256); } while (v > 0); return o; }, hex = id => bytes(id), text = s => [...s].map(c => c.charCodeAt(0));
  const size = v => { let n = 1; while (v >= 2 ** (7 * n) - 1) n++; const o = []; for (let i = 0; i < n; i++) { o.unshift(v % 256); v = Math.floor(v / 256); } o[0] |= 0x80 >> n - 1; return o; };
  const el = (id, data) => { const h = [...hex(id), ...size(data.length)], o = new Uint8Array(h.length + data.length); o.set(h); o.set(data, h.length); return o; };
  const join = parts => { const o = new Uint8Array(parts.reduce((s, p) => s + p.length, 0)); let at = 0; for (const p of parts) { o.set(p, at); at += p.length; } return o; }, int = (id, v) => el(id, bytes(v)), real = (id, v) => { const b = new Uint8Array(8); new DataView(b.buffer).setFloat64(0, v); return el(id, b); };
  const head = el(ID.EBML, join([int(0x4286, 1), int(0x42F7, 1), int(0x42F2, 4), int(0x42F3, 8), el(0x4282, text('webm')), int(0x4287, 2), int(0x4285, 2)]));
  const length = frames[frames.length - 1].time + 1000 / fps, info = el(ID.Info, join([int(0x2AD7B1, 1000000), el(0x4D80, text(app)), el(0x5741, text(app)), real(0x4489, Math.round(length))]));
  const track = el(ID.Tracks, el(ID.TrackEntry, join([int(0xD7, 1), int(0x73C5, 1), int(0x9C, 0), el(0x22B59C, text('und')), el(0x86, text(codec)), int(0x83, 1), int(0x23E383, Math.round(1e9 / fps)), el(ID.Video, join([int(0xB0, width), int(0xBA, height)]))])));
  const clusters = [], cues = []; let parts = null, start = 0; const close = () => { if (parts) clusters.push({ start, data: el(ID.Cluster, join(parts)) }); };
  for (const f of frames) {
    const time = Math.round(f.time); if (!parts || f.key || time - start > 30000) { close(); start = time; parts = [int(0xE7, time)]; if (f.key) cues.push(clusters.length); }
    const rel = time - start, block = new Uint8Array(4 + f.data.length); block.set([0x81, rel >> 8, rel & 255, f.key ? 0x80 : 0]); block.set(f.data, 4); parts.push(el(0xA3, block));
  }
  close();
  // The list of positions has a fixed size: every position is written with 4 bytes.
  const four = (id, v) => el(id, [v >>> 24, v >>> 16 & 255, v >>> 8 & 255, v & 255]), seek = list => el(ID.SeekHead, join(list.map(([id, at]) => el(ID.Seek, join([el(ID.SeekID, hex(id)), four(ID.SeekPosition, at)])))));
  const seekSize = seek([[ID.Info, 0], [ID.Tracks, 0], [ID.Cues, 0]]).length; let at = seekSize + info.length + track.length; const places = clusters.map(c => { const p = at; at += c.data.length; return p; });
  const index = el(ID.Cues, join(cues.map(i => el(ID.CuePoint, join([int(0xB3, clusters[i].start), el(ID.CueTrackPositions, join([int(0xF7, 1), four(0xF1, places[i])]))]))))), list = seek([[ID.Info, seekSize], [ID.Tracks, seekSize + info.length], [ID.Cues, at]]);
  return join([head, el(ID.Segment, join([list, info, track, ...clusters.map(c => c.data), index]))]);
}

// Why the exporter would refuse a movie, or null.
export function checkMovie(bytes) {
  let m; try { m = parseWebM(bytes); } catch (e) { return e.message; }
  if (m.codec !== 'V_VP8') return 'The movie must be made with VP8.'; if (m.width !== 1920 || m.height !== 1080) return `The movie must be 1920 by 1080 pixels, this one is ${m.width} by ${m.height}.`;
  if (m.alpha) return 'The movie must not be transparent.'; if (m.cut || m.live || !m.order.includes('Cues') || !(m.seconds > 0)) return 'The movie has no length or no index. Let the editor make it.'; if (m.frames.length < 2 || !m.frames[0].key) return 'The movie is damaged.';
  if (m.fps < 10 || m.fps > 60) return 'The movie must have about 30 pictures a second.'; return m.seconds > 60 ? 'The movie must be at most 60 seconds long.' : null;
}
