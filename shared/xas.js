// Decodes the game's music (raw sound chunks, EA XAS) to PCM or WAV. Works in the browser and in Node.

const C1 = [0, 240, 460, 392], C2 = [0, 0, -208, -220];

// Finds the sound blocks. offset: where the sound starts in the chunk (tracks with "offset" in the scene).
export function parseXas(bytes, offset = 0) {
  const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength), blocks = [], segments = [];
  let p = offset, channels = 0, rate = 0, at = 0, open = false;
  while (p + 4 <= bytes.length) {
    const type = bytes[p], size = view.getUint32(p) & 0xffffff;
    if (type === 0x48 && size >= 12) {
      const ch = (bytes[p + 5] >> 2) + 1, hz = view.getUint32(p + 4) & 0x3ffff;
      if (bytes[p + 4] !== 0x14 || (channels && (ch !== channels || hz !== rate))) throw new Error('This sound format cannot be played here.');
      channels = ch; rate = hz; open = true; segments.push({ start: at, samples: 0 }); p += size;
    } else if (type === 0x44 && open) {
      const samples = view.getUint32(p + 4), frames = Math.ceil(samples / 128);
      if (size !== 8 + frames * 76 * channels || p + size > bytes.length) throw new Error('This sound file is damaged.');
      blocks.push({ at: p + 8, samples, first: at }); at += samples; segments[segments.length - 1].samples += samples; p += size;
    } else if (type === 0x45) { open = false; p += Math.max(4, size); }
    else if (type === 0 && !open) p++;
    else throw new Error('This sound format cannot be played here.');
  }
  if (!blocks.length) throw new Error('This sound file is empty.');
  return { channels, rate, samples: at, seconds: at / rate, segments, blocks };
}

function decodeFrame(d, o, out) {
  for (let k = 0, at = 0; k < 4; k++, at += 32) {
    const h = o + k * 4, c1 = C1[d[h] & 3], c2 = C2[d[h] & 3], shift = 20 - (d[h + 2] & 15);
    let b = (d[h] & 0xf0 | d[h + 1] << 8) << 16 >> 16, a = (d[h + 2] & 0xf0 | d[h + 3] << 8) << 16 >> 16;
    out[at] = b; out[at + 1] = a;
    for (let i = 2; i < 32; i++) {
      const x = d[o + 16 + k + (i - 2 >> 1) * 4], q = (i & 1 ? x << 28 : x << 24) >> 28;
      let v = a * c1 + b * c2 + q * 2 ** shift + 128 >> 8; v = v > 32767 ? 32767 : v < -32768 ? -32768 : v;
      out[at + i] = v; b = a; a = v;
    }
  }
}

// All channels, interleaved. maxSeconds: only the first part (quicker for a preview).
export function decodeXas(bytes, { offset = 0, maxSeconds = Infinity } = {}) {
  const info = parseXas(bytes, offset), { channels, rate } = info, total = Math.min(info.samples, Math.floor(maxSeconds * rate));
  const pcm = new Int16Array(total * channels), frame = new Int16Array(128);
  for (const b of info.blocks) {
    if (b.first >= total) break;
    for (let f = 0; f * 128 < b.samples; f++) for (let c = 0; c < channels; c++) {
      const start = b.first + f * 128, n = Math.min(128, b.samples - f * 128, total - start); if (n <= 0) break;
      decodeFrame(bytes, b.at + (f * channels + c) * 76, frame); for (let i = 0; i < n; i++) pcm[(start + i) * channels + c] = frame[i];
    }
  }
  return { pcm, channels, rate, samples: total, segments: info.segments };
}

// The game stores calm-to-tense versions as extra stereo pairs in one file (6 channels). For listening they are mixed to stereo.
export function toStereo({ pcm, channels, rate, samples }) {
  if (channels === 2) return { pcm, channels, rate, samples };
  const pairs = Math.max(1, channels >> 1), out = new Int16Array(samples * 2);
  for (let i = 0; i < samples; i++) for (let c = 0; c < 2; c++) { let v = 0; for (let k = 0; k < pairs; k++) v += pcm[i * channels + (channels === 1 ? 0 : k * 2 + c)]; out[i * 2 + c] = v / pairs; }
  return { pcm: out, channels: 2, rate, samples };
}

export function wavFile({ pcm, channels, rate }) {
  const out = new Uint8Array(44 + pcm.length * 2), v = new DataView(out.buffer), text = (o, s) => { for (let i = 0; i < 4; i++) out[o + i] = s.charCodeAt(i); };
  text(0, 'RIFF'); v.setUint32(4, 36 + pcm.length * 2, true); text(8, 'WAVE'); text(12, 'fmt '); v.setUint32(16, 16, true); v.setUint16(20, 1, true); v.setUint16(22, channels, true);
  v.setUint32(24, rate, true); v.setUint32(28, rate * channels * 2, true); v.setUint16(32, channels * 2, true); v.setUint16(34, 16, true); text(36, 'data'); v.setUint32(40, pcm.length * 2, true);
  out.set(new Uint8Array(pcm.buffer, pcm.byteOffset, pcm.length * 2), 44); return out;
}

// One track (one or more raw chunks, in order) -> a WAV file as bytes.
export function xasToWav(chunks, options = {}) {
  const list = Array.isArray(chunks) ? chunks : [chunks], parts = []; let left = options.maxSeconds ?? Infinity;
  for (const c of list) { if (left <= 0) break; const p = toStereo(decodeXas(c, { offset: options.offset ?? 0, maxSeconds: left })); parts.push(p); left -= p.samples / p.rate; }
  if (parts.length === 1) return wavFile(parts[0]);
  const pcm = new Int16Array(parts.reduce((n, p) => n + p.pcm.length, 0)); let at = 0; for (const p of parts) { pcm.set(p.pcm, at); at += p.pcm.length; }
  return wavFile({ pcm, channels: 2, rate: parts[0].rate });
}
