// Draws a game map: the game's own models and textures, thousands of objects at once.
import * as M from './math.js';

const VS = `#version 300 es
precision highp float; layout(location=0) in vec3 aPos; layout(location=1) in vec2 aUv;
layout(location=2) in vec3 iA; layout(location=3) in vec3 iB; layout(location=4) in vec3 iC; layout(location=5) in vec3 iD; layout(location=6) in vec2 iInfo;
uniform mat4 uVP; out vec3 vPos; out vec2 vUv; flat out vec2 vInfo;
void main(){ vPos=mat4x3(iA,iB,iC,iD)*vec4(aPos,1.); vUv=aUv; vInfo=iInfo; gl_Position=uVP*vec4(vPos,1.); }`;
// Light, fog and colour of the view. The light tool changes these; colours are linear.
export const LOOK = { sun: [0.45, 0.75, 0.48], sunColour: [1, 0.92, 0.78], up: [0.62, 0.70, 0.82], down: [0.38, 0.40, 0.44], fog: [0.66, 0.76, 0.87], fogScale: 0.00028, fogPower: 1.3, fogStart: 0, fogMax: 0.94, skyTop: [0.30, 0.48, 0.78], exposure: 1, contrast: 1, saturation: 1, tint: [1, 1, 1], film: false, fogCurve: [0, 0, 1, 0], groundFog: [0, 1, 0], brightness: [1, 1, 1], contrasts: [1, 1, 1], saturations: [1, 1, 1], hue: 0, vignette: 0, sky: null };
// film: the game's own light, with colours already exposed (see shared/lightpreview.js). fogScale and fogPower are then where the fog starts and ends.
// sky: { tex, gain, turn, from, to, top, bottom, level } - a picture of the sky; level 0: a normal picture, otherwise squeezed like the map's own.
const GRADE = `uniform vec3 uTone,uFilter,uBright,uContrasts,uSats; uniform vec4 uFilm;
vec3 film(vec3 c){ c*=uBright; float l=dot(c,vec3(.2126,.7152,.0722)); c=max(mix(vec3(l),c,uSats),0.);
  if(uFilm.y!=0.){ float a=uFilm.y*.01745329; vec3 k=vec3(.57735); c=max(c*cos(a)+cross(k,c)*sin(a)+k*dot(k,c)*(1.-cos(a)),0.); }
  c=clamp(c*(2.51*c+.03)/(c*(2.43*c+.59)+.14),0.,1.); c=mix(c*12.92,1.055*pow(c,vec3(1./2.4))-.055,step(.0031308,c)); c=clamp((c-.5)*uContrasts+.5,0.,1.);
  return c*(1.-uFilm.z*smoothstep(.5,1.,length(gl_FragCoord.xy/vec2(uFilm.w,uTone.x)-.5)*1.414)); }
vec3 grade(vec3 c){ if(uFilm.x>.5) return film(c); c*=uTone.x*uFilter; float l=dot(c,vec3(.2126,.7152,.0722)); c=max(mix(vec3(l),c,uTone.z),0.); c=pow(clamp(c,0.,1.),vec3(1./2.2)); return clamp((c-.5)*uTone.y+.5,0.,1.); }`;
const FS = `#version 300 es
precision highp float; in vec3 vPos; in vec2 vUv; flat in vec2 vInfo; uniform sampler2D uTex; uniform vec4 uTint,uFog,uBrush; uniform vec3 uCam,uSun,uSunColour,uUp,uDown,uFogColour; uniform float uCut,uAlpha; uniform vec4 uCurve; uniform vec3 uLow; out vec4 o; ${GRADE}
float hidden(float d){ float clear=1.; if(uFog.y>0.&&d>uFog.x){ float t=clamp((d-uFog.x)/max(uFog.y-uFog.x,.001),0.,1.); clear*=1.-clamp(((uCurve.x*t+uCurve.y)*t+uCurve.z)*t+uCurve.w,0.,1.); }
  if(uLow.z>0.){ float a=clamp((uLow.x-uCam.y)/max(uLow.y,.001),0.,1.), b=clamp((uLow.x-vPos.y)/max(uLow.y,.001),0.,1.); clear*=exp(-3.*d/uLow.z*(a+b)*.5); } return 1.-clear; }
void main(){ vec4 t=texture(uTex,vUv); if(uCut>.5&&t.a<.4) discard;
  vec3 c=mix(uTint.rgb,t.rgb*uTint.rgb,uTint.a), n=normalize(cross(dFdx(vPos),dFdy(vPos))); if(dot(n,uCam-vPos)<0.) n=-n;
  c*=mix(uDown,uUp,n.y*.5+.5)+uSunColour*max(dot(n,normalize(uSun)),0.);
  float d=length(vPos-uCam), f=uFilm.x>.5?hidden(d):min(1.-exp(-pow(max(d-uFog.z,0.)*uFog.x,uFog.y)),uFog.w); c=grade(mix(c,uFogColour,f));
  if(vInfo.y>.5) c=mix(c,vec3(1.,.83,.4),vInfo.y>1.5?.18:.5);
  if(uBrush.z>0.){ float d=distance(vPos.xz,uBrush.xy), w=max(fwidth(d)*1.5,.04); c=mix(c,vec3(1.,.79,.25),max(1.-smoothstep(0.,w,abs(d-uBrush.z)),(1.-smoothstep(0.,w,abs(d-uBrush.z*uBrush.w)))*.45)*.95); }
  o=vec4(c,uAlpha); }`;
// Ground with painted patches: where they lie comes from up to three rasters, the finest first.
const SOIL_FS = FS.replace('void main(){ vec4 t=texture(uTex,vUv); if(uCut>.5&&t.a<.4) discard;\n  vec3 c=mix(uTint.rgb,t.rgb*uTint.rgb,uTint.a),', `uniform sampler2D uP0,uP1,uP2,uS0,uS1,uS2; uniform vec4 uR0,uR1,uR2; uniform float uTile;
void main(){ vec2 a=(vPos.xz-uR0.xy)/uR0.zw, b=(vPos.xz-uR1.xy)/uR1.zw, e=(vPos.xz-uR2.xy)/uR2.zw, s=vPos.xz/uTile; vec2 m0=texture(uP0,a).rg, m1=texture(uP1,b).rg, m=texture(uP2,e).rg;
  if(b==clamp(b,0.,1.)) m=m1; if(a==clamp(a,0.,1.)) m=m0; vec3 c=mix(mix(texture(uS0,s).rgb,texture(uS1,s).rgb,m.x),texture(uS2,s*.12).rgb,m.y),`);
