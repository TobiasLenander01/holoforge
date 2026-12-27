// Turns a look of the light section plus the user's changes into plain numbers a simple shader can use.
// All colours are linear light, already multiplied by the camera's exposure: 1 is white on screen before tone mapping.

const clamp = (x, a, b) => Math.max(a, Math.min(b, x)), wrap = x => x - Math.floor(x);
const mul = (c, k) => c.map(x => x * k), luma = c => c[0] * 0.2126 + c[1] * 0.7152 + c[2] * 0.0722;

// Unit vector towards the sun in map space. turn 0 = +z, 90 = +x.
export function sunDirection(turn, height) {
  const a = turn * Math.PI / 180, h = height * Math.PI / 180;
  return [Math.sin(a) * Math.cos(h), Math.sin(h), Math.cos(a) * Math.cos(h)];
}

// The opposite: where the sun has to be to shine from a direction (for dragging the sun in the view).
export function sunAngles([x, y, z]) {
  const turn = Math.atan2(x, z) * 180 / Math.PI;
  return { turn: (turn + 360) % 360, height: Math.atan2(y, Math.hypot(x, z)) * 180 / Math.PI };
}

// Original values with the user's changes on top. The sky picture turns along with the sun, exactly as the exporter does it.
export function lookValues(look, edits = {}) {
  const v = { ...look.values, ...edits };
  if (edits.sunTurn != null && edits.skyTurn == null && look.values.skyTurn != null) v.skyTurn = wrap(look.values.skyTurn + (edits.sunTurn - look.values.sunTurn) / 360);
  return v;
}

// Shadow height: the game can draw shadows as if the sun stood lower or higher.
export function shadowDirection(turn, height, length = 1) {
  return sunDirection(turn, Math.atan(Math.tan(Math.min(89.9, height) * Math.PI / 180) / Math.max(0.05, length)) * 180 / Math.PI);
}

// picture: optional { level, top, horizon } of a sky the user added (see pictureColors); brightness as in the edit.
export function lightState(look, edits = {}, picture = null, brightness = 1) {
  const v = lookValues(look, edits), sky = look.sky, strength = v.skyStrength ?? 0;
  const own = sky ?? { level: 0.3, top: [0.2, 0.25, 0.3], horizon: [0.3, 0.3, 0.3] }, k = picture ? own.level / Math.max(1e-6, picture.level) * brightness : 1, shown = picture ?? own;
  const top = mul(shown.top, k * strength), horizon = mul(shown.horizon, k * strength), haze = picture || !sky?.haze ? horizon : mul(sky.haze, strength);
  const height = v.sunHeight ?? 45, dir = sunDirection(v.sunTurn ?? 0, height), sun = mul(v.sunColor ?? [1, 1, 1], (v.sunStrength ?? 0) / Math.PI);

  // Camera: adapts to a mid-grey map in this light, within the limits of the look.
  const seen = 0.25 * (luma(sun) * Math.max(0, dir[1]) + (luma(top) + luma(horizon)) / 2), wanted = Math.log2(Math.max(1e-6, seen) * 8);
  const ev = clamp(wanted, Math.min(v.eyeMin ?? -4, v.eyeMax ?? 18), Math.max(v.eyeMin ?? -4, v.eyeMax ?? 18)) - (v.exposure ?? 0), exposure = 1 / (1.2 * 2 ** ev);

  const tint = v.fogTint ?? [1, 1, 1, 0], glow = 0.3 * strength, fog = haze.map((c, i) => c * (1 - tint[3]) + tint[i] * glow * tint[3]);
  return {
    exposure, ev, sunDirection: dir, shadowDirection: shadowDirection(v.sunTurn ?? 0, height, v.sunShadowLength ?? 1),
    sunColor: mul(sun, exposure),                 // times surface colour and max(0, dot(normal, sunDirection))
    skyColor: mul(top.map((c, i) => (c + horizon[i]) / 2), exposure), // light from above, times surface colour
    groundColor: mul(horizon, exposure * 0.35 * (0.5 + 0.5 * (v.bounce ?? 1) / 1.5)), // light from below
    top: mul(top, exposure), horizon: mul(horizon, exposure),
    fog: v.fog === false || v.fogEnd == null ? null : { color: mul(fog, exposure), start: v.fogStart ?? 0, end: v.fogEnd, curve: fogCurve(look, v) },
    heightFog: v.fog === false || !v.heightFog ? null : { top: v.heightFogTop, depth: v.heightFogDepth, sight: v.heightFogSight },
    picture: sky ? { gain: strength * exposure * k, turn: v.skyTurn ?? 0, from: sky.from, to: sky.to } : null,
    grade: { brightness: v.brightness ?? [1, 1, 1], contrast: v.contrast ?? [1, 1, 1], saturation: v.saturation ?? [1, 1, 1], hue: v.hue ?? 0 },
    bloom: v.bloom ?? 0, vignette: v.vignette ? v.vignetteAmount ?? 0 : 0,
  };
}

