// The player's own planet: the round portrait for the menu, a preview, and the movie for the loading screen.
// Two kinds of picture work:  'map'      a flat map of the whole surface, twice as wide as high (equirectangular)
//                             'picture'  a finished planet, seen as a disc on black or on a transparent background
import { parseWebM, writeWebM, checkMovie } from './webm.js';

// Where the planet sits in the game's square textures (parts of the size; measured on the originals), and where the light in them comes from.
export const DISC = { x: 0.5, y: 0.498, r: 0.4715 };
export const LIGHT = [-0.5, 0.62, 0.6];
// Camera of the loading movie: middle of the planet and its radius, in screen heights from the top left corner.
export const VIEWS = { horizon: { x: 0.8, y: 1.42, r: 1.1, light: [0.35, 0.85, 0.3] }, whole: { x: 1.22, y: 0.52, r: 0.36, light: LIGHT } };
export const AIR = [0.35, 0.62, 1]; // colour of the thin glow around a planet

export const kindOf = (width, height) => width / height > 1.7 && width / height < 2.3 ? 'map' : 'picture';

const LINEAR = Float32Array.from({ length: 256 }, (_, i) => { const c = i / 255; return c <= 0.04045 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4; });
const gamma = v => v <= 0 ? 0 : v >= 1 ? 255 : 255 * (v <= 0.0031308 ? v * 12.92 : 1.055 * v ** (1 / 2.4) - 0.055);
const unit = v => { const l = Math.hypot(...v) || 1; return v.map(x => x / l); };
const clamp = (v, a, b) => v < a ? a : v > b ? b : v;

// Finds the round planet in a finished picture: { x, y, r } as parts of the width, height and width. picture: { data (RGBA), width, height }.
// The dark side may be missing, so a circle is fitted through the outline that is there.
export function findDisc({ data, width: w, height: h }) {
  const at = (x, y) => (y * w + x) * 4, corners = [at(1, 1), at(w - 2, 1), at(1, h - 2), at(w - 2, h - 2)], clear = corners.filter(i => data[i + 3] < 128).length >= 2;
  const back = [0, 1, 2].map(q => corners.map(i => data[i + q]).sort((a, b) => a - b)[1]), inside = (x, y) => { const i = at(x, y); return clear ? data[i + 3] >= 128 : Math.max(Math.abs(data[i] - back[0]), Math.abs(data[i + 1] - back[1]), Math.abs(data[i + 2] - back[2])) > 28; };
  const points = [], step = Math.max(1, Math.round(Math.min(w, h) / 180)), run = Math.max(2, Math.round(w / 150)); // a few in a row, so that stars do not count
  const scan = (n, get, put) => { for (const dir of [1, -1]) { let c = 0; for (let k = dir > 0 ? 0 : n - 1; k >= 0 && k < n; k += dir) { c = get(k) ? c + 1 : 0; if (c === run) { const e = k - dir * (run - 1); if (e > 0 && e < n - 1) points.push(put(e)); break; } } } };
  for (let y = 0; y < h; y += step) scan(w, x => inside(x, y), x => [x, y]); for (let x = 0; x < w; x += step) scan(h, y => inside(x, y), y => [x, y]);
  let best = null; const near = Math.min(w, h) * 0.006 + 1; let seed = 1; const pick = () => points[(seed = seed * 48271 % 2147483647) % points.length];
  for (let i = 0; i < 500 && points.length > 20; i++) {
    const [a, b, c] = [pick(), pick(), pick()], d = 2 * (a[0] * (b[1] - c[1]) + b[0] * (c[1] - a[1]) + c[0] * (a[1] - b[1])); if (Math.abs(d) < w * h / 50) continue;
    const s = p => p[0] * p[0] + p[1] * p[1], x = (s(a) * (b[1] - c[1]) + s(b) * (c[1] - a[1]) + s(c) * (a[1] - b[1])) / d, y = (s(a) * (c[0] - b[0]) + s(b) * (a[0] - c[0]) + s(c) * (b[0] - a[0])) / d, r = Math.hypot(a[0] - x, a[1] - y);
    if (r > Math.max(w, h) * 0.75 || r < Math.min(w, h) * 0.1) continue; let hits = 0; for (const p of points) if (Math.abs(Math.hypot(p[0] - x, p[1] - y) - r) < near) hits++; if (!best || hits > best.hits) best = { x, y, r, hits };
  }
  if (!best || best.hits < points.length * 0.25) return { x: 0.5, y: 0.5, r: Math.min(w, h) / 2 / w, sure: false }; // fills the picture
  return { x: (best.x + 0.5) / w, y: (best.y + 0.5) / h, r: best.r / w, sure: true };
}