const SKY_VS = '#version 300 es\nout vec2 p; void main(){ p=vec2(gl_VertexID==1?3.:-1.,gl_VertexID==2?3.:-1.); gl_Position=vec4(p,1.,1.); }';
const SKY = `#version 300 es
precision highp float; in vec2 p; uniform mat4 uInv; uniform vec3 uCam,uSun,uSunColour,uTop,uFogColour; uniform sampler2D uTex; uniform vec4 uPic,uEdge; out vec4 o; ${GRADE}
void main(){ vec4 q=uInv*vec4(p,1.,1.); vec3 d=normalize(q.xyz/q.w-uCam); float h=max(d.y,0.); vec3 c=mix(uFogColour,uTop,1.-exp(-h*3.2));
  if(uPic.x>0.){ float up=clamp(asin(clamp(d.y,-1.,1.))/1.5707963,uEdge.x,uEdge.y); vec3 s=textureLod(uTex,vec2(uPic.y-atan(d.x,d.z)/6.2831853,clamp((uEdge.w-up)/(uEdge.w-uEdge.z),.002,.998)),0.).rgb;
    if(uPic.z>0.) s=s/(1.-.45*s)*uPic.z/.45; c=mix(uFogColour,s*uPic.x,smoothstep(-.02,.04,d.y)); }
  float s=max(dot(d,normalize(uSun)),0.); c+=uSunColour*(pow(s,900.)*3.+pow(s,24.)*.12); o=vec4(grade(c),1.); }`;
const PICK = `#version 300 es
precision highp float; in vec3 vPos; in vec2 vUv; flat in vec2 vInfo; uniform sampler2D uTex; uniform float uCut; layout(location=0) out uvec2 o;
void main(){ if(uCut>.5&&texture(uTex,vUv).a<.4) discard; o=uvec2(uint(vInfo.x)+1u, floatBitsToUint(gl_FragCoord.z)); }`;
const GROUND_VS = `#version 300 es
precision highp float; precision highp sampler2D; uniform sampler2D uH,uOut; uniform vec3 uGrid,uOutGrid; uniform int uN; uniform mat4 uVP; out vec3 vPos; flat out vec2 vInfo; out vec2 vUv;
// Points after the last one of the grid repeat its edge, at the height of the coarser grid around it. That closes the gap between the two.
float around(vec2 at){ vec2 q=(at-uOutGrid.xy)/uOutGrid.z, f=fract(q); ivec2 i=ivec2(floor(q)), m=textureSize(uOut,0)-1; vec4 h=vec4(texelFetch(uOut,clamp(i,ivec2(0),m),0).r,texelFetch(uOut,clamp(i+ivec2(1,0),ivec2(0),m),0).r,texelFetch(uOut,clamp(i+ivec2(0,1),ivec2(0),m),0).r,texelFetch(uOut,clamp(i+1,ivec2(0),m),0).r); return mix(mix(h.x,h.y,f.x),mix(h.z,h.w,f.x),f.y); }
void main(){ int id=gl_VertexID, e=id-uN*uN; if(e>=0){ int s=e/uN, t=e%uN; id=s==0?t:s==1?(uN-1)*uN+t:s==2?t*uN:t*uN+uN-1; } ivec2 p=ivec2(id%uN,id/uN); vPos=vec3(uGrid.x+float(p.x)*uGrid.z,texelFetch(uH,p,0).r,uGrid.y+float(p.y)*uGrid.z); if(e>=0){ float h=around(vPos.xz); if(h==h&&h>0.) vPos.y=h; } vInfo=vec2(-1.,0.); vUv=vec2(0.); gl_Position=uVP*vec4(vPos,1.); }`;

const CUBE = [-1, -1, -1, 1, -1, -1, 1, 1, -1, -1, 1, -1, -1, -1, 1, 1, -1, 1, 1, 1, 1, -1, 1, 1];
const CUBE_I = [0, 2, 1, 0, 3, 2, 4, 5, 6, 4, 6, 7, 0, 1, 5, 0, 5, 4, 3, 7, 6, 3, 6, 2, 0, 4, 7, 0, 7, 3, 1, 2, 6, 1, 6, 5];
// Models the game uses for light and sight calculations; players never see them.
const HELPER = /^fx\/|enlighten|occluder|shadowmesh|shadowproxy|_collision/i, LEAFY = /tree|bush|leaf|leaves|foliage|flower|grass|ivy|vine|plant|fern|branch|hedge|decal/i;

// The colour of the ground follows the names of its pictures: sand, snow, or green for everything else.
function groundColour(scene) {
  const names = scene.features?.ground?.textures ?? [], share = (r) => names.filter((n) => r.test(n)).length / names.length; if (share(/desert|geonosis|jakku|tatooine|moseisley/i) > 0.5) return /geonosis/i.test(scene.level) ? [0.3, 0.15, 0.08, 0] : [0.34, 0.24, 0.14, 0]; if (share(/snow|ice|hoth|crait|starkiller/i) > 0.5) return [0.5, 0.53, 0.58, 0]; return [0.17, 0.2, 0.1, 0];
}

export class GameRenderer {
  constructor(canvas) {
    this.canvas = canvas; this.showHelpers = false; this.drawn = 0; this.look = { ...LOOK }; this.brush = null; this.water = this.walls = null;
    const gl = this.gl = canvas.getContext('webgl2', { antialias: true, powerPreference: 'high-performance' });
    if (!gl) throw new Error('This browser cannot show the 3D view. Open the editor in a current version of Chrome or Edge with hardware acceleration on.');
  }

  setMap(data) { this.data = data; this.soil = groundColour(data.scene); this.look = { ...LOOK }; this.brush = this.water = this.walls = null; this.buildEntries(); this.init(); }
  setLook(look) { this.look = { ...LOOK, ...look }; }