// [a, b, c, d]: fog = a t^3 + b t^2 + c t + d, t = how far between start and end.
export function fogCurve(look, v) {
  const c = look.fogCurve ?? [0, 0, 1, 0], sum = c.reduce((a, b) => a + b, 0), want = v.fogAmount ?? sum;
  return sum > 0.02 ? c.map(x => x * want / sum) : [0, 0, want, 0];
}

// Share of the view hidden by fog at a distance; heights are those of the camera and of the point looked at.
export function fogAt(state, distance, eyeY = 0, pointY = eyeY) {
  let clear = 1;
  if (state.fog) { const { start, end, curve: [a, b, c, d] } = state.fog, t = clamp((distance - start) / Math.max(1e-3, end - start), 0, 1); if (distance > start) clear *= 1 - clamp(((a * t + b) * t + c) * t + d, 0, 1); }
  if (state.heightFog) { const { top, depth, sight } = state.heightFog, thick = y => clamp((top - y) / Math.max(1e-3, depth), 0, 1); clear *= Math.exp(-3 * distance / Math.max(1, sight) * (thick(eyeY) + thick(pointY)) / 2); }
  return 1 - clear;
}

// Simple film curve from exposed light to screen colour (sRGB, 0..1).
export const toScreen = c => c.map(x => { x = Math.max(0, x); x = clamp(x * (2.51 * x + 0.03) / (x * (2.43 * x + 0.59) + 0.14), 0, 1); return x <= 0.0031308 ? x * 12.92 : 1.055 * x ** (1 / 2.4) - 0.055; });

// ---- sky picture ----

// Where a direction is in the picture: u from left, v from the top, both 0..1. Below the picture's lower edge v stays at 1.
export function skyUv([x, y, z], picture) {
  const up = Math.asin(clamp(y / Math.hypot(x, y, z), -1, 1)) / (Math.PI / 2);
  return [wrap(picture.turn - Math.atan2(x, z) / (2 * Math.PI)), clamp((picture.to - up) / (picture.to - picture.from), 0, 1)];
}

// The small sky-N.jpg pictures are squeezed to fit a JPG. This gives the light back from a 0..1 channel.
export const skyLight = (channel, level) => { const s = channel ** 2.2; return s / (1 - 0.45 * s) * level / 0.45; };