// The square portrait the game shows in the menu, at the size of the game's texture. No browser needed: takes and gives { data (RGBA), width, height }.
//  turn, tilt  degrees: which side of a map is seen (tilt above 0: more of the north)          disc   place of the planet in a finished picture (from findDisc)
//  shade       0 to 1: how much light and shadow is painted in (1 for a map, 0 for a finished picture)
//  air         colour of the thin glow at the edge, 0 to 1 each         cut   transparent outside of the planet (section.texture.cut), otherwise black
export function paintPortrait(picture, { size = 1024, kind = kindOf(picture.width, picture.height), turn = 0, tilt = 0, disc = null, shade = kind === 'map' ? 1 : 0, air = AIR, light = LIGHT, cut = false } = {}) {
  const { data: src, width: w, height: h } = picture, out = new Uint8ClampedArray(size * size * 4), L = unit(light), R = DISC.r * size, X = DISC.x * size, Y = DISC.y * size, a = turn * Math.PI / 180, b = -tilt * Math.PI / 180, ca = Math.cos(a), sa = Math.sin(a), cb = Math.cos(b), sb = Math.sin(b), map = kind === 'map';
  if (!map && !disc) disc = findDisc(picture); const c = new Float32Array(3), rowOf = y => clamp(y, 0, h - 1) * w;
  const read = (u, v) => {
    const x = u * w - 0.5, y = v * h - 0.5, x0 = Math.floor(x), y0 = Math.floor(y), fx = x - x0, fy = y - y0, xa = map ? (x0 % w + w) % w : clamp(x0, 0, w - 1), xb = map ? (xa + 1) % w : clamp(x0 + 1, 0, w - 1), r0 = rowOf(y0), r1 = rowOf(y0 + 1); c[0] = c[1] = c[2] = 0;
    for (let k = 0; k < 4; k++) { const i = ((k & 2 ? r1 : r0) + (k & 1 ? xb : xa)) * 4, f = (k & 1 ? fx : 1 - fx) * (k & 2 ? fy : 1 - fy) * src[i + 3] / 255; c[0] += LINEAR[src[i]] * f; c[1] += LINEAR[src[i + 1]] * f; c[2] += LINEAR[src[i + 2]] * f; }
  };
  for (let py = 0; py < size; py++) for (let px = 0; px < size; px++) {
    let r = 0, g = 0, l = 0, hits = 0;
    for (let s = 0; s < 4; s++) {
      const x = (px + 0.25 + (s & 1) * 0.5 - X) / R, y = (Y - py - 0.25 - (s >> 1) * 0.5) / R, d = x * x + y * y; if (d >= 1) continue; hits++; const z = Math.sqrt(1 - d);
      if (map) { const y1 = y * cb - z * sb, z1 = y * sb + z * cb, x2 = x * ca + z1 * sa, z2 = z1 * ca - x * sa; read(Math.atan2(x2, z2) / (2 * Math.PI) + 0.5, 0.5 - Math.asin(clamp(y1, -1, 1)) / Math.PI); }
      else read(disc.x + x * disc.r * 0.995, disc.y - y * disc.r * 0.995 * w / h);
      const day = clamp((x * L[0] + y * L[1] + z * L[2] + 0.3) / 1.3, 0, 1), m = 1 + (1.35 * day ** 1.7 + 0.004 - 1) * shade, rim = (1 - z) ** 3 * day * 0.6 * shade; r += c[0] * m + air[0] * rim; g += c[1] * m + air[1] * rim; l += c[2] * m + air[2] * rim;
    }
    const i = (py * size + px) * 4; if (cut && hits) { r *= 4 / hits; g *= 4 / hits; l *= 4 / hits; } out[i] = gamma(r / 4); out[i + 1] = gamma(g / 4); out[i + 2] = gamma(l / 4); out[i + 3] = cut ? hits * 63.75 : 255;
  }
  return { data: out, width: size, height: size };
}

// ---------- browser only from here ----------

