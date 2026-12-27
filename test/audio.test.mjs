// node --test   (no game files needed)
import test from 'node:test'; import assert from 'node:assert/strict';
import { fillAll, silenceAll, migrateOldMusic, modSize, checkMusic, otherMaps } from '../shared/music.js';
import { decodeXas, parseXas, xasToWav } from '../shared/xas.js';
import { parseWebM, writeWebM, checkMovie } from '../shared/webm.js';
import { paintPortrait, findDisc, kindOf, DISC } from '../shared/planetvideo.js';

const T = (id, group, seconds, more = {}) => ({ id, name: id, group, seconds, chunks: [id], shared: false, maps: 0, kb: 100, ...more });
const section = { modes: ['A', 'B'], maps: ['x/Map1', 'x/Map2'], shares: [[0], [0, 1]], groups: ['start', 'action', 'high', 'loading', 'cues', 'hero', 'world', 'menu'].map(id => ({ id, name: id })), tracks: [T('s', 'start', 60), T('a', 'action', 50, { modes: [0] }), T('h1', 'high', 90, { long: true, pool: 0 }), T('h2', 'high', 80, { long: true, pool: 0 }), T('l', 'loading', 40, { shared: true, maps: 1 }), T('c', 'cues', 5), T('v', 'hero', 6), T('w', 'world', 30), T('m', 'menu', 900)] };

test('one song goes on from track to track', () => {
  const { tracks } = fillAll(section, 'song.mp3', 100); assert.deepEqual(Object.fromEntries(Object.entries(tracks).filter(([, e]) => e.file).map(([k, e]) => [k, e.start])), { s: 0, a: 60, h1: 10, h2: 0, l: 80 });
  assert.deepEqual(tracks.c, { silent: true }); assert.deepEqual(tracks.v, { silent: true }); assert.equal(tracks.w, undefined); assert.equal(tracks.m, undefined); assert.deepEqual(checkMusic(section, { tracks }), []);
});
test('or always starts at the beginning', () => { const { tracks } = fillAll(section, 'song.mp3', 100, { mode: 'restart', cues: 'keep', heroes: 'fill', loading: false, volume: 0.5 }); assert.ok(['s', 'a', 'h1', 'h2', 'v'].every(k => tracks[k].start === 0 && tracks[k].volume === 0.5)); assert.equal(tracks.c, undefined); assert.equal(tracks.l, undefined); });
test('one full copy for all background tracks', () => { const e = fillAll(section, 'song.mp3', 200, { share: true }); assert.equal(e.tracks.h1.long, true); assert.deepEqual(e.tracks.h2, { same: 'h1' }); assert.deepEqual(checkMusic(section, e), []); delete e.tracks.h1; assert.equal(checkMusic(section, e).length, 1); });
test('only some game modes', () => assert.equal(fillAll(section, 'f', 10, { modes: [1] }).tracks.a, undefined));
test('silence, old projects, size, other maps', () => {
  assert.deepEqual(Object.keys(silenceAll(section, ['high']).tracks), ['h1', 'h2']); assert.equal(migrateOldMusic(section, null), null); assert.equal(migrateOldMusic(section, { file: 'old.mp3', volume: 0.7 }).tracks.h2.volume, 0.7); assert.equal(migrateOldMusic(section, { file: 'old.mp3' }).tracks.h2.start, 0);
  assert.ok(modSize(section, { tracks: { h1: { file: 'f', long: true } } }, { f: 690 }) > 30); assert.deepEqual(otherMaps(section, section.tracks[4], 'x/map1'), ['x/Map2']);
});

// One silent block of game sound: 48 00000C header, 44 data, 45 end.
const xas = (channels, samples) => { const frames = Math.ceil(samples / 128), body = 8 + frames * 76 * channels, b = new Uint8Array(12 + body + 4), v = new DataView(b.buffer); v.setUint32(0, 0x4800000C); v.setUint8(4, 0x14); v.setUint8(5, channels - 1 << 2); v.setUint16(6, 48000); v.setUint32(8, 0x40000000 | samples); v.setUint32(12, 0x44000000 | body); v.setUint32(16, samples); v.setUint32(12 + body, 0x45000004); return b; };
test('game sound to WAV', () => { const b = xas(2, 256), p = parseXas(b); assert.equal(p.channels, 2); assert.equal(p.rate, 48000); assert.equal(decodeXas(b).pcm.length, 512); const w = xasToWav(b); assert.equal(String.fromCharCode(...w.slice(0, 4), ...w.slice(8, 12)), 'RIFFWAVE'); assert.equal(w.length, 44 + 1024); });

