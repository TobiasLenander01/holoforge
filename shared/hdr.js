// Reads Radiance pictures (.hdr), made smaller on the way because skies are often 8192 pixels wide.
export function readHdr(bytes, most = 2048) {
  let at = 0; const line = () => { let s = ''; while (at < bytes.length && bytes[at] !== 10) s += String.fromCharCode(bytes[at++]); at++; return s; }, bad = (why) => { throw new Error(`The HDR picture could not be read: ${why}.`); };
  if (!line().startsWith('#?')) bad('it is not a Radiance file'); for (let l = line(); l !== ''; l = line()) { if (at >= bytes.length) bad('it is damaged'); if (/^FORMAT=/.test(l) && !/rgbe/.test(l)) bad('only the RGBE format works'); }
  const m = /^-Y (\d+) \+X (\d+)$/.exec(line()); if (!m) bad('its rows are stored in an unusual order');
  const h = +m[1], w = +m[2], step = Math.max(1, Math.ceil(w / most)), W = Math.floor(w / step), H = Math.floor(h / step), out = new Float32Array(W * H * 3), row = new Uint8Array(w * 4);
  for (let y = 0; y < h; y++) {
    if (w >= 8 && w < 32768 && bytes[at] === 2 && bytes[at + 1] === 2 && (bytes[at + 2] << 8 | bytes[at + 3]) === w) {
      at += 4; for (let c = 0; c < 4; c++) for (let x = 0; x < w;) { let n = bytes[at++]; if (n === undefined || n === 0) bad('it is damaged'); if (n > 128) { n -= 128; if (x + n > w) bad('it is damaged'); const v = bytes[at++]; while (n--) row[x++ * 4 + c] = v; } else { if (x + n > w) bad('it is damaged'); while (n--) row[x++ * 4 + c] = bytes[at++]; } }
    } else { if (at + w * 4 > bytes.length) bad('it is cut off'); row.set(bytes.subarray(at, at + w * 4)); at += w * 4; }
    const Y = Math.floor(y / step); if (Y >= H) continue;
    for (let x = 0; x < W * step; x++) { const i = x * 4, e = row[i + 3]; if (!e) continue; const f = 2 ** (e - 136) / (step * step), o = (Y * W + Math.floor(x / step)) * 3; for (let c = 0; c < 3; c++) out[o + c] += row[i + c] * f; }
  }
  return { width: W, height: H, fullWidth: w, fullHeight: h, data: out };
}
// 0..255 pixels for the screen; what is much brighter than the rest becomes white.
export function hdrToPixels({ width, height, data }) {
  const light = []; for (let i = 0; i < data.length; i += 3 * Math.max(1, Math.floor(data.length / 60000))) light.push(data[i] * 0.2126 + data[i + 1] * 0.7152 + data[i + 2] * 0.0722); light.sort((a, b) => a - b);
  const k = 0.22 / Math.max(1e-6, light[light.length >> 1]), px = new Uint8ClampedArray(width * height * 4); for (let i = 0, o = 0; i < data.length; i += 3, o += 4) { for (let c = 0; c < 3; c++) { const v = Math.min(1, data[i + c] * k); px[o + c] = 255 * (v <= 0.0031308 ? v * 12.92 : 1.055 * v ** (1 / 2.4) - 0.055); } px[o + 3] = 255; } return px;
}