const make = (w, h) => typeof OffscreenCanvas !== 'undefined' ? new OffscreenCanvas(w, h) : Object.assign(document.createElement('canvas'), { width: w, height: h });
// Pixels of an ImageBitmap, image or canvas, at most `most` wide.
export function pixels(image, most = 4096) { const w0 = image.naturalWidth || image.width, h0 = image.naturalHeight || image.height, k = Math.min(1, most / w0), w = Math.round(w0 * k), h = Math.round(h0 * k), g = make(w, h).getContext('2d', { willReadFrequently: true }); g.imageSmoothingQuality = 'high'; g.drawImage(image, 0, 0, w, h); return g.getImageData(0, 0, w, h); }
export function portraitCanvas(image, options) { const p = paintPortrait(pixels(image), options), c = make(p.width, p.height); c.getContext('2d').putImageData(new ImageData(p.data, p.width, p.height), 0, 0); return c; }
// The PNG to store as the project's file for edits.texture.
export async function portraitPng(image, options) { const c = portraitCanvas(image, options); return c.convertToBlob ? c.convertToBlob({ type: 'image/png' }) : new Promise(done => c.toBlob(done, 'image/png')); }

// The picture of the loading movie at one moment. Everything in linear light; p in screen heights, y down.
export const SCENE = `
vec3 toLinear(vec3 c) { return mix(c / 12.92, pow((c + 0.055) / 1.055, vec3(2.4)), step(0.04045, c)); }
vec3 toScreen(vec3 c) { c = clamp(c, 0.0, 1.0); return mix(c * 12.92, 1.055 * pow(c, vec3(1.0 / 2.4)) - 0.055, step(0.0031308, c)); }
float chance(vec2 p) { p = fract(p * vec2(0.1031, 0.1130)); p += dot(p, p.yx + 33.33); return fract((p.x + p.y) * p.x * 43.7); }
float dayAt(vec3 n) { return clamp((dot(n, light) + 0.3) / 1.3, 0.0, 1.0); }
vec3 ground(vec3 n) {
  float s = sin(tilt), c = cos(tilt); n = vec3(n.x, n.y * c - n.z * s, n.y * s + n.z * c); s = sin(turn); c = cos(turn); n = vec3(n.x * c + n.z * s, n.y, n.z * c - n.x * s);
  if (isMap > 0.5) return SOURCE(vec2(atan(n.x, n.z) / 6.2831853 + 0.5, 0.5 - asin(clamp(n.y, -1.0, 1.0)) / 3.14159265));
  float d = length(n.xy); if (n.z < 0.0 || d > 0.99) n.xy *= 0.99 / d; return SOURCE(disc.xy + n.xy * vec2(disc.z, -disc.w));
}
vec3 space(vec2 p) {
  vec3 c = vec3(0.0022, 0.0028, 0.0032); vec2 g = p * 64.0, cell = floor(g); float h = chance(cell);
  if (h > 0.9) { vec2 at = vec2(chance(cell + 17.0), chance(cell + 41.0)) * 0.8 + 0.1; float d = length(g - cell - at) * size.y / 64.0; c += vec3(0.8, 0.9, 1.0) * exp(-d * d * 0.9) * (0.02 + 0.35 * pow(chance(cell + 5.0), 6.0)); }
  return c;
}
vec3 scene(vec2 p) {
  vec2 q = (p - planet.xy) / planet.z; q.y = -q.y; float d = length(q), px = planet.z * size.y; vec3 back = space(p); vec3 edge = vec3(q / max(d, 0.0001), 0.0); float lit = dayAt(edge);
  if (d > 1.0) back += air * lit * (0.75 * exp(-(d - 1.0) * 75.0) + 0.045 * exp(-(d - 1.0) * 9.0)); if (d >= 1.0 + 1.0 / px) return back;
  vec3 n = vec3(q, sqrt(max(0.0, 1.0 - d * d))); float day = dayAt(n), f = 1.0 - n.z;
  vec3 c = ground(n) * mix(1.0, 1.35 * pow(day, 1.7) + 0.004, shade) + air * day * (0.55 * pow(f, 3.0) + 0.02 * f);
  return mix(back, c, clamp((1.0 - d) * px + 0.5, 0.0, 1.0));
}`;
const VERTEX = '#version 300 es\nvoid main() { gl_Position = vec4(gl_VertexID == 1 ? 3.0 : -1.0, gl_VertexID == 2 ? 3.0 : -1.0, 0.0, 1.0); }';
const LOADING = `#version 300 es
precision highp float; uniform sampler2D source; uniform vec2 size; uniform vec4 disc; uniform vec3 planet, light, air; uniform float turn, tilt, isMap, shade, lod; out vec4 result;
#define SOURCE(uv) (toLinear(textureLod(source, uv, lod).rgb))
${SCENE}
void main() { result = vec4(toScreen(scene(vec2(gl_FragCoord.x, size.y - gl_FragCoord.y) / size.y)), 1.0); }`;
// The menu: portrait times its colour, plus the atmosphere on top.
const MENU = `#version 300 es
precision highp float; uniform sampler2D source, haze; uniform vec2 size; uniform vec3 tint, air; out vec4 result;
vec3 toLinear(vec3 c) { return mix(c / 12.92, pow((c + 0.055) / 1.055, vec3(2.4)), step(0.04045, c)); }
vec3 toScreen(vec3 c) { c = clamp(c, 0.0, 1.0); return mix(c * 12.92, 1.055 * pow(c, vec3(1.0 / 2.4)) - 0.055, step(0.0031308, c)); }
void main() { vec2 uv = (vec2(gl_FragCoord.x, size.y - gl_FragCoord.y) - size * 0.5) / min(size.x, size.y) + 0.5; if (uv != clamp(uv, 0.0, 1.0)) { result = vec4(0, 0, 0, 1); return; }
  vec4 c = texture(source, uv); result = vec4(toScreen(toLinear(c.rgb) * c.a * tint + toLinear(texture(haze, uv).rgb) * air), 1.0); }`;

