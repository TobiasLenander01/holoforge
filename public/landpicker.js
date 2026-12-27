// Choosing new land: a small 3D picture of it that follows every slider. Used when a planet is made, and by the terrain tool.
import { el, button, slider, muted } from './ui.js';
import * as M from './math.js';
import { LANDS, landOf, fieldOf, makeLand, SAMPLE, sampleBase } from '/shared/landscapes.js';
import { baseFrom } from '/shared/groundtools.js';
import { GROUNDS } from '/shared/grounds.js';

const VS = `#version 300 es
precision highp float; precision highp sampler2D; uniform sampler2D uH; uniform mat4 uVP; uniform vec4 uGrid; uniform vec2 uMid; uniform float uDot; layout(location=0) in vec3 aAt; out vec3 vPos; out vec3 vNormal; out float vDot;
float h(ivec2 p){ return texelFetch(uH,clamp(p,ivec2(0),textureSize(uH,0)-1),0).r; }
void main(){ vDot=uDot; if(uDot>0.){ vPos=aAt; vNormal=vec3(0,1,0); gl_Position=uVP*vec4(aAt,1.); gl_PointSize=uDot; return; }
  int n=int(uGrid.w), c=gl_VertexID/6, k=gl_VertexID%6; ivec2 p=ivec2(c%(n-1),c/(n-1))+ivec2(k==2||k==3||k==5,k==1||k==4||k==5);
  vPos=vec3(uGrid.x+float(p.x)*uGrid.z,h(p),uGrid.y+float(p.y)*uGrid.z); vNormal=normalize(vec3(h(p-ivec2(1,0))-h(p+ivec2(1,0)),2.*uGrid.z,h(p-ivec2(0,1))-h(p+ivec2(0,1)))); gl_Position=uVP*vec4(vPos,1.); }`;
const FS = `#version 300 es
precision highp float; uniform vec2 uMid; uniform float uReach,uLevel; uniform vec3 uFlat,uSteep; in vec3 vPos,vNormal; in float vDot; out vec4 o;
void main(){ float r=length(vPos.xz-uMid)/uReach, a=1.-smoothstep(.9,1.,r); if(a<=0.)discard;
  if(vDot>0.){ float d=length(gl_PointCoord-.5)*2.; if(d>1.)discard; o=vec4(mix(vec3(1.,.79,.25),vec3(.1,.06,0.),smoothstep(.55,.85,d)),1.)*a; return; }
  vec3 n=normalize(vNormal); float steep=1.-n.y, sun=max(dot(n,normalize(vec3(-.78,.42,.46))),0.);
  vec3 c=mix(uFlat,uSteep,smoothstep(.05,.3,steep)); c*=.9+.2*smoothstep(-40.,90.,vPos.y-uLevel); c*=vec3(.16,.19,.27)+vec3(1.9,1.65,1.3)*sun*sun; c=mix(c,vec3(.10,.13,.18),smoothstep(.5,1.,r)*.6); o=vec4(pow(c,vec3(1./2.2)),1.)*a; }`;