// Main colours of a picture the user added. rgba: 0..255 pixels (from a canvas, 512 wide is plenty).
// Pictures three times as wide as high (or more) hold only the sky above the horizon; others are full 360 x 180 pictures.
export function pictureColors(rgba, w, h) {
  const linear = c => (c /= 255) <= 0.04045 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4, upper = w >= h * 3, end = upper ? h : h >> 1, light = [];
  const row = (from, to) => { const s = [0, 0, 0]; let n = 0; for (let y = Math.floor(from * end); y < Math.max(Math.floor(from * end) + 1, to * end); y++) for (let x = 0; x < w; x++, n++) for (let c = 0; c < 3; c++) s[c] += linear(rgba[(y * w + x) * 4 + c]); return mul(s, 1 / n); };
  let best = -1, bx = 0, by = 0; const r = Math.max(1, Math.round(w / 200));
  for (let y = 0; y < end; y++) for (let x = 0; x < w; x++) { const i = (y * w + x) * 4; light.push(luma([linear(rgba[i]), linear(rgba[i + 1]), linear(rgba[i + 2])])); }
  for (let y = 0; y < end; y++) for (let x = 0; x < w; x++) { if (light[y * w + x] < best) continue; let s = 0; for (let j = -r; j <= r; j++) for (let i = -r; i <= r; i++) s += light[clamp(y + j, 0, end - 1) * w + (x + i + w) % w]; s /= (2 * r + 1) ** 2; if (s > best) { best = s; bx = x; by = y; } }
  const sorted = [...light].sort((a, b) => a - b), cap = 4 * sorted[sorted.length >> 1] + 1e-6, level = light.reduce((a, b) => a + Math.min(b, cap), 0) / light.length;
  // The middle of the bright spot, so a wide sun is hit in its centre.
  let sx = 0, sy = 0, n = 0; const reach = Math.round(w / 40); for (let j = -reach; j <= reach; j++) for (let i = -reach; i <= reach; i++) { const y = by + j; if (y < 0 || y >= end) continue; if (light[y * w + (bx + i + w) % w] >= best * 0.97) { sx += i; sy += j; n++; } }
  if (n) { bx += sx / n; by += sy / n; }
  return { level, top: row(0, 0.2), horizon: row(0.88, 1), sun: { u: wrap((bx + 0.5) / w), height: (1 - (by + 0.5) / end) * 90, clear: best > 1.6 * level } };
}

// The edit that puts the sun of a picture where the sun of the map is. Shadows and soft light keep fitting.
export const matchPicture = (colors, values) => ({ skyTurn: wrap(colors.sun.u + values.sunTurn / 360) });
// Or the other way round: move the map's sun to the picture's sun, without turning the picture.
export const matchSun = (colors, values) => ({ sunTurn: wrap(values.skyTurn - colors.sun.u) * 360, sunHeight: clamp(colors.sun.height, 0.5, 90), skyTurn: values.skyTurn });

// ---- sliders ----

// Sliders with "log" move evenly in steps of doubling. position is 0..1.
export function fromSlider(s, position) {
  if (!s.log) return clamp(Math.round((s.min + (s.max - s.min) * position) / s.step) * s.step, s.min, s.max);
  const low = Math.max(s.min, s.max / 1e7), x = low * (s.max / low) ** position; return position <= 0 ? s.min : Number(x.toPrecision(3));
}
export function toSlider(s, value) {
  if (!s.log) return clamp((value - s.min) / (s.max - s.min), 0, 1);
  const low = Math.max(s.min, s.max / 1e7); return value <= low ? 0 : clamp(Math.log(value / low) / Math.log(s.max / low), 0, 1);
}

// GLSL for a sky dome or background. Uniforms: skyMap (sky-N.jpg), skyLevel (look.sky.level), skyGain, skyTurn, skyFrom, skyTo (state.picture).
export const skyShader = `
vec3 mapSky(vec3 dir) {
  float up = asin(clamp(normalize(dir).y, -1.0, 1.0)) / 1.5707963;
  vec2 uv = vec2(fract(skyTurn - atan(dir.x, dir.z) / 6.2831853), clamp((skyTo - up) / (skyTo - skyFrom), 0.002, 0.998));
  vec3 s = pow(textureLod(skyMap, vec2(uv.x, 1.0 - uv.y), 0.0).rgb, vec3(2.2)); // picture loaded with flipY, no colour conversion
  return s / (1.0 - 0.45 * s) * skyLevel / 0.45 * skyGain;
}`;