// Draws both views on one canvas with WebGL 2.
class Stage {
  constructor(canvas) { const gl = this.gl = canvas.getContext('webgl2', { alpha: false, preserveDrawingBuffer: true }); if (!gl) throw new Error('This computer cannot draw the planet preview (WebGL 2 is missing).'); this.canvas = canvas; this.programs = {}; this.block = gl.getExtension('EXT_texture_compression_bptc'); gl.bindVertexArray(gl.createVertexArray()); }
  program(name, fragment) {
    if (this.programs[name]) return this.programs[name]; const gl = this.gl, p = gl.createProgram();
    for (const [type, code] of [[gl.VERTEX_SHADER, VERTEX], [gl.FRAGMENT_SHADER, fragment]]) { const s = gl.createShader(type); gl.shaderSource(s, code); gl.compileShader(s); if (!gl.getShaderParameter(s, gl.COMPILE_STATUS) && !gl.isContextLost()) throw new Error('Planet shader: ' + gl.getShaderInfoLog(s)); gl.attachShader(p, s); }
    gl.linkProgram(p); const at = {}; return this.programs[name] = { p, at: n => at[n] ??= gl.getUniformLocation(p, n) };
  }
  // A picture (with mips), or { data, width, height, format } straight from the game's file.
  texture(image, repeat = false) {
    const gl = this.gl, t = gl.createTexture(); gl.bindTexture(gl.TEXTURE_2D, t); t.width = image.width; t.height = image.height;
    if (image.format) { if (!this.block || !image.format.startsWith('BC7')) { gl.deleteTexture(t); return null; } gl.compressedTexImage2D(gl.TEXTURE_2D, 0, this.block.COMPRESSED_RGBA_BPTC_UNORM_EXT, image.width, image.height, 0, image.data); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR); }
    else {
      const most = Math.min(8192, gl.getParameter(gl.MAX_TEXTURE_SIZE)); if (image.width > most || image.height > most) { const k = Math.min(most / image.width, most / image.height), c = make(Math.round(image.width * k), Math.round(image.height * k)); c.getContext('2d').drawImage(image, 0, 0, c.width, c.height); image = c; t.width = c.width; t.height = c.height; }
      gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, image); gl.generateMipmap(gl.TEXTURE_2D); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR_MIPMAP_LINEAR);
    }
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, repeat ? gl.REPEAT : gl.CLAMP_TO_EDGE); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE); return t;
  }
  run({ p, at }, values, textures) {
    const gl = this.gl, { width, height } = this.canvas; gl.useProgram(p); gl.viewport(0, 0, width, height); gl.disable(gl.BLEND); gl.uniform2f(at('size'), width, height);
    for (const [k, v] of Object.entries(values)) Array.isArray(v) ? gl[`uniform${v.length}fv`](at(k), v) : gl.uniform1f(at(k), v); Object.entries(textures).forEach(([k, t], i) => { gl.activeTexture(gl.TEXTURE0 + i); gl.bindTexture(gl.TEXTURE_2D, t); gl.uniform1i(at(k), i); }); gl.drawArrays(gl.TRIANGLES, 0, 3);
  }
  // part: 0 to 1 through the movie. The planet sways a little and comes back, like in the game's own movies, so the movie can repeat.
  loading(texture, look, part) {
    const v = look.view, turn = (look.turn + look.sway * (0.5 - 0.5 * Math.cos(2 * Math.PI * part)) - (look.kind === 'map' ? 0 : look.sway / 2)) * Math.PI / 180, r = v.r * this.canvas.height, perPixel = look.kind === 'map' ? texture.width / (2 * Math.PI) / r : look.disc.r * texture.width / r;
    this.run(this.program('loading', LOADING), { planet: [v.x, v.y, v.r], light: unit(v.light), air: look.air, disc: [look.disc.x, look.disc.y, look.disc.r, look.disc.r * texture.width / texture.height], turn, tilt: -look.tilt * Math.PI / 180, isMap: look.kind === 'map' ? 1 : 0, shade: look.shade, lod: Math.max(0, Math.log2(perPixel)) }, { source: texture });
  }
  menu(texture, haze, tint, air) { this.run(this.program('menu', MENU), { tint, air }, { source: texture, haze }); }
}

