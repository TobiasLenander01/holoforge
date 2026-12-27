// node --test
import test from 'node:test';
import assert from 'node:assert/strict';
import { deflateSync } from 'node:zlib';
import { readSource, buildModel, readModel, simplify, ModelError, LIMITS } from '../shared/modelfile.js';
import { adjustPixels, textureEdit, texturesOfMesh, usageText, searchTextures, channelParts, meshesWithTexture } from '../shared/textures.js';

// ---- Small test files ----

export function png(w, h, pixel) {
  const crc = (b) => { let c = ~0; for (const x of b) { c ^= x; for (let k = 0; k < 8; k++) c = c & 1 ? c >>> 1 ^ 0xedb88320 : c >>> 1; } return ~c >>> 0; };
  const chunk = (type, data) => { const b = Buffer.concat([Buffer.from(type), data]), o = Buffer.alloc(b.length + 8); o.writeUInt32BE(data.length, 0); b.copy(o, 4); o.writeUInt32BE(crc(b), b.length + 4); return o; };
  const raw = Buffer.alloc((w * 3 + 1) * h); for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) raw.set(pixel(x, y), y * (w * 3 + 1) + 1 + x * 3);
  const head = Buffer.alloc(13); head.writeUInt32BE(w, 0); head.writeUInt32BE(h, 4); head[8] = 8; head[9] = 2;
  return new Uint8Array(Buffer.concat([Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]), chunk('IHDR', head), chunk('IDAT', deflateSync(raw)), chunk('IEND', Buffer.alloc(0))]));
}

// prims: [{positions, normals?, uvs?, indices, material}], materials and nodes as in glTF; pictures: byte arrays.
export function glb({ prims, materials = [], pictures = [], nodes = [{ mesh: 0 }], extra = {} }) {
  const parts = [], views = [], accessors = []; let at = 0;
  const view = (bytes) => { while (at % 4) { parts.push(Buffer.from([0])); at++; } views.push({ buffer: 0, byteOffset: at, byteLength: bytes.length }); parts.push(Buffer.from(bytes)); at += bytes.length; return views.length - 1; };
  const accessor = (array, type, width) => { accessors.push({ bufferView: view(new Uint8Array(array.buffer, array.byteOffset, array.byteLength)), componentType: array instanceof Float32Array ? 5126 : array instanceof Uint16Array ? 5123 : 5125, count: array.length / width, type }); return accessors.length - 1; };
  const primitives = prims.map((p) => ({ attributes: { POSITION: accessor(new Float32Array(p.positions), 'VEC3', 3), ...(p.normals && { NORMAL: accessor(new Float32Array(p.normals), 'VEC3', 3) }), ...(p.uvs && { TEXCOORD_0: accessor(new Float32Array(p.uvs), 'VEC2', 2) }) }, indices: accessor(new Uint16Array(p.indices), 'SCALAR', 1), material: p.material }));
  const images = pictures.map((b) => ({ bufferView: view(b), mimeType: 'image/png' }));
  while (at % 4) { parts.push(Buffer.from([0])); at++; }
  const json = { asset: { version: '2.0' }, scene: 0, scenes: [{ nodes: nodes.map((_, i) => i) }], nodes, meshes: [{ primitives }], materials, images, textures: images.map((_, i) => ({ source: i })), accessors, bufferViews: views, buffers: [{ byteLength: at }], ...extra };
  let text = Buffer.from(JSON.stringify(json)); text = Buffer.concat([text, Buffer.alloc((4 - text.length % 4) % 4, 32)]); const u32 = (...v) => { const b = Buffer.alloc(v.length * 4); v.forEach((x, i) => b.writeUInt32LE(x, i * 4)); return b; };
  return new Uint8Array(Buffer.concat([u32(0x46546c67, 2, 28 + text.length + at, text.length, 0x4e4f534a), text, u32(at, 0x004e4942), ...parts]));
}

export const checker = (w, a, b) => png(w, w, (x, y) => ((x * 8 / w | 0) + (y * 8 / w | 0)) % 2 ? a : b);