// One graphics context draws every picture of land on the page, so there is never more than one.
let shared = null;
function graphics() {
  if (shared && !shared.gl.isContextLost()) return shared; const canvas = document.createElement('canvas'), gl = canvas.getContext('webgl2', { alpha: true, premultipliedAlpha: true, antialias: true }); if (!gl) return null;
  const p = gl.createProgram(); for (const [t, s] of [[gl.VERTEX_SHADER, VS], [gl.FRAGMENT_SHADER, FS]]) { const x = gl.createShader(t); gl.shaderSource(x, s); gl.compileShader(x); gl.attachShader(p, x); } gl.linkProgram(p); if (!gl.getProgramParameter(p, gl.LINK_STATUS)) throw new Error(gl.getProgramInfoLog(p));
  const vao = gl.createVertexArray(), dots = gl.createBuffer(), tex = gl.createTexture(); return (shared = { canvas, gl, p, vao, dots, tex, u: (n) => gl.getUniformLocation(p, n) });
}
// view: { yaw, pitch }. spots: [[x, y, z], ...] shown as dots.
function drawLand(target, { grid, level, mid, reach }, { yaw, pitch }, spots = [], tint = GROUNDS[0].tint) {
  const g = graphics(), dpr = Math.min(2, window.devicePixelRatio || 1), w = Math.round(target.clientWidth * dpr), h = Math.round(target.clientHeight * dpr); if (!g || w < 2 || h < 2) return; const { gl, canvas, u } = g; if (canvas.width !== w || canvas.height !== h) { canvas.width = w; canvas.height = h; } if (target.width !== w || target.height !== h) { target.width = w; target.height = h; }
  const fov = 0.6, d = reach / Math.tan(fov / 2) * Math.max(0.8, 1.02 / Math.max(0.8, w / h)), f = M.forward(yaw, pitch), pos = [mid[0] - f[0] * d, level - f[1] * d, mid[1] - f[2] * d], vp = M.multiply(M.perspective(fov, w / h, d * 0.2, d * 3), M.lookDir(pos, yaw, pitch));
  gl.viewport(0, 0, w, h); gl.clearColor(0, 0, 0, 0); gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT); gl.enable(gl.DEPTH_TEST); gl.disable(gl.CULL_FACE); gl.useProgram(g.p); gl.bindVertexArray(g.vao); gl.uniformMatrix4fv(u('uVP'), false, vp); gl.uniform4f(u('uGrid'), grid.x0, grid.z0, grid.step, grid.n); gl.uniform2f(u('uMid'), ...mid); gl.uniform1f(u('uReach'), reach); gl.uniform1f(u('uLevel'), level); gl.uniform1f(u('uDot'), 0); gl.uniform3f(u('uFlat'), ...tint[0]); gl.uniform3f(u('uSteep'), ...tint[1]);
  gl.bindTexture(gl.TEXTURE_2D, g.tex); gl.texImage2D(gl.TEXTURE_2D, 0, gl.R32F, grid.n, grid.n, 0, gl.RED, gl.FLOAT, grid.heights); for (const k of [gl.TEXTURE_MIN_FILTER, gl.TEXTURE_MAG_FILTER]) gl.texParameteri(gl.TEXTURE_2D, k, gl.NEAREST); gl.disableVertexAttribArray(0); gl.drawArrays(gl.TRIANGLES, 0, (grid.n - 1) ** 2 * 6);
  if (spots.length) { gl.bindBuffer(gl.ARRAY_BUFFER, g.dots); gl.bufferData(gl.ARRAY_BUFFER, new Float32Array(spots.flat()), gl.DYNAMIC_DRAW); gl.enableVertexAttribArray(0); gl.vertexAttribPointer(0, 3, gl.FLOAT, false, 0, 0); gl.uniform1f(u('uDot'), 7 * dpr); gl.drawArrays(gl.POINTS, 0, spots.length); }
  const c = target.getContext('2d'); c.clearRect(0, 0, w, h); c.drawImage(canvas, 0, 0);
}
// The land and what lies around it, on a square grid for the picture.
function pictureOf(place, land, step) {
  const { field, base, lowest, highest } = place, b = field.box, mid = [(b[0] + b[2]) / 2, (b[1] + b[3]) / 2], reach = Math.max(b[2] - b[0], b[3] - b[1]) / 2 * 1.02, x0 = Math.ceil((mid[0] - reach) / step) * step, z0 = Math.ceil((mid[1] - reach) / step) * step, n = Math.floor(reach * 2 / step) + 1;
  const g = makeLand(field, land, base, { step, lowest, highest, box: [x0, z0, x0 + (n - 1) * step, z0 + (n - 1) * step] }), heights = g.heights; for (let j = 0, i = 0; j < n; j++) for (let k = 0; k < n; k++, i++) if (heights[i] !== heights[i]) { const v = base(x0 + k * step, z0 + j * step); heights[i] = v === v ? v : g.level; }
  return { grid: { x0, z0, step, n, heights }, level: g.level, mid, reach };
}
const heightOf = ({ x0, z0, step, n, heights }, x, z) => heights[Math.min(n - 1, Math.max(0, Math.round((z - z0) / step))) * n + Math.min(n - 1, Math.max(0, Math.round((x - x0) / step)))];

