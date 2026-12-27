// Length of a music file in seconds, read from its headers. No decoding, so it also works without a browser. null: unknown.
export function audioSeconds(b) {
  const v = new DataView(b.buffer, b.byteOffset, b.byteLength), tag = (at, n = 4) => String.fromCharCode(...b.subarray(at, at + n));
  if (tag(0) === 'RIFF') { let rate = 0; for (let at = 12; at + 8 <= b.length;) { const id = tag(at), size = v.getUint32(at + 4, true); if (id === 'fmt ') rate = v.getUint32(at + 16, true); if (id === 'data') return rate ? Math.min(size, b.length - at - 8) / rate : null; at += 8 + size + (size & 1); } return null; }
  if (tag(0) === 'fLaC') { const rate = v.getUint32(18) >>> 12, samples = (v.getUint8(21) & 15) * 2 ** 32 + v.getUint32(22); return rate ? samples / rate : null; }
  if (tag(4) === 'ftyp') { const find = (from, to, path) => { for (let at = from; at + 8 <= to;) { let size = v.getUint32(at); const id = tag(at + 4); if (size === 1) size = Number(v.getBigUint64(at + 8)); if (size < 8) return null; if (id === path[0]) return path.length > 1 ? find(at + 8, at + size, path.slice(1)) : at + 8; at += size; } return null; }, at = find(0, b.length, ['moov', 'mvhd']); if (at === null) return null; return v.getUint8(at) ? Number(v.getBigUint64(at + 24)) / v.getUint32(at + 20) : v.getUint32(at + 16) / v.getUint32(at + 12); }
  // MP3: adds up the frames.
  let at = tag(0, 3) === 'ID3' ? 10 + (b[6] << 21 | b[7] << 14 | b[8] << 7 | b[9]) : 0, seconds = 0, frames = 0; const V1 = [0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320], V2 = [0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160];
  while (at + 4 <= b.length) {
    const h = v.getUint32(at), version = h >>> 19 & 3, layer = h >>> 17 & 3, bits = h >>> 12 & 15, r = h >>> 10 & 3; if (h >>> 21 !== 2047 || version === 1 || layer !== 1 || !bits || bits === 15 || r === 3) { at++; if (!frames && at > 200000) return null; continue; }
    const rate = [44100, 48000, 32000][r] / (version === 3 ? 1 : version === 2 ? 2 : 4), samples = version === 3 ? 1152 : 576; seconds += samples / rate; frames++; at += Math.floor(samples / 8 * (version === 3 ? V1 : V2)[bits] * 1000 / rate) + (h >>> 9 & 1);
  }
  return frames > 2 ? seconds : null;
}