const movie = (w = 1920, h = 1080, n = 301) => writeWebM({ width: w, height: h, frames: Array.from({ length: n }, (_, i) => ({ time: i * 1000 / 30, key: i % 128 === 0, data: new Uint8Array(20 + i).fill(i) })) });
test('movie writing and reading', () => {
  const b = movie(), m = parseWebM(b); assert.equal(m.codec, 'V_VP8'); assert.equal(m.frames.length, 301); assert.equal(m.seconds, 10.033); assert.equal(m.fps, 30); assert.deepEqual(m.order, ['SeekHead', 'Info', 'Tracks', 'Cluster', 'Cluster', 'Cluster', 'Cues']); assert.ok(m.frames.every((f, i) => f.size === 20 + i && b[f.at] === (i & 255) && f.key === (i % 128 === 0) && Math.abs(f.time - i * 1000 / 30) <= 0.5));
  assert.equal(checkMovie(b), null); assert.match(checkMovie(movie(1280, 720)), /1920 by 1080/); assert.match(checkMovie(b.slice(0, 2000)), /length|damaged/); assert.match(checkMovie(new Uint8Array(50)), /not a WebM/);
});

const map = (w, h, f) => { const data = new Uint8ClampedArray(w * h * 4); for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) data.set(f(x / w, y / h), (y * w + x) * 4); return { data, width: w, height: h }; };
test('portrait from a map', () => {
  assert.equal(kindOf(2048, 1024), 'map'); assert.equal(kindOf(900, 900), 'picture'); const p = paintPortrait(map(256, 128, (u, v) => [u > 0.5 ? 255 : 0, v < 0.5 ? 255 : 0, 0, 255]), { size: 128, shade: 0 }), at = (x, y) => [...p.data.slice((Math.round(y * 128) * 128 + Math.round(x * 128)) * 4).slice(0, 4)];
  assert.deepEqual(at(0.7, 0.3).slice(0, 2), [255, 255]); assert.deepEqual(at(0.3, 0.3).slice(0, 2), [0, 255]); assert.deepEqual(at(0.7, 0.7).slice(0, 2), [255, 0]); assert.deepEqual(at(0.01, 0.01), [0, 0, 0, 255]);
  const north = paintPortrait(map(256, 128, (u, v) => v < 0.1 ? [255, 255, 255, 255] : [0, 0, 0, 255]), { size: 128, shade: 0, tilt: 60 }); assert.ok(north.data[(35 * 128 + 64) * 4] > 200);
  assert.equal(paintPortrait(map(64, 32, () => [9, 9, 9, 255]), { size: 64, cut: true }).data[3], 0);
});
test('finds a planet in a picture, also with a dark side', () => {
  for (const clear of [0, 255]) { const p = map(400, 300, (u, v) => { const x = (u * 400 - 180) / 110, y = (v * 300 - 140) / 110; return x * x + y * y < 1 ? [200 * Math.max(clear ? 0 : 0.3, Math.min(1, 0.6 - x)), 90 * Math.max(0, 0.7 - x), 40, 255] : [0, 0, 0, clear]; }), d = findDisc(p); assert.ok(d.sure && Math.abs(d.x * 400 - 180) < 3 && Math.abs(d.y * 300 - 140) < 3 && Math.abs(d.r * 400 - 110) < 3, JSON.stringify(d)); }
  assert.equal(findDisc(map(50, 50, () => [80, 80, 80, 255])).sure, false); assert.ok(DISC.r < 0.5);
});

test('a project with one song from the first version turns into a track list', () => {
  const section = { modes: ['Supremacy'], maps: ['A'], shares: [[0]], groups: [{ id: 'high' }, { id: 'cues' }, { id: 'menu' }], tracks: [
    { id: 'a', group: 'high', seconds: 60, kb: 1000, maps: 0 }, { id: 'b', group: 'high', seconds: 60, kb: 1000, maps: 0 }, { id: 'c', group: 'cues', seconds: 5, kb: 90, maps: 0 }, { id: 'd', group: 'menu', seconds: 900, kb: 9000, maps: 0 }] };
  const { tracks } = migrateOldMusic(section, { file: 'song.mp3', volume: 0.8 }, 100);
  assert.deepEqual(tracks, { a: { file: 'song.mp3', start: 0, volume: 0.8 }, b: { file: 'song.mp3', start: 60, volume: 0.8 }, c: { silent: true } });
});