function lookOf(image, { kind = kindOf(image.width, image.height), turn = 0, tilt = kind === 'map' ? -40 : 0, sway = 5, shade = kind === 'map' ? 1 : 0, disc = null, air = AIR, view = 'horizon' } = {}) {
  return { kind, turn, tilt, sway, shade, air, view: typeof view === 'string' ? VIEWS[view] : view, disc: disc ?? (kind === 'map' ? DISC : findDisc(pixels(image, 1024))) };
}

// Preview on a canvas.  const p = new PlanetPreview(canvas); p.setSection(scene.features.planet, bytesOfPlanetBin); p.setPicture(image, options); p.view = 'loading'; p.play();
export class PlanetPreview {
  constructor(canvas) { this.stage = new Stage(canvas); this.view = 'menu'; this.seconds = 10; this.tint = [1, 1, 1]; this.haze = [0, 0, 0]; this.painted = false; }
  // The original planet of the map. bytes: Uint8Array of planet.bin
  setSection(section, bytes) {
    const load = t => t && this.stage.texture({ data: bytes.subarray(t.preview.offset, t.preview.offset + t.preview.size), width: t.preview.width, height: t.preview.height, format: t.format });
    this.section = section; this.original = load(section.texture); this.air = load(section.airTexture); this.setColours({}); this.draw(); return !!this.original || !section.texture; // false: this computer cannot show the game's texture
  }
  // The player's picture (ImageBitmap, image or canvas) with the options of paintPortrait and of the movie; null: the original again.
  setPicture(image, options = {}) {
    const gl = this.stage.gl; for (const k of ['portrait', 'picture']) if (this[k]) { gl.deleteTexture(this[k]); this[k] = null; }
    if (image) { const kind = options.kind ?? kindOf(image.width, image.height), disc = kind === 'map' ? null : options.disc ?? findDisc(pixels(image, 1024)), o = { ...options, kind, disc }; this.portrait = this.stage.texture(portraitCanvas(image, { ...o, ...options.portrait, size: 512, cut: this.section?.texture?.cut })); this.picture = this.stage.texture(image, kind === 'map'); this.look = lookOf(image, { ...o, ...options.movie }); }
    this.draw();
  }
  // Same shape as the edits: { tint, atmosphere: { color, opacity, strength } }. Missing values are the original ones.
  setColours({ tint, atmosphere } = {}) { const a = { ...this.section?.atmosphere, ...atmosphere }; this.tint = tint ?? this.section?.tint ?? [1, 1, 1]; this.haze = (a.color ?? [0, 0, 0]).map(v => v * (a.opacity ?? 1) * (a.strength ?? 1)); this.draw(); }
  // part: 0 to 1 through the movie.
  draw(part = this.part ?? 0) {
    this.part = part; const s = this.stage; this.black ??= s.texture(new ImageData(1, 1));
    if (this.view === 'loading' && this.picture) s.loading(this.picture, this.look, part); else s.menu(this.portrait ?? this.original ?? this.black, this.air ?? this.black, this.tint, this.haze);
  }
  play() { this.stop(); const from = performance.now() - (this.part ?? 0) * this.seconds * 1000, tick = now => { this.draw((now - from) / 1000 / this.seconds % 1); this.timer = requestAnimationFrame(tick); }; this.timer = requestAnimationFrame(tick); }
  stop() { cancelAnimationFrame(this.timer); }
  dispose() { this.stop(); this.stage.gl.getExtension('WEBGL_lose_context')?.loseContext(); }
}