// scene, floats: the map's scene.json and terrain.bin when it was read from the game already; otherwise a made-up place stands in.
// Gives { root, land } where land always holds the present settings.
export function landPicker({ scene = null, floats = null, land: first = null, tint } = {}) {
  const place = scene && fieldOf(scene) ? { field: fieldOf(scene), base: baseFrom(scene.terrain, floats), lowest: scene.features.ground.lowest, highest: scene.features.ground.highest } : { field: fieldOf(SAMPLE), base: sampleBase, lowest: 0, highest: 1000 }, real = Boolean(scene && place.field.spots.length);
  let land = landOf(first ?? { kind: 'hills', seed: 1 + Math.floor(Math.random() * 1e6) }), picture = null, waiting = false; const view = { yaw: place.field.angle > 0.8 || place.field.angle < -0.8 ? 0.55 : 2.1, pitch: -0.5 };
  const canvas = el('canvas', { className: 'land-view', tabIndex: 0, title: 'Drag to turn it' }), controls = el('div', { className: 'land-controls' }), kinds = el('div', { className: 'land-kinds', role: 'radiogroup', ariaLabel: 'Kind of land' }), text = el('p', { className: 'muted' });
  const paint = () => { if (!picture) return; drawLand(canvas, picture, view, real ? place.field.spots.map(([x, , z]) => [x, heightOf(picture.grid, x, z) + 5, z]) : [], tint); };
  // At most once per picture on the screen, however fast a slider moves.
  const refresh = () => { if (waiting) return; waiting = true; requestAnimationFrame(() => { waiting = false; picture = pictureOf(place, land, 7); paint(); canvas.setAttribute('aria-label', `Picture of the land: ${LANDS[land.kind].name}, ${land.height} metres high`); }); };
  const set = (change) => { land = landOf({ ...land, ...change }); refresh(); };
  function sliders() {
    const l = LANDS[land.kind]; text.textContent = l.text; controls.replaceChildren(
      slider('Height', land.height, { min: l.height[1], max: l.height[2], step: 1, show: (v) => (v ? `${v} m` : 'flat'), reset: l.height[0], onInput: (v) => set({ height: v }) }),
      slider('Size of the shapes', land.size, { min: l.size[1], max: l.size[2], step: 5, show: (v) => `${v} m`, reset: l.size[0], onInput: (v) => set({ size: v }) }),
      slider('Small bumps', land.rough, { min: 0, max: 1, step: 0.05, show: (v) => (v ? `${Math.round(v * 100)}%` : 'smooth'), reset: l.rough, onInput: (v) => set({ rough: v }) }));
  }
  const pick = (kind, focus) => { land = landOf({ kind, seed: land.seed }); mark(focus); sliders(); refresh(); }, mark = (focus) => { for (const b of kinds.children) { const on = b.dataset.kind === land.kind; b.setAttribute('aria-checked', on); b.tabIndex = on ? 0 : -1; b.classList.toggle('on', on); if (on && focus) b.focus(); } };
  kinds.append(...Object.entries(LANDS).map(([kind, l]) => el('button', { type: 'button', role: 'radio', data: { kind }, onclick: () => pick(kind) }, el('canvas', { ariaHidden: 'true' }), el('span', { textContent: l.name }))));
  kinds.onkeydown = (e) => { const d = { ArrowRight: 1, ArrowDown: 1, ArrowLeft: -1, ArrowUp: -1 }[e.key]; if (!d) return; e.preventDefault(); const all = Object.keys(LANDS); pick(all[(all.indexOf(land.kind) + d + all.length) % all.length], true); };
  canvas.onpointerdown = (e) => { let x = e.clientX, y = e.clientY; canvas.setPointerCapture(e.pointerId); canvas.onpointermove = (m) => { view.yaw -= (m.clientX - x) * 0.008; view.pitch = Math.max(-1.45, Math.min(-0.12, view.pitch - (m.clientY - y) * 0.005)); x = m.clientX; y = m.clientY; paint(); }; canvas.onpointerup = canvas.onpointercancel = () => { canvas.onpointermove = null; }; };
  canvas.onkeydown = (e) => { const d = { ArrowLeft: [0.15, 0], ArrowRight: [-0.15, 0], ArrowUp: [0, -0.08], ArrowDown: [0, 0.08] }[e.key]; if (!d) return; e.preventDefault(); view.yaw += d[0]; view.pitch = Math.max(-1.45, Math.min(-0.12, view.pitch + d[1])); paint(); };
  const root = el('div', { className: 'land-picker' }, el('div', { className: 'land-stage' }, canvas, button('Another one', () => set({ seed: 1 + Math.floor(Math.random() * 1e6) }), { ico: 'dice', title: 'Shuffles the hills and hollows, with the same settings' })),
    el('div', { className: 'land-side' }, kinds, text, controls, real && muted('Yellow dots: places where players start and fight.'))); mark(); sliders(); refresh();
  // Small pictures of each kind, one after the other so that nothing waits for them.
  const list = [...kinds.children]; (function next() { const b = list.shift(); if (!b) return; setTimeout(() => { if (b.isConnected) drawLand(b.firstChild, pictureOf({ field: fieldOf(SAMPLE), base: sampleBase, lowest: 0, highest: 1000 }, landOf({ kind: b.dataset.kind, seed: 3 }), 16), { yaw: 0.55, pitch: -0.55 }, [], tint); next(); }, 15); })();
  new ResizeObserver(paint).observe(canvas); return { root, get land() { return land; } };
}