// 4 m wide, 3 m high, with its own corners per side.
export function pyramid(double = false) {
  const top = [0, 3, 0], c = [[-2, 0, 2], [2, 0, 2], [2, 0, -2], [-2, 0, -2]], positions = [], uvs = [], indices = [];
  for (let i = 0; i < 4; i++) { const n = positions.length / 3; positions.push(...c[i], ...c[(i + 1) % 4], ...top); uvs.push(0, 1, 1, 1, 0.5, 0); indices.push(n, n + 1, n + 2); }
  const n = positions.length / 3; positions.push(...c[0], ...c[3], ...c[2], ...c[1]); uvs.push(0, 0, 0, 1, 1, 1, 1, 0); indices.push(n, n + 1, n + 2, n, n + 2, n + 3);
  return glb({ prims: [{ positions, uvs, indices, material: 0 }], materials: [{ name: 'Stone', doubleSided: double, pbrMetallicRoughness: { baseColorTexture: { index: 0 }, metallicFactor: 0, roughnessFactor: 0.7 } }], pictures: [checker(256, [220, 170, 90], [120, 70, 40])] });
}

export function ball(rings, radius = 1, material = 0, move = [0, 0, 0]) {
  const positions = [], normals = [], uvs = [], indices = [];
  for (let y = 0; y <= rings; y++) for (let x = 0; x <= rings * 2; x++) { const a = y / rings * Math.PI, b = x / (rings * 2) * Math.PI * 2, n = [Math.sin(a) * Math.cos(b), Math.cos(a), -Math.sin(a) * Math.sin(b)]; normals.push(...n); positions.push(...n.map((v, k) => v * radius + move[k])); uvs.push(x / (rings * 2), y / rings); }
  const w = rings * 2 + 1; for (let y = 0; y < rings; y++) for (let x = 0; x < rings * 2; x++) { const a = y * w + x; indices.push(a, a + w, a + 1, a + 1, a + w, a + w + 1); }
  return { positions, normals, uvs, indices, material };
}

export const twoColours = () => glb({ prims: [ball(24, 1, 0), ball(16, 0.5, 1, [0, 1.4, 0])], materials: [{ name: 'Red metal', pbrMetallicRoughness: { baseColorFactor: [0.6, 0.02, 0.02, 1], metallicFactor: 1, roughnessFactor: 0.3 } }, { name: 'Checks', pbrMetallicRoughness: { baseColorTexture: { index: 0 }, metallicFactor: 0 } }], pictures: [checker(128, [40, 90, 200], [230, 230, 230])], nodes: [{ mesh: 0 }, { mesh: 0, translation: [4, 0, 0], scale: [-1, 1, 1] }] });

const build = (bytes, options) => { const r = buildModel(readSource([{ name: 'a.glb', bytes }]), options); return { ...r, model: readModel(r.bytes) }; };
const near = (a, b, e = 1e-4) => assert.ok(Math.abs(a - b) <= e, `${a} is not ${b}`);
const V = (s, i) => s.vertices.subarray(i * 12, i * 12 + 12);
const sub = (a, b) => [a[0] - b[0], a[1] - b[1], a[2] - b[2]], cross = (a, b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]], dot = (a, b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];

// Every triangle faces the way its normals say, and tangents follow the texture.
function sound(section, turned = 0.2, tangents = true) {
  const s = section; assert.ok(s.indices.length % 3 === 0); let checked = 0;
  for (let v = 0; v < s.vertices.length / 12; v++) { const a = V(s, v); near(Math.hypot(a[3], a[4], a[5]), 1, 1e-3); near(Math.hypot(a[6], a[7], a[8]), 1, 1e-3); near(dot([a[3], a[4], a[5]], [a[6], a[7], a[8]]), 0, 1e-3); assert.equal(Math.abs(a[9]), 1); }
  for (let i = 0; i < s.indices.length; i += 3) {
    const [a, b, c] = [0, 1, 2].map((k) => V(s, s.indices[i + k])), f = cross(sub(b, a), sub(c, a)), l = Math.hypot(...f); if (l < 1e-9) continue;
    const mean = [3, 4, 5].map((k) => a[k] + b[k] + c[k]), m = Math.hypot(...mean); assert.ok(dot(f, mean) / l / m > turned, 'a triangle faces the wrong way');
    const e1 = sub(b, a), e2 = sub(c, a), du1 = b[10] - a[10], dv1 = b[11] - a[11], du2 = c[10] - a[10], dv2 = c[11] - a[11], det = du1 * dv2 - du2 * dv1; if (Math.abs(det) < 1e-9 || l < 1e-3) continue; checked++; if (!tangents) continue;
    const T = [0, 1, 2].map((k) => (e1[k] * dv2 - e2[k] * dv1) / det), B = [0, 1, 2].map((k) => (e2[k] * du1 - e1[k] * du2) / det), t = [a[6], a[7], a[8]], bt = cross([a[3], a[4], a[5]], t).map((x) => x * a[9]);
    if (![a, b, c].some((q) => Math.abs(q[4]) > 0.97) && dot(T, T) > 1e-6) { assert.ok(dot(T, t) > -0.35 * Math.hypot(...T), 'tangent'); assert.ok(dot(B, bt) > -0.35 * Math.hypot(...B), 'side'); }
  }
  assert.ok(checked > 0);
}