  // One entry per visible model part, grouped by model so each model is drawn once with many positions.
  buildEntries() {
    const { scene } = this.data; this.cube = scene.meshes.length;
    this.meshes = [...scene.meshes.map((m) => ({ ...m, helper: HELPER.test(m.name), leafy: LEAFY.test(m.name) })) /* only for the colour of plants without a picture */, { name: 'marker', box: [-1, -1, -1, 1, 1, 1], helper: true, sections: [{ start: 0, count: 36, tex: -2 }] }];
    this.spheres = this.meshes.map(({ box: b }) => [(b[0] + b[3]) / 2, (b[1] + b[4]) / 2, (b[2] + b[5]) / 2, Math.hypot(b[3] - b[0], b[4] - b[1], b[5] - b[2]) / 2]);
    this.setObjects([]);
  }

  parts(item) { const { parts } = this.data.scene.items[item]; return parts.length ? parts : [{ mesh: this.cube, m: [0.3, 0, 0, 0, 0.3, 0, 0, 0, 0.3, 0, 0, 0] }]; }

  // objects: [{ id, item, layer, m }]
  setObjects(objects) {
    const groups = this.meshes.map(() => []);
    for (const o of objects) for (const p of this.parts(o.item)) groups[p.mesh].push(o, p);
    let n = 0; for (const g of groups) n += g.length / 2;
    this.count = n; this.entryId = new Uint32Array(n); this.entryLayer = new Uint16Array(n); this.entryMatrix = new Float32Array(n * 12); this.entrySphere = new Float32Array(n * 4); this.spans = []; this.byId = new Map();
    let e = 0;
    groups.forEach((g, mesh) => { if (!g.length) return; const first = e; for (let k = 0; k < g.length; k += 2, e++) { this.entryId[e] = g[k].id; this.entryLayer[e] = g[k].layer; this.place(e, mesh, g[k].m, g[k + 1].m); if (!this.byId.has(g[k].id)) this.byId.set(g[k].id, []); this.byId.get(g[k].id).push([e, mesh, g[k + 1].m]); } this.spans.push([mesh, first, e]); });
    this.batch = new Float32Array(n * 14);
  }

  place(e, mesh, m, part) {
    const o = this.entryMatrix, at = e * 12;
    if (part) for (let r = 0; r < 4; r++) for (let c = 0; c < 3; c++) o[at + r * 3 + c] = part[r * 3] * m[c] + part[r * 3 + 1] * m[3 + c] + part[r * 3 + 2] * m[6 + c] + (r === 3 ? m[9 + c] : 0);
    else for (let k = 0; k < 12; k++) o[at + k] = m[k];
    const [x, y, z, r] = this.spheres[mesh]; let size = 0;
    for (let k = 0; k < 9; k += 3) size = Math.max(size, Math.hypot(o[at + k], o[at + k + 1], o[at + k + 2]));
    for (let c = 0; c < 3; c++) this.entrySphere[e * 4 + c] = x * o[at + c] + y * o[at + 3 + c] + z * o[at + 6 + c] + o[at + 9 + c];
    this.entrySphere[e * 4 + 3] = r * size;
  }

  // Cheap update while dragging: only the moved objects change.
  moveObject(id, m) { for (const [e, mesh, part] of this.byId.get(id) ?? []) this.place(e, mesh, m, part); }

  sphereOf(id) {
    const list = this.byId.get(id); if (!list) return null; const s = this.entrySphere, lo = [1e9, 1e9, 1e9], hi = [-1e9, -1e9, -1e9];
    for (const [e] of list) for (let c = 0; c < 3; c++) { lo[c] = Math.min(lo[c], s[e * 4 + c] - s[e * 4 + 3]); hi[c] = Math.max(hi[c], s[e * 4 + c] + s[e * 4 + 3]); }
    return { center: lo.map((v, c) => (v + hi[c]) / 2), radius: Math.hypot(hi[0] - lo[0], hi[1] - lo[1], hi[2] - lo[2]) / 2 / (list.length > 1 ? 1 : Math.sqrt(3)) };
  }

  program(vs, fs) {
    const gl = this.gl, p = gl.createProgram();
    for (const [t, src] of [[gl.VERTEX_SHADER, vs], [gl.FRAGMENT_SHADER, fs]]) { const s = gl.createShader(t); gl.shaderSource(s, src); gl.compileShader(s); if (!gl.getShaderParameter(s, gl.COMPILE_STATUS) && !gl.isContextLost()) throw new Error(gl.getShaderInfoLog(s)); gl.attachShader(p, s); }
    gl.linkProgram(p); if (!gl.getProgramParameter(p, gl.LINK_STATUS) && !gl.isContextLost()) throw new Error(gl.getProgramInfoLog(p));
    const u = {}; for (let i = 0; i < (gl.getProgramParameter(p, gl.ACTIVE_UNIFORMS) ?? 0); i++) { const n = gl.getActiveUniform(p, i).name; u[n] = gl.getUniformLocation(p, n); }
    return { p, u };
  }