// Makes the loading movie: Uint8Array of a WebM file, VP8, 1920 x 1080, 30 pictures a second, 10 seconds, without sound, like the game's own.
//  image    the player's picture, with the options of lookOf above (kind, turn, tilt, sway, shade, disc, air, view)
//  canvas + draw(part, seconds)    instead of image: any canvas, drawn by the caller
//  onProgress(0 to 1), signal: an AbortSignal
export async function recordPlanetMovie({ image = null, canvas = null, draw = null, width = 1920, height = 1080, seconds = 10, fps = 30, bitrate = 3500000, onProgress = () => {}, signal = null, ...options }) {
  let stage = null; if (image) { canvas = typeof VideoEncoder === 'undefined' ? Object.assign(document.createElement('canvas'), { width, height }) : make(width, height); stage = new Stage(canvas); const look = lookOf(image, options), texture = stage.texture(image, look.kind === 'map'); draw = part => stage.loading(texture, look, part); }
  if (!canvas) throw new Error('Choose a picture first.');
  const count = Math.round(seconds * fps) + 1, frames = [], stop = () => { if (signal?.aborted) throw new DOMException('Stopped.', 'AbortError'); };
  try {
    const config = { codec: 'vp8', width, height, bitrate, framerate: fps, latencyMode: 'quality' }, able = typeof VideoEncoder !== 'undefined' && (await VideoEncoder.isConfigSupported(config).catch(() => null))?.supported;
    if (able) {
      let failed = null; const encoder = new VideoEncoder({ output: chunk => { const data = new Uint8Array(chunk.byteLength); chunk.copyTo(data); frames.push({ data, time: chunk.timestamp / 1000, key: chunk.type === 'key' }); }, error: e => { failed = e; } }); encoder.configure(config);
      try {
        for (let i = 0; i < count; i++) {
          stop(); if (failed) throw failed; draw?.(i / (count - 1), i / fps); const frame = new VideoFrame(canvas, { timestamp: Math.round(i * 1e6 / fps), duration: Math.round(1e6 / fps), alpha: 'discard' }); encoder.encode(frame, { keyFrame: i % 128 === 0 }); frame.close();
          do await new Promise(r => setTimeout(r)); while (encoder.encodeQueueSize > 6 && !failed); onProgress((i + 1) / count * 0.98);
        }
        await encoder.flush(); if (failed) throw failed;
      } finally { if (encoder.state !== 'closed') encoder.close(); }
    } else {
      // Older browsers: record while it plays, then write the same file from the recorded pictures.
      const type = 'video/webm;codecs=vp8'; if (typeof MediaRecorder === 'undefined' || !MediaRecorder.isTypeSupported(type) || !canvas.captureStream) throw new Error('This browser cannot make movies. Please use a current version of Edge or Chrome.');
      const recorder = new MediaRecorder(canvas.captureStream(fps), { mimeType: type, videoBitsPerSecond: bitrate }), parts = []; recorder.ondataavailable = e => parts.push(e.data); const done = new Promise((ok, no) => { recorder.onstop = ok; recorder.onerror = e => no(e.error); }); draw?.(0, 0); recorder.start(); const from = performance.now();
      for (;;) { await new Promise(r => setTimeout(r, 1000 / fps)); if (signal?.aborted) { recorder.stop(); stop(); } const t = Math.min(seconds, (performance.now() - from) / 1000); draw?.(t / seconds, t); onProgress(t / seconds * 0.98); if (t >= seconds) break; }
      recorder.stop(); await done; const bytes = new Uint8Array(await new Blob(parts).arrayBuffer()), m = parseWebM(bytes), zero = m.frames[0]?.time ?? 0; for (const f of m.frames) frames.push({ data: bytes.subarray(f.at, f.at + f.size), time: f.time - zero, key: f.key });
    }
  } finally { stage?.gl.getExtension('WEBGL_lose_context')?.loseContext(); }
  const movie = writeWebM({ width, height, frames, fps }), wrong = width === 1920 && height === 1080 ? checkMovie(movie) : null; if (wrong) throw new Error(wrong); onProgress(1); return movie;
}