test('textured pyramid', () => {
  const { model, images, report } = build(pyramid()); sound(model.lods[0][0], 0.5);
  assert.deepEqual(report.size, [4, 3, 4]); assert.equal(report.triangles, 6); assert.equal(images.length, 1); assert.equal(images[0].name, 'picture1.png');
  assert.deepEqual(model.box, [-2, 0, -2, 2, 3, 2]); assert.equal(model.materials[0].texture, 'picture1.png'); assert.equal(model.materials[0].rough, 0.7); assert.equal(model.lods.length, LIMITS.levels);
  assert.equal(model.lods[0][0].vertices.length / 12, 16); // flat sides keep their own corners
});

test('two materials, mirrored copy, levels', () => {
  const { model, report } = build(twoColours()); assert.equal(report.materials, 2); assert.equal(model.lods[0].length, 2);
  model.lods.forEach((lod, level) => lod.forEach((s) => sound(s, 0, level === 0)));
  assert.ok(report.levels[0] > report.levels[1] && report.levels[1] > report.levels[2] && report.levels[2] > report.levels[3], report.levels.join());
  near(model.materials[0].color[0], 0.7977, 1e-3); near(report.size[0], 6, 1e-3); near(report.size[1], 2.9, 1e-3); near(model.box[1], 0);
});

test('simplify keeps a ball round and closed', () => {
  const s = build(glb({ prims: [ball(40)], materials: [{}] })).model.lods[0][0], t = simplify(s, 600); assert.ok(t.length / 3 <= 620 && t.length / 3 > 300, `${t.length / 3}`);
  for (const v of t) { const a = V(s, v); near(Math.hypot(a[0], a[1] - 1, a[2]), 1, 1e-3); }
  const key = (v) => [0, 1, 2].map((k) => Math.round(V(s, v)[k] * 1e4) + 0).join(), edges = new Set(); for (let i = 0; i < t.length; i++) edges.add(key(t[i]) + '|' + key(t[i % 3 === 2 ? i - 2 : i + 1]));
  for (const e of edges) assert.ok(edges.has(e.split('|').reverse().join('|')), 'hole');
});

test('open double-sided surfaces get a back', () => {
  const plane = { positions: [0, 0, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0], uvs: [0, 1, 1, 1, 1, 0, 0, 0], indices: [0, 1, 2, 0, 2, 3], material: 0 };
  assert.equal(build(glb({ prims: [plane], materials: [{ doubleSided: true }] })).report.triangles, 4); assert.equal(build(glb({ prims: [plane], materials: [{}] })).report.triangles, 2);
  assert.equal(build(pyramid(true)).report.triangles, 6);
});

test('size, place and too detailed models', () => {
  assert.deepEqual(build(pyramid(), { scale: 0.5 }).report.size, [2, 1.5, 2]); assert.throws(() => build(pyramid(), { scale: 200 }), /metres long/);
  const big = build(glb({ prims: [ball(100)], materials: [{}] }), { wanted: 5000 }); assert.ok(big.report.triangles <= 5000); assert.match(big.report.notes.join(), /simplified/);
  const many = Array.from({ length: 9 }, (_, i) => ball(3, 1, i)); assert.throws(() => build(glb({ prims: many, materials: many.map(() => ({})) })), /9 materials/);
});