  // Everything on the graphics card is made here, so it can be rebuilt after a driver reset.
  init() {
    const gl = this.gl, { scene, meshes, textures, terrain } = this.data;
    this.main = this.program(VS, FS); this.sky = this.program(SKY_VS, SKY); this.empty = gl.createVertexArray(); this.replaced = new Map(); this.meshes.length = this.cube + 1; this.spheres.length = this.cube + 1; this.pickProgram = this.program(VS, PICK); this.ground = this.program(GROUND_VS, FS); this.soilProgram = null; if (this.paintData) this.setPaint(this.paintData); this.groundPick = this.program(GROUND_VS, PICK);
    // Points and indices sit in one file, model after model. The marker cube goes at the end.
    const extra = new ArrayBuffer(8 * 16 + 36 * 4), f = new Float32Array(extra, 0, 32), ix = new Uint32Array(extra, 128, 36), base = meshes.byteLength;
    for (let i = 0; i < 8; i++) f.set(CUBE.slice(i * 3, i * 3 + 3), i * 4); ix.set(CUBE_I);
    Object.assign(this.meshes[this.cube], { vertex: base, index: base + 128 });
    const fill = (target) => { const b = gl.createBuffer(); gl.bindBuffer(target, b); gl.bufferData(target, base + extra.byteLength, gl.STATIC_DRAW); gl.bufferSubData(target, 0, new Uint8Array(meshes)); gl.bufferSubData(target, base, new Uint8Array(extra)); return b; };
    gl.bindVertexArray(null); this.vertexBuffer = fill(gl.ARRAY_BUFFER);
    this.vao = gl.createVertexArray(); gl.bindVertexArray(this.vao); this.indexBuffer = fill(gl.ELEMENT_ARRAY_BUFFER);
    this.instances = gl.createBuffer(); for (let l = 0; l < 7; l++) gl.enableVertexAttribArray(l); for (let l = 2; l < 7; l++) gl.vertexAttribDivisor(l, 1);
    gl.bindVertexArray(null);

    const bptc = gl.getExtension('EXT_texture_compression_bptc'), s3 = gl.getExtension('WEBGL_compressed_texture_s3tc_srgb');
    const formats = { BC7: bptc?.COMPRESSED_SRGB_ALPHA_BPTC_UNORM_EXT, BC1: s3?.COMPRESSED_SRGB_ALPHA_S3TC_DXT1_EXT, BC3: s3?.COMPRESSED_SRGB_ALPHA_S3TC_DXT5_EXT };
    this.formats = formats; this.textures = scene.textures.map((t) => {
      const format = formats[t.format]; if (!format) return null; const tex = gl.createTexture(); gl.bindTexture(gl.TEXTURE_2D, tex);
      gl.compressedTexImage2D(gl.TEXTURE_2D, 0, format, t.width, t.height, 0, new Uint8Array(textures, t.offset, t.size));
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR); return tex;
    });
    this.blank = gl.createTexture(); gl.bindTexture(gl.TEXTURE_2D, this.blank); gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, 1, 1, 0, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array([255, 255, 255, 255]));

    this.grids = (scene.terrain ?? []).map((g, k) => {
      const heights = terrain[k], n = g.size, tex = gl.createTexture(); gl.bindTexture(gl.TEXTURE_2D, tex);
      gl.texImage2D(gl.TEXTURE_2D, 0, gl.R32F, n, n, 0, gl.RED, gl.FLOAT, heights); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.NEAREST); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.NEAREST);
      const finer = scene.terrain.slice(0, k).map((f) => [f.x, f.z, f.x + (f.size - 1) * f.step, f.z + (f.size - 1) * f.step]), outer = scene.terrain[k + 1], idx = new Uint32Array(((n - 1) * (n - 1) + 4 * (n - 1)) * 6); let q = 0;
      for (let z = 0; z < n - 1; z++) for (let x = 0; x < n - 1; x++) {
        const a = z * n + x; if (Number.isNaN(heights[a] + heights[a + 1] + heights[a + n] + heights[a + n + 1])) continue;
        const wx = g.x + x * g.step, wz = g.z + z * g.step; if (finer.some((f) => wx >= f[0] && wx + g.step <= f[2] && wz >= f[1] && wz + g.step <= f[3])) continue;
        idx[q] = a; idx[q + 1] = a + n; idx[q + 2] = a + 1; idx[q + 3] = a + 1; idx[q + 4] = a + n; idx[q + 5] = a + n + 1; q += 6;
      }
      if (outer) for (let s = 0; s < 4; s++) for (let t = 0; t < n - 1; t++) {
        const at = (i) => [i, (n - 1) * n + i, i * n, i * n + n - 1][s], a = at(t), b = at(t + 1), c = n * n + s * n + t; if (Number.isNaN(heights[a] + heights[b])) continue; idx.set([a, b, c, b, c + 1, c], q); q += 6;
      }
      const vao = gl.createVertexArray(); gl.bindVertexArray(vao); gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, gl.createBuffer()); gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, idx.subarray(0, q), gl.STATIC_DRAW); gl.bindVertexArray(null);
      return { ...g, tex, vao, indices: q };
    });
    this.pickFbo = gl.createFramebuffer(); this.pickSize = '';
  }

  // A picture (canvas, image or bitmap) on the graphics card.
  picture(image) { const gl = this.gl, t = gl.createTexture(); gl.bindTexture(gl.TEXTURE_2D, t); gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, false); gl.texImage2D(gl.TEXTURE_2D, 0, gl.SRGB8_ALPHA8, gl.RGBA, gl.UNSIGNED_BYTE, image); gl.generateMipmap(gl.TEXTURE_2D); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR_MIPMAP_LINEAR); return t; }
  // Shows another picture, or a tint, in place of one of the map's textures. null shows the game's own again.
  replaceTexture(index, image, tint = null) { const old = this.replaced.get(index); if (old?.tex) this.gl.deleteTexture(old.tex); if (!image && !tint) this.replaced.delete(index); else this.replaced.set(index, { tex: image ? this.picture(image) : null, tint }); }
  // Adds a model of the user's own. vertices: x, y, z, u, v per point. sections: [{ start, count, image, colour }]. Returns its number, for an item's parts.
  addMesh({ name, vertices, indices, box, sections }) {
    const gl = this.gl, vbo = gl.createBuffer(), ibo = gl.createBuffer(); gl.bindVertexArray(this.vao); gl.bindBuffer(gl.ARRAY_BUFFER, vbo); gl.bufferData(gl.ARRAY_BUFFER, vertices, gl.STATIC_DRAW); gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, ibo); gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, indices, gl.STATIC_DRAW); gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, this.indexBuffer); gl.bindVertexArray(null);
    this.meshes.push({ name, box, vertex: 0, index: 0, own: { vbo, ibo }, sections: sections.map((s) => ({ start: s.start, count: s.count, tex: -1, picture: s.image ? this.picture(s.image) : null, colour: s.colour ?? [1, 1, 1] })) });
    this.spheres.push([(box[0] + box[3]) / 2, (box[1] + box[4]) / 2, (box[2] + box[5]) / 2, Math.hypot(box[3] - box[0], box[4] - box[1], box[5] - box[2]) / 2]); return this.meshes.length - 1;
  }
  compressed(t) { const gl = this.gl, format = this.formats[t.format]; if (!format) return null; const tex = gl.createTexture(); gl.bindTexture(gl.TEXTURE_2D, tex); gl.compressedTexImage2D(gl.TEXTURE_2D, 0, format, t.width, t.height, 0, t.data); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR); return tex; }
  // A model from another map (see shared/assets.js): points as in the map's own file.
  assetMesh({ name, box, vertices, indices, sections, textures }) {
    const gl = this.gl, vbo = gl.createBuffer(), ibo = gl.createBuffer(), tex = textures.map((t) => this.compressed(t)); gl.bindVertexArray(this.vao); gl.bindBuffer(gl.ARRAY_BUFFER, vbo); gl.bufferData(gl.ARRAY_BUFFER, vertices, gl.STATIC_DRAW); gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, ibo); gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, indices, gl.STATIC_DRAW); gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, this.indexBuffer); gl.bindVertexArray(null);
    return { name, box, vertex: 0, index: 0, own: { vbo, ibo, half: true, tex }, sections: sections.map((s) => ({ start: s.start, count: s.count, cut: s.cut, tex: -1, picture: tex[s.tex] ?? null, colour: tex[s.tex] ? [1, 1, 1] : [0.42, 0.40, 0.37] })) };
  }
  addAsset(asset) { const b = asset.box; this.meshes.push(this.assetMesh(asset)); this.spheres.push([(b[0] + b[3]) / 2, (b[1] + b[4]) / 2, (b[2] + b[5]) / 2, Math.hypot(b[3] - b[0], b[4] - b[1], b[5] - b[2]) / 2]); return this.meshes.length - 1; }
  // A small picture of one asset, on its own. Leaves the map's view as it was.
  snapshot(asset, size) {
    const gl = this.gl, m = this.assetMesh(asset), b = asset.box, c = [0, 1, 2].map((k) => (b[k] + b[k + 3]) / 2), r = Math.hypot(b[3] - b[0], b[4] - b[1], b[5] - b[2]) / 2 || 1, fov = 0.5, yaw = 0.7, pitch = -0.35, f = M.forward(yaw, pitch), d = r / Math.sin(fov / 2) * 0.93, pos = c.map((v, k) => v - f[k] * d), n = size * 2;
    const fbo = gl.createFramebuffer(), rb = [gl.RGBA8, gl.DEPTH_COMPONENT24].map((k, i) => { const x = gl.createRenderbuffer(); gl.bindRenderbuffer(gl.RENDERBUFFER, x); gl.renderbufferStorage(gl.RENDERBUFFER, k, n, n); gl.bindFramebuffer(gl.FRAMEBUFFER, fbo); gl.framebufferRenderbuffer(gl.FRAMEBUFFER, i ? gl.DEPTH_ATTACHMENT : gl.COLOR_ATTACHMENT0, gl.RENDERBUFFER, x); return x; }), look = this.look, index = this.meshes.length;
    gl.viewport(0, 0, n, n); gl.clearColor(0, 0, 0, 0); gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT); gl.enable(gl.DEPTH_TEST); gl.disable(gl.BLEND); gl.disable(gl.CULL_FACE); this.look = { ...LOOK, fogMax: 0 }; this.meshes.push(m);
    gl.bindBuffer(gl.ARRAY_BUFFER, this.instances); gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0, 0, 0]), gl.DYNAMIC_DRAW); const { p, u } = this.main; gl.useProgram(p); gl.uniformMatrix4fv(u.uVP, false, M.multiply(M.perspective(fov, 1, Math.max(0.01, d - r * 1.1), d + r * 1.1), M.lookDir(pos, yaw, pitch))); this.light(this.main, { pos }); gl.uniform4f(u.uBrush, 0, 0, 0, 0); this.drawObjects(this.main, [[index, 0, 1]]);
    const px = new Uint8Array(n * n * 4), out = new Uint8ClampedArray(n * n * 4); gl.readPixels(0, 0, n, n, gl.RGBA, gl.UNSIGNED_BYTE, px); for (let y = 0; y < n; y++) out.set(px.subarray((n - 1 - y) * n * 4, (n - y) * n * 4), y * n * 4);
    this.meshes.length = index; this.look = look; gl.bindVertexArray(null); gl.bindFramebuffer(gl.FRAMEBUFFER, null); gl.deleteFramebuffer(fbo); for (const x of rb) gl.deleteRenderbuffer(x); for (const t of m.own.tex) if (t) gl.deleteTexture(t); gl.deleteBuffer(m.own.vbo); gl.deleteBuffer(m.own.ibo);
    const big = new OffscreenCanvas(n, n), small = new OffscreenCanvas(size, size); big.getContext('2d').putImageData(new ImageData(out, n, n), 0, 0); small.getContext('2d').drawImage(big, 0, 0, size, size); return small;
  }
  // Heights in data.terrain[k] changed inside these rows and columns.
  updateGround(k, x0, z0, x1, z1) {
    const gl = this.gl, n = this.data.scene.terrain[k].size; x0 = Math.max(0, x0); z0 = Math.max(0, z0); x1 = Math.min(n - 1, x1); z1 = Math.min(n - 1, z1); if (x1 < x0 || z1 < z0) return;
    gl.bindTexture(gl.TEXTURE_2D, this.grids[k].tex); gl.pixelStorei(gl.UNPACK_ROW_LENGTH, n); gl.pixelStorei(gl.UNPACK_SKIP_PIXELS, x0); gl.pixelStorei(gl.UNPACK_SKIP_ROWS, z0); gl.texSubImage2D(gl.TEXTURE_2D, 0, x0, z0, x1 - x0 + 1, z1 - z0 + 1, gl.RED, gl.FLOAT, this.data.terrain[k]); for (const p of [gl.UNPACK_ROW_LENGTH, gl.UNPACK_SKIP_PIXELS, gl.UNPACK_SKIP_ROWS]) gl.pixelStorei(p, 0);
  }
  // See-through surfaces: [{ positions, indices, colour, alpha, lift }].
  setWalls(list) { this.setWater(list, 'walls'); } // the same see-through surfaces, for lines that stand on the ground
  setWater(list, key = 'water') {
    const gl = this.gl; for (const w of this[key] ?? []) { gl.deleteVertexArray(w.vao); gl.deleteBuffer(w.vbo); gl.deleteBuffer(w.ibo); }
    this[key] = list?.map((w) => { const vao = gl.createVertexArray(), vbo = gl.createBuffer(), ibo = gl.createBuffer(); gl.bindVertexArray(vao); gl.bindBuffer(gl.ARRAY_BUFFER, vbo); gl.bufferData(gl.ARRAY_BUFFER, w.positions, gl.STATIC_DRAW); gl.enableVertexAttribArray(0); gl.vertexAttribPointer(0, 3, gl.FLOAT, false, 12, 0); gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, ibo); gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, w.indices, gl.STATIC_DRAW); gl.bindVertexArray(null); return { ...w, vao, vbo, ibo, count: w.indices.length }; }) ?? null;
  }
  // The same light for everything in the view.
  light({ u }, camera) {
    const gl = this.gl, l = this.look, b = this.brush; gl.uniform3fv(u.uCam ?? null, camera.pos); gl.uniform3fv(u.uSun ?? null, l.sun); gl.uniform3fv(u.uSunColour ?? null, l.sunColour); gl.uniform3fv(u.uUp ?? null, l.up); gl.uniform3fv(u.uDown ?? null, l.down); gl.uniform3fv(u.uFogColour ?? null, l.fog); gl.uniform4f(u.uFog ?? null, l.fogScale, l.fogPower, l.fogStart, l.fogMax);
    gl.uniform3f(u.uTone ?? null, l.film ? this.canvas.height : l.exposure, l.contrast, l.saturation); gl.uniform3fv(u.uFilter ?? null, l.tint); gl.uniform1f(u.uAlpha ?? null, 1); gl.uniform4f(u.uFilm ?? null, l.film ? 1 : 0, l.hue, l.vignette, this.canvas.width); gl.uniform3fv(u.uBright ?? null, l.brightness); gl.uniform3fv(u.uContrasts ?? null, l.contrasts); gl.uniform3fv(u.uSats ?? null, l.saturations); gl.uniform4fv(u.uCurve ?? null, l.fogCurve); gl.uniform3fv(u.uLow ?? null, l.groundFog); gl.uniform4f(u.uBrush ?? null, b?.x ?? 0, b?.z ?? 0, b?.radius ?? 0, b?.inner ?? 0);
  }

  matrices(camera) {
    const vp = M.multiply(M.perspective((58 * Math.PI) / 180, this.canvas.width / this.canvas.height, 0.3, 14000), M.lookDir(camera.pos, camera.yaw, camera.pitch));
    return { vp, inv: M.invert(vp) };
  }

  // Collects what is on screen into one buffer. state(id): 0 normal, 1 selected, 2 changed.
  gather(vp, camera, layers, state) {
    const planes = []; for (const [a, s] of [[0, 1], [0, -1], [1, 1], [1, -1], [2, 1]]) { const p = [0, 1, 2, 3].map((c) => vp[c * 4 + 3] + s * vp[c * 4 + a]), l = Math.hypot(p[0], p[1], p[2]); planes.push(p.map((v) => v / l)); }
    const S = this.entrySphere, m = this.entryMatrix, out = this.batch, [cx, cy, cz] = camera.pos, draws = []; let w = 0;
    for (const [mesh, first, end] of this.spans) {
      if (this.meshes[mesh].helper && !this.showHelpers) continue; const start = w;
      next: for (let e = first; e < end; e++) {
        if (!layers[this.entryLayer[e]]) continue; const x = S[e * 4], y = S[e * 4 + 1], z = S[e * 4 + 2], r = S[e * 4 + 3];
        for (const p of planes) if (p[0] * x + p[1] * y + p[2] * z + p[3] < -r) continue next;
        const dx = x - cx, dy = y - cy, dz = z - cz; if (r * r * 90000 < dx * dx + dy * dy + dz * dz) continue; // smaller than about 2 pixels
        const at = w * 14; for (let k = 0; k < 12; k++) out[at + k] = m[e * 12 + k]; out[at + 12] = this.entryId[e]; out[at + 13] = state(this.entryId[e]); w++;
      }
      if (w > start) draws.push([mesh, start, w - start]);
    }
    this.drawn = w; return draws;
  }

  drawObjects({ u }, draws) {
    const gl = this.gl; gl.bindVertexArray(this.vao); gl.uniform1i(u.uTex ?? null, 0); gl.activeTexture(gl.TEXTURE0);
    for (const [mesh, start, count] of draws) {
      const m = this.meshes[mesh], own = m.own, stride = own && !own.half ? 20 : 16; gl.bindBuffer(gl.ARRAY_BUFFER, own?.vbo ?? this.vertexBuffer); gl.vertexAttribPointer(0, 3, gl.FLOAT, false, stride, m.vertex); gl.vertexAttribPointer(1, 2, stride === 20 ? gl.FLOAT : gl.HALF_FLOAT, false, stride, m.vertex + 12); if (own) gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, own.ibo);
      gl.bindBuffer(gl.ARRAY_BUFFER, this.instances); for (let l = 0; l < 4; l++) gl.vertexAttribPointer(2 + l, 3, gl.FLOAT, false, 56, start * 56 + l * 12); gl.vertexAttribPointer(6, 2, gl.FLOAT, false, 56, start * 56 + 48);
      for (const s of m.sections) {
        const other = this.replaced.get(s.tex), tex = s.picture ?? other?.tex ?? (s.tex >= 0 ? this.textures[s.tex] : null); gl.bindTexture(gl.TEXTURE_2D, tex ?? this.blank); gl.uniform1f(u.uCut ?? null, tex && s.cut ? 1 : 0);
        if (u.uTint) gl.uniform4fv(u.uTint, s.tex === -2 ? [1, 0.75, 0.1, 0] : own ? [...s.colour, tex ? 1 : 0] : tex ? [...(other?.tint ?? [1, 1, 1]), 1] : m.leafy ? [0.13, 0.2, 0.07, 0] : [0.42, 0.40, 0.37, 0]);
        gl.drawElementsInstanced(gl.TRIANGLES, s.count, gl.UNSIGNED_INT, m.index + s.start * 4, count);
      }
      if (own) gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, this.indexBuffer);
    }
  }

  // paint: { rasters: [{ x, z, step, w, h, data }], pictures: [base, first, second], tile }, or null. A picture is an image or a colour [r, g, b].
  setPaint(paint) {
    const gl = this.gl; this.paintData = paint; this.painted = null; if (!paint) return; this.soilProgram ??= this.program(GROUND_VS, SOIL_FS);
    const flat = (c) => { const t = gl.createTexture(); gl.bindTexture(gl.TEXTURE_2D, t); gl.texImage2D(gl.TEXTURE_2D, 0, gl.SRGB8_ALPHA8, 1, 1, 0, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array([...c, 255])); return t; };
    const pictures = paint.pictures.map((i) => { if (Array.isArray(i)) return flat(i); const t = this.picture(i); gl.bindTexture(gl.TEXTURE_2D, t); gl.generateMipmap(gl.TEXTURE_2D); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR_MIPMAP_LINEAR); for (const k of [gl.TEXTURE_WRAP_S, gl.TEXTURE_WRAP_T]) gl.texParameteri(gl.TEXTURE_2D, k, gl.REPEAT); return t; });
    const masks = [0, 1, 2].map((k) => { const r = paint.rasters[Math.min(k, paint.rasters.length - 1)], t = gl.createTexture(); gl.bindTexture(gl.TEXTURE_2D, t); gl.pixelStorei(gl.UNPACK_ALIGNMENT, 1); gl.texImage2D(gl.TEXTURE_2D, 0, gl.RG8, r.w, r.h, 0, gl.RG, gl.UNSIGNED_BYTE, r.data); gl.pixelStorei(gl.UNPACK_ALIGNMENT, 4); for (const q of [gl.TEXTURE_MIN_FILTER, gl.TEXTURE_MAG_FILTER]) gl.texParameteri(gl.TEXTURE_2D, q, gl.LINEAR); for (const q of [gl.TEXTURE_WRAP_S, gl.TEXTURE_WRAP_T]) gl.texParameteri(gl.TEXTURE_2D, q, gl.CLAMP_TO_EDGE); return { t, at: [r.x - r.step / 2, r.z - r.step / 2, r.w * r.step, r.h * r.step] }; });
    this.painted = { pictures, masks, tile: paint.tile ?? 4 };
  }
  drawGround(program, vp, camera) {
    const soil = this.painted && program === this.ground, { p, u } = soil ? this.soilProgram : program, gl = this.gl; gl.useProgram(p); if (soil) { this.painted.masks.forEach((m, k) => { gl.activeTexture(gl.TEXTURE3 + k); gl.bindTexture(gl.TEXTURE_2D, m.t); gl.uniform1i(u[`uP${k}`], 3 + k); gl.uniform4f(u[`uR${k}`], ...m.at); }); this.painted.pictures.forEach((t, k) => { gl.activeTexture(gl.TEXTURE6 + k); gl.bindTexture(gl.TEXTURE_2D, t); gl.uniform1i(u[`uS${k}`], 6 + k); }); gl.uniform1f(u.uTile, this.painted.tile); }
    gl.uniformMatrix4fv(u.uVP, false, vp); this.light({ u }, camera); gl.uniform4fv(u.uTint ?? null, this.soil); gl.uniform1f(u.uCut ?? null, 0); gl.uniform1i(u.uTex ?? null, 0); gl.uniform1i(u.uH, 1); gl.uniform1i(u.uOut, 2);
    gl.activeTexture(gl.TEXTURE0); gl.bindTexture(gl.TEXTURE_2D, this.blank);
    for (const [k, g] of this.grids.entries()) { const out = this.grids[k + 1] ?? g; gl.activeTexture(gl.TEXTURE2); gl.bindTexture(gl.TEXTURE_2D, out.tex); gl.uniform3f(u.uOutGrid, out.x, out.z, out.step); gl.activeTexture(gl.TEXTURE1); gl.bindTexture(gl.TEXTURE_2D, g.tex); gl.uniform3f(u.uGrid, g.x, g.z, g.step); gl.uniform1i(u.uN, g.size); gl.bindVertexArray(g.vao); gl.drawElements(gl.TRIANGLES, g.indices, gl.UNSIGNED_INT, 0); }
    gl.activeTexture(gl.TEXTURE0);
  }

  resize() {
    const dpr = Math.min(window.devicePixelRatio || 1, 1.5), w = Math.max(1, Math.round(this.canvas.clientWidth * dpr)), h = Math.max(1, Math.round(this.canvas.clientHeight * dpr));
    if (this.canvas.width !== w || this.canvas.height !== h) { this.canvas.width = w; this.canvas.height = h; }
  }

  draw(camera, layers, state) {
    const gl = this.gl; if (gl.isContextLost() || !this.data) return; this.resize();
    const { vp, inv } = this.matrices(camera), draws = this.gather(vp, camera, layers, state), l = this.look;
    gl.bindBuffer(gl.ARRAY_BUFFER, this.instances); gl.bufferData(gl.ARRAY_BUFFER, this.batch.subarray(0, this.drawn * 14), gl.DYNAMIC_DRAW);
    gl.bindFramebuffer(gl.FRAMEBUFFER, null); gl.viewport(0, 0, this.canvas.width, this.canvas.height); gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT); gl.enable(gl.DEPTH_TEST); gl.disable(gl.BLEND); gl.disable(gl.CULL_FACE);
    gl.disable(gl.DEPTH_TEST); gl.useProgram(this.sky.p); gl.uniformMatrix4fv(this.sky.u.uInv, false, inv); this.light(this.sky, camera); gl.uniform3fv(this.sky.u.uTop, l.skyTop); gl.uniform4f(this.sky.u.uPic, l.sky?.gain ?? 0, l.sky?.turn ?? 0, l.sky?.level ?? 0, 0); gl.uniform4f(this.sky.u.uEdge, l.sky?.from ?? 0, l.sky?.to ?? 1, l.sky?.bottom ?? 0, l.sky?.top ?? 1); gl.activeTexture(gl.TEXTURE0); gl.bindTexture(gl.TEXTURE_2D, l.sky?.tex ?? this.blank); gl.bindVertexArray(this.empty); gl.drawArrays(gl.TRIANGLES, 0, 3); gl.enable(gl.DEPTH_TEST);
    this.drawGround(this.ground, vp, camera);
    const { p, u } = this.main; gl.useProgram(p); gl.uniformMatrix4fv(u.uVP, false, vp); this.light(this.main, camera); gl.uniform4f(u.uBrush, 0, 0, 0, 0); this.drawObjects(this.main, draws);
    if (this.water?.length || this.walls?.length) {
      gl.enable(gl.BLEND); gl.blendFunc(gl.SRC_ALPHA, gl.ONE_MINUS_SRC_ALPHA); gl.depthMask(false); gl.bindTexture(gl.TEXTURE_2D, this.blank); gl.uniform1f(u.uCut, 0); gl.vertexAttrib2f(1, 0, 0); gl.vertexAttrib3f(2, 1, 0, 0); gl.vertexAttrib3f(3, 0, 1, 0); gl.vertexAttrib3f(4, 0, 0, 1); gl.vertexAttrib2f(6, 0, 0);
      for (const w of [...this.water ?? [], ...this.walls ?? []]) { gl.vertexAttrib3f(5, 0, w.lift ?? 0, 0); gl.uniform4f(u.uTint, ...w.colour, 0); gl.uniform1f(u.uAlpha, w.alpha ?? 0.7); gl.bindVertexArray(w.vao); gl.drawElements(gl.TRIANGLES, w.count, gl.UNSIGNED_INT, 0); }
      gl.depthMask(true); gl.disable(gl.BLEND);
    }
    gl.bindVertexArray(null);
  }

  // What is under a point on the canvas (CSS pixels): { id (or null for ground), point }.
  pick(camera, px, py, layers) {
    const gl = this.gl; if (gl.isContextLost() || !this.data) return null; this.resize(); const w = this.canvas.width, h = this.canvas.height;
    const x = Math.min(w - 1, Math.max(0, Math.floor((px / this.canvas.clientWidth) * w))), y = Math.min(h - 1, Math.max(0, h - 1 - Math.floor((py / this.canvas.clientHeight) * h)));
    gl.bindFramebuffer(gl.FRAMEBUFFER, this.pickFbo);
    if (this.pickSize !== `${w}x${h}`) {
      this.pickSize = `${w}x${h}`; const rb = (f, at) => { const r = gl.createRenderbuffer(); gl.bindRenderbuffer(gl.RENDERBUFFER, r); gl.renderbufferStorage(gl.RENDERBUFFER, f, w, h); gl.framebufferRenderbuffer(gl.FRAMEBUFFER, at, gl.RENDERBUFFER, r); return r; };
      for (const r of this.pickBuffers ?? []) gl.deleteRenderbuffer(r); this.pickBuffers = [rb(gl.RG32UI, gl.COLOR_ATTACHMENT0), rb(gl.DEPTH_COMPONENT24, gl.DEPTH_ATTACHMENT)];
    }
    const { vp, inv } = this.matrices(camera), draws = this.gather(vp, camera, layers, () => 0);
    gl.bindBuffer(gl.ARRAY_BUFFER, this.instances); gl.bufferData(gl.ARRAY_BUFFER, this.batch.subarray(0, this.drawn * 14), gl.DYNAMIC_DRAW);
    gl.viewport(0, 0, w, h); gl.enable(gl.SCISSOR_TEST); gl.scissor(x, y, 1, 1); gl.clearBufferuiv(gl.COLOR, 0, new Uint32Array(4)); gl.clearBufferfv(gl.DEPTH, 0, new Float32Array([1])); gl.enable(gl.DEPTH_TEST); gl.disable(gl.BLEND);
    // Ground first with id -1 + 1 = 0, but with a depth, so ground and sky differ.
    this.drawGround(this.groundPick, vp, camera);
    const { p, u } = this.pickProgram; gl.useProgram(p); gl.uniformMatrix4fv(u.uVP, false, vp); this.drawObjects(this.pickProgram, draws);
    const out = new Uint32Array(4); gl.readPixels(x, y, 1, 1, gl.RGBA_INTEGER, gl.UNSIGNED_INT, out);
    gl.disable(gl.SCISSOR_TEST); gl.bindFramebuffer(gl.FRAMEBUFFER, null); gl.bindVertexArray(null);
    if (!out[1]) return null; const depth = new Float32Array(new Uint32Array([out[1]]).buffer)[0];
    return { id: out[0] ? out[0] - 1 : null, point: M.transform(inv, [((x + 0.5) / w) * 2 - 1, ((y + 0.5) / h) * 2 - 1, depth * 2 - 1]) };
  }

  ray(camera, px, py) {
    const { inv } = this.matrices(camera), far = M.transform(inv, [(px / this.canvas.clientWidth) * 2 - 1, 1 - (py / this.canvas.clientHeight) * 2, 1]), d = far.map((v, i) => v - camera.pos[i]), l = Math.hypot(...d);
    return { o: camera.pos.slice(), d: d.map((v) => v / l) };
  }

  groundAt(x, z) {
    for (let k = 0; k < (this.data?.scene.terrain.length ?? 0); k++) {
      const g = this.data.scene.terrain[k], fx = (x - g.x) / g.step, fz = (z - g.z) / g.step, ix = Math.floor(fx), iz = Math.floor(fz); if (ix < 0 || iz < 0 || ix >= g.size - 1 || iz >= g.size - 1) continue;
      const h = this.data.terrain[k], a = iz * g.size + ix, tx = fx - ix, tz = fz - iz, v = (h[a] * (1 - tx) + h[a + 1] * tx) * (1 - tz) + (h[a + g.size] * (1 - tx) + h[a + g.size + 1] * tx) * tz; if (!Number.isNaN(v)) return v;
    }
    return null;
  }
}
