// Draws the game's own planet pictures of its planets. One graphics context serves every globe on the page.
const VS = '#version 300 es\nout vec2 p; void main(){ p=vec2(gl_VertexID==1?3.:-1.,gl_VertexID==2?3.:-1.); gl_Position=vec4(p,0.,1.); p*=1.18; }';
// The pictures are finished portraits: a disc with its light and shadow already painted in.
const FS = `#version 300 es
precision highp float; in vec2 p; uniform sampler2D uTex; uniform float uHas; uniform vec3 uGlow; out vec4 o;
void main(){ float r=length(p), lit=clamp(dot(normalize(vec3(p,.35)),normalize(vec3(-.55,.42,.62)))*.9+.35,0.,1.), g=exp(-max(r-1.,0.)*15.)*.55*lit;
  vec3 t=uHas>.5?texture(uTex,vec2(.5+p.x*.4715,.498-p.y*.4715)).rgb:vec3(.03,.035,.05)*(lit+.3); float a=smoothstep(1.,.985,r);
  vec3 c=pow(t,vec3(1./2.2))+uGlow*pow(clamp(r,0.,1.),9.)*.35*lit; o=vec4(c*a+uGlow*g*(1.-a),max(a,g*.6)); }`;

export class Planets {
  constructor(pictures, data) {
    const c = this.canvas = document.createElement('canvas'), gl = this.gl = c.getContext('webgl2', { premultipliedAlpha: true, alpha: true, antialias: false }); if (!gl) return;
    const p = this.p = gl.createProgram(); for (const [t, s] of [[gl.VERTEX_SHADER, VS], [gl.FRAGMENT_SHADER, FS]]) { const x = gl.createShader(t); gl.shaderSource(x, s); gl.compileShader(x); gl.attachShader(p, x); } gl.linkProgram(p); if (!gl.getProgramParameter(p, gl.LINK_STATUS)) throw new Error(gl.getProgramInfoLog(p));
    this.u = (n) => gl.getUniformLocation(p, n); gl.bindVertexArray(gl.createVertexArray());
    const b = gl.getExtension('EXT_texture_compression_bptc'), s = gl.getExtension('WEBGL_compressed_texture_s3tc_srgb'), formats = { BC7: b?.COMPRESSED_SRGB_ALPHA_BPTC_UNORM_EXT, BC1: s?.COMPRESSED_SRGB_ALPHA_S3TC_DXT1_EXT, BC3: s?.COMPRESSED_SRGB_ALPHA_S3TC_DXT5_EXT };
    this.tex = pictures.map((t) => { if (!formats[t.format]) return null; const x = gl.createTexture(); gl.bindTexture(gl.TEXTURE_2D, x); gl.compressedTexImage2D(gl.TEXTURE_2D, 0, formats[t.format], t.width, t.height, 0, new Uint8Array(data, t.offset, t.size)); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE); return x; });
  }
  // Draws one globe into a normal 2D canvas.
  draw(target, picture, glow = [0.45, 0.62, 0.9]) {
    const { gl } = this, dpr = Math.min(2, window.devicePixelRatio || 1), n = Math.max(1, Math.round(target.clientWidth * dpr)); if (!gl || gl.isContextLost() || n < 2) return;
    if (target.width !== n) target.width = target.height = n; if (this.canvas.width !== n) this.canvas.width = this.canvas.height = n;
    gl.viewport(0, 0, n, n); gl.clearColor(0, 0, 0, 0); gl.clear(gl.COLOR_BUFFER_BIT); gl.useProgram(this.p); const tex = this.tex[picture] ?? null; gl.bindTexture(gl.TEXTURE_2D, tex); gl.uniform1f(this.u('uHas'), tex ? 1 : 0); gl.uniform3fv(this.u('uGlow'), glow); gl.drawArrays(gl.TRIANGLES, 0, 3);
    const c = target.getContext('2d'); c.clearRect(0, 0, n, n); c.drawImage(this.canvas, 0, 0);
  }
}