test('OBJ with materials', () => {
  const text = (s) => new TextEncoder().encode(s);
  const obj = text('mtllib my box.mtl\nv 0 0 0\nv 1 0 0\nv 1 1 0\nv 0 1 0\nv 0 0 -1\nv 1 0 -1\nvt 0 0\nvt 1 0\nvt 1 1\nvt 0 1\nusemtl front\nf 1/1 2/2 3/3 4/4\nusemtl floor\nf -2/1 -1/2 2/3 1/4\n');
  const mtl = text('newmtl front\nKd 1 1 1\nmap_Kd -s 1 1 1 pics\\Wall.PNG\nnewmtl floor\nKd 0.2 0.4 0.6\nNs 100\n'), files = [{ name: 'box.obj', bytes: obj }, { name: 'my box.mtl', bytes: mtl }, { name: 'wall.png', bytes: checker(16, [1, 2, 3], [9, 9, 9]) }];
  const source = readSource(files), r = buildModel(source), m = readModel(r.bytes); assert.equal(m.materials[0].texture, 'picture1.png'); assert.deepEqual(m.materials[1].color, [0.2, 0.4, 0.6]); assert.equal(m.name, 'box');
  for (const s of m.lods[0]) sound(s, 0.5); const low = [...Array(4)].map((_, i) => V(m.lods[0][0], i)).find((a) => a[0] < 0 && a[1] === 0); near(low[10], 0); near(low[11], 1); // the picture's bottom is at v = 1
  assert.match(buildModel(readSource([files[0]])).report.notes.join(), /missing/);
});

test('clear errors', () => {
  const plain = [ball(3)], bad = (extra, reg) => assert.throws(() => build(glb({ prims: plain, materials: [{}], extra })), (e) => e instanceof ModelError && reg.test(e.message));
  bad({ extensionsUsed: ['KHR_draco_mesh_compression'] }, /Draco/); bad({ extensionsRequired: ['EXT_meshopt_compression'] }, /compress/); bad({ bufferViews: [] }, /damaged/); bad({ meshes: [] }, /no surfaces/);
  assert.throws(() => readSource([{ name: 'a.glb', bytes: new Uint8Array(40) }]), /not a GLB/); assert.throws(() => readSource([{ name: 'a.gltf', bytes: new Uint8Array(4) }]), /one \.glb/); assert.throws(() => readSource([{ name: 'a.fbx', bytes: new Uint8Array(4) }]), /GLB or OBJ/); assert.throws(() => readModel(new Uint8Array(30)), /damaged/);
});

test('texture list and colours', () => {
  const section = { parameters: ['_CS', '_Normal'], maps: ['a', 'b'], ground: [2], meshes: [{ m: [[1, 1, 0, 0], [0, 0]] }, 0, { m: [[0, 2]], v: [1] }], list: [{ name: 'x/T_Wall_CS', channels: 'CCCS', role: 'color', uses: 2, maps: [0, 1] }, { name: 'x/T_Wall_NAM', channels: 'NNAM', role: 'normal', uses: 1 }, { name: 'x/T_Mud_C', channels: 'CCC', role: 'color', uses: 1, shared: true }] };
  assert.deepEqual(texturesOfMesh(section, 0).map((t) => [t.texture, t.materials]), [[0, [0, 1]], [1, [0]]]); assert.deepEqual(texturesOfMesh(section, 0, 1).map((t) => t.texture), [0]); assert.deepEqual(texturesOfMesh(section, 1), []);
  assert.equal(usageText(section, 0), 'Used by 2 models on this map, and on 2 other maps'); assert.equal(usageText(section, 2), 'Used by 1 model and the ground on this map, and may appear on other maps'); assert.deepEqual(meshesWithTexture(section, 1), [0, 2]);
  assert.deepEqual(searchTextures(section, 'wall'), [0, 1]); assert.deepEqual(channelParts(section.list[0]), [{ channels: 'RGB', holds: 'colour' }, { channels: 'A', holds: 'smoothness' }]); assert.deepEqual(channelParts(section.list[1]).map((p) => p.holds), ['bumps', 'close-up pattern or shadow', 'metal']);
  assert.equal(textureEdit({ adjust: { brightness: 1 } }), null); assert.deepEqual(textureEdit({ file: 'a.png', flipGreen: true }), { file: 'a.png', flipGreen: true });
  assert.deepEqual([...adjustPixels(new Uint8Array([200, 100, 50, 7]), { brightness: 1, contrast: 1, saturation: 0, tint: [1, 0.5, 1] })], [118, 59, 118, 7]);
});
