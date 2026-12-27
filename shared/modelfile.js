// Turns a GLB or OBJ file into the editor's own ".model" file. Plain code without page or Node parts, so it runs in both.
//
//   const source = readSource(files)                 files: [{name, bytes}], one .glb, or one .obj with its .mtl and pictures
//   const { bytes, images, report } = buildModel(source, { scale, pivot })
//   const model = readModel(bytes)                   what the page draws
//
// ".model": "BFMD", version 1, header length (uint32 each), JSON header padded with spaces to 4 bytes, then the data the header points to.
// A vertex is 12 floats: position 3, normal 3, tangent 4 (w = +1 or -1), texture position 2 (v grows downwards). Indexes are uint32, counter-clockwise from outside.

export const LIMITS = { triangles: 400000, wanted: 60000, materials: 8, vertices: 65000, size: 200, levels: 4 };
export const STRIDE = 48;
const MAGIC = 0x444d4642;

export class ModelError extends Error {}
const fail = (text) => { throw new ModelError(text); };
const base = (name) => decodeURIComponent(name.replaceAll('\\', '/')).split('/').pop();

// ---- Reading ----

export function readSource(files) {
  const main = files.find((f) => /\.(glb|obj)$/i.test(f.name));
  if (!main) fail(files.some((f) => /\.gltf$/i.test(f.name)) ? 'Save the model as one .glb file. A .gltf file keeps its data in other files.' : 'Choose a GLB or OBJ file.');
  const source = /\.glb$/i.test(main.name) ? readGlb(main.bytes) : readObj(main.bytes, files);
  if (!source.parts.some((p) => p.indices.length)) fail('This file holds no surfaces.');
  return { ...source, name: base(main.name).replace(/\.\w+$/, '') };
}

// {parts: [{material, positions, normals|null, uvs|null, indices}], materials: [...], images: [{name, bytes}], notes: [...]}
function readGlb(bytes) {
  const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
  if (bytes.length < 20 || view.getUint32(0, true) !== 0x46546c67) fail('This is not a GLB file.');
  if (view.getUint32(4, true) !== 2) fail('This GLB file is too old. Export it again as glTF 2.0.');
  let json = null, bin = null;
  for (let p = 12; p + 8 <= bytes.length;) { const n = view.getUint32(p, true), type = view.getUint32(p + 4, true), part = bytes.subarray(p + 8, p + 8 + n); if (type === 0x4e4f534a && !json) { try { json = JSON.parse(new TextDecoder().decode(part)); } catch { fail('This GLB file is damaged.'); } } else if (type === 0x004e4942 && !bin) bin = part; p += 8 + n; }
  if (!json) fail('This GLB file is damaged.');
  const notes = [], needs = json.extensionsRequired ?? [], uses = json.extensionsUsed ?? [];
  if ([...needs, ...uses].includes('KHR_draco_mesh_compression')) fail('This GLB file is compressed with Draco. Export it again without compression.');
  if (needs.includes('EXT_meshopt_compression')) fail('This GLB file is compressed. Export it again without compression.');
  const buffers = (json.buffers ?? []).map((b, i) => {
    if (b.uri === undefined) return i === 0 && bin ? bin : fail('This GLB file is damaged.');
    const m = /^data:[^,]*;base64,/.exec(b.uri); if (!m) fail('This GLB file keeps its data in other files. Export it as one file.');
    return Uint8Array.from(atob(b.uri.slice(m[0].length)), (c) => c.charCodeAt(0));
  });
  const viewOf = (i) => { const v = json.bufferViews?.[i], b = v && buffers[v.buffer]; if (!b || (v.byteOffset ?? 0) + v.byteLength > b.length) fail('This GLB file is damaged.'); return { data: b.subarray(v.byteOffset ?? 0, (v.byteOffset ?? 0) + v.byteLength), stride: v.byteStride ?? 0 }; };

  const TYPES = { 5120: [1, 'getInt8', 127], 5121: [1, 'getUint8', 255], 5122: [2, 'getInt16', 32767], 5123: [2, 'getUint16', 65535], 5125: [4, 'getUint32', 4294967295], 5126: [4, 'getFloat32', 1] };
  const fill = (out, count, width, type, viewIndex, offset, normal, place = (i) => i) => {
    const [size, get, max] = TYPES[type] ?? fail('This GLB file is damaged.'), { data, stride } = viewOf(viewIndex), step = stride || size * width, d = new DataView(data.buffer, data.byteOffset, data.byteLength);
    if (count > 0 && offset + step * (count - 1) + size * width > data.length) fail('This GLB file is damaged.');
    for (let i = 0; i < count; i++) for (let k = 0; k < width; k++) { const v = d[get](offset + i * step + k * size, true); out[place(i) * width + k] = normal ? Math.max(-1, v / max) : v; }
  };
  const accessor = (i, width, whole = false) => {
    const a = json.accessors?.[i]; if (!a || { SCALAR: 1, VEC2: 2, VEC3: 3, VEC4: 4 }[a.type] < width) fail('This GLB file is damaged.');
    const own = { SCALAR: 1, VEC2: 2, VEC3: 3, VEC4: 4 }[a.type], out = whole ? new Uint32Array(a.count * own) : new Float32Array(a.count * own), normal = !!a.normalized;
    if (a.bufferView !== undefined) fill(out, a.count, own, a.componentType, a.bufferView, a.byteOffset ?? 0, normal);
    if (a.sparse) { const at = new Uint32Array(a.sparse.count); fill(at, at.length, 1, a.sparse.indices.componentType, a.sparse.indices.bufferView, a.sparse.indices.byteOffset ?? 0, false); fill(out, at.length, own, a.componentType, a.sparse.values.bufferView, a.sparse.values.byteOffset ?? 0, normal, (k) => at[k]); }
    return out;
  };

  const images = [], imageIds = new Map();
  const image = (info) => {
    const t = info && json.textures?.[info.index]; if (!t) return null;
    const source = t.source ?? t.extensions?.EXT_texture_webp?.source ?? t.extensions?.KHR_texture_basisu?.source; if (source === undefined) return null;
    if (!imageIds.has(source)) {
      const im = json.images?.[source]; let data = null; if (im?.bufferView !== undefined) data = viewOf(im.bufferView).data; else { const m = /^data:[^,]*;base64,/.exec(im?.uri ?? ''); if (m) data = Uint8Array.from(atob(im.uri.slice(m[0].length)), (c) => c.charCodeAt(0)); }
      const kind = data && pictureKind(data); if (!kind) notes.push('A picture in the file could not be used. Only PNG and JPG work.');
      imageIds.set(source, kind ? images.push({ name: `picture${images.length + 1}.${kind}`, bytes: data.slice() }) - 1 : -1);
    }
    const id = imageIds.get(source); return id < 0 ? null : id;
  };
  const toSrgb = (v) => { const x = Math.max(0, Math.min(1, v)); return x <= 0.0031308 ? x * 12.92 : 1.055 * x ** (1 / 2.4) - 0.055; };
  const materials = [...(json.materials ?? []), {}].map((m, i) => {
    const p = m.pbrMetallicRoughness ?? {}, f = p.baseColorFactor ?? [1, 1, 1, 1], t = p.baseColorTexture?.extensions?.KHR_texture_transform;
    return { name: m.name ?? `Material ${i + 1}`, color: f.slice(0, 3).map(toSrgb), alpha: f[3], metal: p.metallicFactor ?? 1, rough: p.roughnessFactor ?? 1, surface: image(p.metallicRoughnessTexture), texture: image(p.baseColorTexture), normal: image(m.normalTexture), mode: m.alphaMode ?? 'OPAQUE', double: !!m.doubleSided, transform: t ? { offset: t.offset ?? [0, 0], scale: t.scale ?? [1, 1], rotation: t.rotation ?? 0 } : null, uv: t?.texCoord ?? p.baseColorTexture?.texCoord ?? 0 };
  });

  const parts = [], scene = json.scenes?.[json.scene ?? 0]; let skinned = false;
  const visit = (index, parent, depth) => {
    const n = json.nodes?.[index]; if (!n || depth > 64) return; const world = multiply(parent, n.matrix ?? compose(n.translation, n.rotation, n.scale)); if (n.skin !== undefined) skinned = true;
    for (const prim of json.meshes?.[n.mesh]?.primitives ?? []) {
      const mode = prim.mode ?? 4; if (mode < 4 || prim.attributes?.POSITION === undefined) continue;
      const material = prim.material ?? materials.length - 1, m = materials[material], positions = accessor(prim.attributes.POSITION, 3), count = positions.length / 3;
      const normals = prim.attributes.NORMAL !== undefined ? accessor(prim.attributes.NORMAL, 3) : null, uvName = `TEXCOORD_${m.uv}`; let uvs = prim.attributes[uvName] !== undefined ? accessor(prim.attributes[uvName], 2) : null;
      if (uvs && m.transform) { const { offset: [ox, oy], scale: [sx, sy], rotation: r } = m.transform, c = Math.cos(r), s = Math.sin(r); uvs = uvs.map((_, i, a) => { const u = a[i & ~1] * sx, v = a[i | 1] * sy; return i & 1 ? -s * u + c * v + oy : c * u + s * v + ox; }); }
      let list = prim.indices !== undefined ? accessor(prim.indices, 1, true) : Uint32Array.from({ length: count }, (_, i) => i);
      if (mode !== 4) { const t = []; for (let i = 2; i < list.length; i++) if (mode === 5) t.push(list[i - 2], list[i - 1 + (i & 1)], list[i - (i & 1)]); else t.push(list[0], list[i - 1], list[i]); list = Uint32Array.from(t); }
      for (const v of list) if (v >= count) fail('This GLB file is damaged.');
      parts.push(place({ material, positions, normals, uvs, indices: list }, world));
    }
    for (const c of n.children ?? []) visit(c, world, depth + 1);
  };
  const roots = scene?.nodes ?? (json.nodes ?? []).map((_, i) => i).filter((i) => !json.nodes.some((n) => n.children?.includes(i)));
  for (const r of roots) visit(r, IDENTITY, 0);
  if (skinned) notes.push('Bones and animation are left out. The model keeps its resting pose.');
  return { parts, materials, images, notes };
}

function readObj(bytes, files) {
  const text = (b) => new TextDecoder().decode(b), find = (name) => files.find((f) => f.name.toLowerCase().split(/[\\/]/).pop() === base(name).toLowerCase());
  const v = [], vt = [], vn = [], materials = [], byName = new Map(), images = [], notes = [], groups = new Map(); let current = null;
  const plain = (name) => ({ name, color: [0.8, 0.8, 0.8], alpha: 1, metal: 0, rough: 0.8, surface: null, texture: null, normal: null, mode: 'OPAQUE', double: false });
  const material = (name) => { if (!byName.has(name)) { byName.set(name, materials.length); materials.push(plain(name)); } return byName.get(name); };
  const image = (value) => {
    const name = value.replace(/^(?:-\w+\s+(?:[-\d.]+\s+|on\s+|off\s+)*)*/, '').trim(), f = find(name); if (!f) { notes.push(`The picture ${base(name)} is missing. Choose it together with the model.`); return null; }
    let i = images.findIndex((x) => x.from === f); if (i >= 0) return i; const kind = pictureKind(f.bytes); if (!kind) { notes.push(`The picture ${base(name)} could not be used. Only PNG and JPG work.`); return null; }
    return images.push({ name: `picture${images.length + 1}.${kind}`, bytes: f.bytes, from: f }) - 1;
  };
  const readMtl = (b) => {
    let m = null;
    for (const raw of text(b).split(/\r?\n/)) {
      const line = raw.trim(), k = line.split(/\s+/)[0].toLowerCase(), value = line.slice(k.length).trim(); if (!k || k[0] === '#') continue;
      if (k === 'newmtl') m = materials[material(value)]; else if (!m) continue;
      else if (k === 'kd') m.color = value.split(/\s+/).slice(0, 3).map(Number); else if (k === 'ns') m.rough = Math.max(0.05, Math.min(1, Math.sqrt(2 / (Number(value) + 2)))); else if (k === 'pr') m.rough = Number(value); else if (k === 'pm') m.metal = Number(value);
      else if (k === 'map_kd') { m.texture = image(value); if (m.texture !== null) m.color = [1, 1, 1]; } else if (k === 'map_bump' || k === 'bump' || k === 'norm') m.normal = image(value);
    }
  };
  // Continued lines end with a backslash.
  for (const raw of text(bytes).replace(/\\\r?\n/g, ' ').split(/\r?\n/)) {
    const line = raw.trim(); if (!line || line[0] === '#') continue; const p = line.split(/\s+/), k = p[0];
    if (k === 'v') v.push(+p[1], +p[2], +p[3]); else if (k === 'vt') vt.push(+p[1], 1 - (+p[2] || 0)); else if (k === 'vn') vn.push(+p[1], +p[2], +p[3]);
    else if (k === 'mtllib') { const f = find(line.slice(6).trim()); if (f) readMtl(f.bytes); else notes.push(`The file ${base(line.slice(6).trim())} is missing, so the model has no colours. Choose it together with the model.`); }
    else if (k === 'usemtl') current = material(line.slice(6).trim());
    else if (k === 'f') {
      if (current === null) current = material('Default'); if (!groups.has(current)) groups.set(current, []);
      const at = (s, list, width) => { const i = parseInt(s, 10); if (!i) return -1; const r = i < 0 ? list.length / width + i : i - 1; if (r < 0 || r * width >= list.length) fail('This OBJ file is damaged.'); return r; };
      const corners = p.slice(1).map((c) => { const [a, b, d] = c.split('/'); const q = at(a, v, 3); if (q < 0) fail('This OBJ file is damaged.'); return [q, b ? at(b, vt, 2) : -1, d ? at(d, vn, 3) : -1]; });
      for (let i = 2; i < corners.length; i++) groups.get(current).push(corners[0], corners[i - 1], corners[i]);
    }
  }
  if (v.some((x) => !Number.isFinite(x))) fail('This OBJ file is damaged.');
  const parts = [...groups].map(([m, list]) => {
    const n = list.length, positions = new Float32Array(n * 3), hasUv = list.some((c) => c[1] >= 0), hasNormal = list.every((c) => c[2] >= 0), uvs = hasUv ? new Float32Array(n * 2) : null, normals = hasNormal ? new Float32Array(n * 3) : null;
    list.forEach(([a, b, d], i) => { for (let k = 0; k < 3; k++) { positions[i * 3 + k] = v[a * 3 + k]; if (normals) normals[i * 3 + k] = vn[d * 3 + k]; } if (uvs && b >= 0) { uvs[i * 2] = vt[b * 2]; uvs[i * 2 + 1] = vt[b * 2 + 1]; } });
    return { material: m, positions, normals, uvs, indices: Uint32Array.from({ length: n }, (_, i) => i) };
  });
  return { parts, materials, images: images.map(({ name, bytes: b }) => ({ name, bytes: b })), notes };
}

const pictureKind = (b) => b[0] === 0x89 && b[1] === 0x50 && b[2] === 0x4e ? 'png' : b[0] === 0xff && b[1] === 0xd8 ? 'jpg' : null;

// Column-major 4x4, as in glTF.
const IDENTITY = [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1];
function multiply(a, b) { const o = new Array(16); for (let c = 0; c < 4; c++) for (let r = 0; r < 4; r++) o[c * 4 + r] = a[r] * b[c * 4] + a[4 + r] * b[c * 4 + 1] + a[8 + r] * b[c * 4 + 2] + a[12 + r] * b[c * 4 + 3]; return o; }
function compose([x, y, z] = [0, 0, 0], [i, j, k, w] = [0, 0, 0, 1], [a, b, c] = [1, 1, 1]) {
  return [(1 - 2 * (j * j + k * k)) * a, 2 * (i * j + k * w) * a, 2 * (i * k - j * w) * a, 0, 2 * (i * j - k * w) * b, (1 - 2 * (i * i + k * k)) * b, 2 * (j * k + i * w) * b, 0, 2 * (i * k + j * w) * c, 2 * (j * k - i * w) * c, (1 - 2 * (i * i + j * j)) * c, 0, x, y, z, 1];
}
function place(part, m) {
  const p = part.positions, n = part.normals, det = m[0] * (m[5] * m[10] - m[6] * m[9]) - m[4] * (m[1] * m[10] - m[2] * m[9]) + m[8] * (m[1] * m[6] - m[2] * m[5]);
  for (let i = 0; i < p.length; i += 3) { const [x, y, z] = [p[i], p[i + 1], p[i + 2]]; for (let k = 0; k < 3; k++) p[i + k] = m[k] * x + m[4 + k] * y + m[8 + k] * z + m[12 + k]; }
  if (n) {
    // Normals turn with the inverse transpose; its cofactors are enough because they are made unit length later.
    const c = [m[5] * m[10] - m[6] * m[9], m[6] * m[8] - m[4] * m[10], m[4] * m[9] - m[5] * m[8], m[2] * m[9] - m[1] * m[10], m[0] * m[10] - m[2] * m[8], m[1] * m[8] - m[0] * m[9], m[1] * m[6] - m[2] * m[5], m[2] * m[4] - m[0] * m[6], m[0] * m[5] - m[1] * m[4]], s = Math.sign(det) || 1;
    for (let i = 0; i < n.length; i += 3) { const [x, y, z] = [n[i] * s, n[i + 1] * s, n[i + 2] * s]; for (let k = 0; k < 3; k++) n[i + k] = c[k] * x + c[3 + k] * y + c[6 + k] * z; }
  }
  if (det < 0) { const t = part.indices; for (let i = 0; i < t.length; i += 3) [t[i + 1], t[i + 2]] = [t[i + 2], t[i + 1]]; }
  return part;
}

// ---- Building ----

const CREASE = Math.cos(40 * Math.PI / 180);

// pivot: 'bottom' puts the model's bottom centre at its origin, 'keep' leaves it as in the file. scale: 1 unit of the file in metres.
export function buildModel(source, { scale = 1, pivot = 'bottom', wanted = LIMITS.wanted } = {}) {
  const notes = [...new Set(source.notes)], groups = new Map(); let triangles = 0;
  for (const p of source.parts) { if (!p.indices.length) continue; if (!groups.has(p.material)) groups.set(p.material, []); groups.get(p.material).push(p); triangles += p.indices.length / 3; }
  if (triangles > LIMITS.triangles) fail(`This model has ${triangles.toLocaleString('en')} triangles. The most that works is ${LIMITS.triangles.toLocaleString('en')}. Simplify it in your 3D program first.`);
  if (groups.size > LIMITS.materials) fail(`This model has ${groups.size} materials. The most that works is ${LIMITS.materials}. Join some of them in your 3D program first.`);
  if (!(scale > 0) || !Number.isFinite(scale)) fail('The size is not valid.');

  const box = [Infinity, Infinity, Infinity, -Infinity, -Infinity, -Infinity];
  for (const list of groups.values()) for (const p of list) for (let i = 0; i < p.indices.length; i++) for (let k = 0; k < 3; k++) { const x = p.positions[p.indices[i] * 3 + k] * scale; if (!Number.isFinite(x)) fail('This file is damaged: it holds points without a place.'); if (x < box[k]) box[k] = x; if (x > box[k + 3]) box[k + 3] = x; }
  const size = [0, 1, 2].map((k) => box[k + 3] - box[k]), largest = Math.max(...size);
  if (!(largest > 0)) fail('This model has no size.');
  if (largest > LIMITS.size) fail(`This model is ${Math.round(largest)} metres long. The most that works is ${LIMITS.size} metres. Choose a smaller size.`);
  const shift = pivot === 'keep' ? [0, 0, 0] : [-(box[0] + box[3]) / 2, -box[1], -(box[2] + box[5]) / 2];
  for (let k = 0; k < 6; k++) box[k] += shift[k % 3];
  if (Math.max(...box.map(Math.abs)) > LIMITS.size) fail('This model lies too far from its origin. Let the editor centre it.');

  const materials = [], lods = Array.from({ length: LIMITS.levels }, () => []), images = [], imageIds = new Map(), ratio = Math.min(1, wanted / triangles); let cut = false, clear = false, noUv = false;
  const picture = (i) => { if (i === null || i === undefined) return null; if (!imageIds.has(i)) { imageIds.set(i, source.images[i].name); images.push(source.images[i]); } return imageIds.get(i); };
  for (const [id, list] of groups) {
    const m = source.materials[id]; cut ||= m.mode === 'MASK'; clear ||= m.mode === 'BLEND'; if (m.texture !== null && list.some((p) => !p.uvs)) noUv = true;
    let mesh = weld(list, scale, shift); if (!mesh.indices.length) continue;
    if (m.double && isOpen(mesh)) mesh = doubled(mesh);
    let first = ratio < 1 ? simplify(mesh, Math.max(12, Math.floor(mesh.indices.length / 3 * ratio))) : mesh.indices, target = first.length / 3;
    // Each part must fit 16-bit indexes.
    while (new Set(first).size > LIMITS.vertices) { target = Math.floor(target * 0.7); const next = simplify(mesh, target); if (next.length > first.length * 0.9) fail(`The part ${m.name} is too detailed. Simplify it in your 3D program first.`); first = next; }
    const material = materials.push({ name: m.name, color: m.color.map((v) => +(+v || 0).toFixed(4)), metal: +m.metal.toFixed(3), rough: +m.rough.toFixed(3), texture: picture(m.texture), normal: picture(m.normal), surface: picture(m.surface) }) - 1; let last = first;
    lods.forEach((lod, level) => { const goal = Math.max(8, Math.round(first.length / 3 * [1, 0.45, 0.18, 0.06][level])), list = level === 0 ? first : goal < last.length / 3 ? simplify({ ...mesh, indices: last }, goal) : last; last = list; lod.push({ material, ...compact(mesh.vertices, list) }); });
  }
  if (!materials.length) fail('This model has no size.');
  if (cut || clear) notes.push('See-through and cut-out parts will look solid in the game.');
  if (noUv) notes.push('Some parts have a picture but no texture positions, so the picture will not show correctly.');
  const shown = lods[0].reduce((n, s) => n + s.indices.length / 3, 0); if (ratio < 1) notes.push(`The model was simplified from ${triangles.toLocaleString('en')} to ${shown.toLocaleString('en')} triangles.`);
  if (largest < 0.05) notes.push('This model is smaller than 5 centimetres. Check its size.'); else if (largest > 60) notes.push('This model is longer than 60 metres. The game stores points of such large models less exactly, so fine details can shift by a few centimetres.');

  let at = 0; const chunks = [], add = (array) => { const start = at; chunks.push([start, array]); at += array.byteLength; return start; };
  const header = { name: source.name, box: box.map((v) => +v.toFixed(5)), materials, lods: lods.map((lod) => lod.map((s) => ({ material: s.material, vertices: s.vertices.length / 12, vertex: add(s.vertices), indices: s.indices.length, index: add(s.indices) }))) };
  let head = new TextEncoder().encode(JSON.stringify(header)); const padded = new Uint8Array(Math.ceil(head.length / 4) * 4).fill(32); padded.set(head); head = padded;
  const bytes = new Uint8Array(12 + head.length + at), v = new DataView(bytes.buffer); v.setUint32(0, MAGIC, true); v.setUint32(4, 1, true); v.setUint32(8, head.length, true); bytes.set(head, 12);
  for (const [start, a] of chunks) bytes.set(new Uint8Array(a.buffer, a.byteOffset, a.byteLength), 12 + head.length + start);
  return { bytes, images, report: { name: source.name, size: size.map((x) => +x.toFixed(3)), triangles: shown, sourceTriangles: triangles, materials: materials.length, levels: lods.map((l) => l.reduce((n, s) => n + s.indices.length / 3, 0)), notes } };
}

export function readModel(bytes) {
  const v = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength); if (bytes.length < 12 || v.getUint32(0, true) !== MAGIC || v.getUint32(4, true) !== 1) fail('This model file is damaged. Import the model again.');
  const n = v.getUint32(8, true), header = JSON.parse(new TextDecoder().decode(bytes.subarray(12, 12 + n))), data = bytes.slice(12 + n).buffer;
  return { ...header, lods: header.lods.map((lod) => lod.map((s) => ({ material: s.material, vertices: new Float32Array(data, s.vertex, s.vertices * 12), indices: new Uint32Array(data, s.index, s.indices) }))) };
}

const cross = (a, b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];
const dot = (a, b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
const unit = (a) => { const l = Math.hypot(a[0], a[1], a[2]); return l > 1e-20 ? [a[0] / l, a[1] / l, a[2] / l] : null; };

// Numbers equal rows of a float array, so that shared points are found.
function numberRows(rows, width) {
  const n = rows.length / width, bits = new Uint32Array(rows.buffer, rows.byteOffset, rows.length), size = 2 ** Math.ceil(Math.log2(n * 2 + 2)), table = new Int32Array(size).fill(-1), ids = new Uint32Array(n), firsts = [];
  for (let i = 0; i < rows.length; i++) if (rows[i] === 0) rows[i] = 0; // -0 -> 0
  for (let i = 0; i < n; i++) {
    let h = 2166136261; for (let k = 0; k < width; k++) h = Math.imul(h ^ bits[i * width + k], 16777619) ^ (h >>> 15); h = (h >>> 0) & (size - 1);
    for (;;) { const f = table[h]; if (f < 0) { table[h] = firsts.length; ids[i] = firsts.length; firsts.push(i); break; } let same = true; for (let k = 0; k < width && same; k++) same = bits[firsts[f] * width + k] === bits[i * width + k]; if (same) { ids[i] = f; break; } h = (h + 1) & (size - 1); }
  }
  return { ids, firsts };
}

// One mesh from all pieces of a material: metres, unit normals (made when missing), tangents, shared vertices.
function weld(list, scale, shift) {
  const total = list.reduce((n, p) => n + p.indices.length, 0), points = new Float32Array(total * 3); let c = 0;
  for (const p of list) for (const i of p.indices) { for (let k = 0; k < 3; k++) points[c * 3 + k] = p.positions[i * 3 + k] * scale + shift[k]; c++; }
  const corner = (i) => [points[i * 3], points[i * 3 + 1], points[i * 3 + 2]], minus = (a, b) => [a[0] - b[0], a[1] - b[1], a[2] - b[2]];
  const faces = new Array(total / 3); for (let t = 0; t < faces.length; t++) { const a = corner(t * 3); faces[t] = cross(minus(corner(t * 3 + 1), a), minus(corner(t * 3 + 2), a)); }
  const { ids } = numberRows(points, 3); let around = null; // corners at each point, only needed to make normals
  const makeNormal = (i) => {
    if (!around) { around = []; for (let q = 0; q < total; q++) (around[ids[q]] ??= []).push(q); }
    const own = unit(faces[(i / 3) | 0]); if (!own) return [0, 1, 0]; const sum = [0, 0, 0];
    for (const q of around[ids[i]]) { const f = faces[(q / 3) | 0], u = unit(f); if (u && dot(u, own) > CREASE) { sum[0] += f[0]; sum[1] += f[1]; sum[2] += f[2]; } }
    return unit(sum) ?? own;
  };
  const rows = new Float32Array(total * 9), us = new Array(total), good = []; c = 0; // position, normal, uv, side
  for (const p of list) for (let t = 0; t < p.indices.length; t += 3, c += 3) {
    const uv = [0, 1, 2].map((k) => p.uvs ? [p.uvs[p.indices[t + k] * 2], p.uvs[p.indices[t + k] * 2 + 1]] : null), a = corner(c), e1 = minus(corner(c + 1), a), e2 = minus(corner(c + 2), a);
    if (!(Math.hypot(...faces[c / 3]) > 1e-6 * Math.max(dot(e1, e1), dot(e2, e2)))) continue; good.push(c, c + 1, c + 2);
    if (!p.uvs || uv.some((q) => !Number.isFinite(q[0] + q[1]))) { const f = faces[c / 3].map(Math.abs), axis = f[0] > f[1] && f[0] > f[2] ? [2, 1] : f[1] > f[2] ? [0, 2] : [0, 1]; for (let k = 0; k < 3; k++) { const q = corner(c + k); uv[k] = [q[axis[0]], -q[axis[1]]]; } } // no texture positions: 1 metre per picture
    const du1 = uv[1][0] - uv[0][0], dv1 = uv[1][1] - uv[0][1], du2 = uv[2][0] - uv[0][0], dv2 = uv[2][1] - uv[0][1], det = du1 * dv2 - du2 * dv1, s = det < 0 ? -1 : 1;
    const along = Math.abs(det) > 1e-14 ? [0, 1, 2].map((k) => (e1[k] * dv2 - e2[k] * dv1) * s) : null; // direction of growing u, longer for larger triangles
    for (let k = 0; k < 3; k++) {
      const i = p.indices[t + k], n = (p.normals && unit([p.normals[i * 3], p.normals[i * 3 + 1], p.normals[i * 3 + 2]])) || makeNormal(c + k);
      rows.set([...corner(c + k), ...n, ...uv[k], s], (c + k) * 9); us[c + k] = along;
    }
  }
  // Mirrored texture positions get their own vertices: the side is part of the row.
  const { ids: vertexIds, firsts } = numberRows(rows, 9), n = firsts.length, tangents = new Float64Array(n * 3);
  for (const i of good) if (us[i]) for (let k = 0; k < 3; k++) tangents[vertexIds[i] * 3 + k] += us[i][k];
  const vertices = new Float32Array(n * 12);
  for (let v = 0; v < n; v++) {
    const r = firsts[v] * 9, normal = [rows[r + 3], rows[r + 4], rows[r + 5]], t = [tangents[v * 3], tangents[v * 3 + 1], tangents[v * 3 + 2]], d = dot(normal, t);
    const flat = unit([t[0] - normal[0] * d, t[1] - normal[1] * d, t[2] - normal[2] * d]) ?? unit(cross(normal, Math.abs(normal[1]) < 0.9 ? [0, 1, 0] : [1, 0, 0])) ?? [1, 0, 0];
    // The fourth number says on which side of normal x tangent v grows. The triangles are counter-clockwise, so it is the sign of their texture area.
    vertices.set([rows[r], rows[r + 1], rows[r + 2], ...normal, ...flat, rows[r + 8] || 1, rows[r + 6], rows[r + 7]], v * 12);
  }
  return compact(vertices, Uint32Array.from(good, (i) => vertexIds[i]).filter((_, i, a) => { const t = i - i % 3; return a[t] !== a[t + 1] && a[t + 1] !== a[t + 2] && a[t] !== a[t + 2]; }));
}

function compact(vertices, indices) {
  const map = new Int32Array(vertices.length / 12).fill(-1), order = []; const list = new Uint32Array(indices.length);
  for (let i = 0; i < indices.length; i++) { const v = indices[i]; if (map[v] < 0) { map[v] = order.length; order.push(v); } list[i] = map[v]; }
  const out = new Float32Array(order.length * 12); order.forEach((v, i) => out.set(vertices.subarray(v * 12, v * 12 + 12), i * 12));
  return { vertices: out, indices: list };
}

// Points that lie on the same spot, give or take a millionth of the model's reach.
function pointIds({ vertices }) {
  const n = vertices.length / 12, p = new Float32Array(n * 3); let far = 0; for (let i = 0; i < n; i++) for (let k = 0; k < 3; k++) far = Math.max(far, Math.abs(vertices[i * 12 + k]));
  const grid = far * 2e-6 || 1; for (let i = 0; i < n; i++) for (let k = 0; k < 3; k++) p[i * 3 + k] = Math.round(vertices[i * 12 + k] / grid); return numberRows(p, 3);
}
function isOpen(mesh) { const { ids } = pointIds(mesh), seen = new Set(), n = ids.length, t = mesh.indices; for (let i = 0; i < t.length; i++) seen.add(ids[t[i]] * n + ids[t[i % 3 === 2 ? i - 2 : i + 1]]); for (const e of seen) if (!seen.has(e % n * n + Math.floor(e / n))) return true; return false; }
function doubled({ vertices, indices }) {
  const n = vertices.length / 12, v = new Float32Array(vertices.length * 2), t = new Uint32Array(indices.length * 2); v.set(vertices); v.set(vertices, vertices.length); t.set(indices);
  for (let i = n; i < n * 2; i++) { for (let k = 3; k < 6; k++) v[i * 12 + k] *= -1; v[i * 12 + 9] *= -1; } for (let i = 0; i < indices.length; i += 3) { t[indices.length + i] = indices[i] + n; t[indices.length + i + 1] = indices[i + 2] + n; t[indices.length + i + 2] = indices[i + 1] + n; }
  return { vertices: v, indices: t };
}

// Removes the least visible edges until about `target` triangles are left. Points only move onto a neighbour, so normals and texture positions stay right,
// and only along open edges and texture seams, so no holes appear.
export function simplify(mesh, target) {
  const { vertices } = mesh, { ids, firsts } = pointIds(mesh), n = firsts.length; let t = Uint32Array.from(mesh.indices);
  const X = (p, k) => vertices[firsts[p] * 12 + k], Q = new Float64Array(n * 10);
  const plane = (p, a, b, c, d, w) => { const q = p * 10; Q[q] += w * a * a; Q[q + 1] += w * a * b; Q[q + 2] += w * a * c; Q[q + 3] += w * a * d; Q[q + 4] += w * b * b; Q[q + 5] += w * b * c; Q[q + 6] += w * b * d; Q[q + 7] += w * c * c; Q[q + 8] += w * c * d; Q[q + 9] += w * d * d; };
  const cost = (q, x, y, z) => { const i = q * 10; return Q[i] * x * x + 2 * Q[i + 1] * x * y + 2 * Q[i + 2] * x * z + 2 * Q[i + 3] * x + Q[i + 4] * y * y + 2 * Q[i + 5] * y * z + 2 * Q[i + 6] * y + Q[i + 7] * z * z + 2 * Q[i + 8] * z + Q[i + 9]; };
  const edgesOf = () => { const m = new Map(); for (let i = 0; i < t.length; i++) { const a = ids[t[i]], b = ids[t[i % 3 === 2 ? i - 2 : i + 1]]; m.set(a * n + b, (m.get(a * n + b) ?? 0) + 1); } return m; };
  const at = (p) => [X(p, 0), X(p, 1), X(p, 2)], normalOf = (a, b, c) => cross([b[0] - a[0], b[1] - a[1], b[2] - a[2]], [c[0] - a[0], c[1] - a[1], c[2] - a[2]]);
  let edges = edgesOf();
  for (let i = 0; i < t.length; i += 3) {
    const [a, b, c] = [ids[t[i]], ids[t[i + 1]], ids[t[i + 2]]], f = normalOf(at(a), at(b), at(c)), u = unit(f); if (!u) continue; const area = Math.hypot(...f) / 2, o = at(a);
    for (const p of [a, b, c]) plane(p, ...u, -dot(u, o), area / 3);
    for (const [p, q] of [[a, b], [b, c], [c, a]]) if (!edges.has(q * n + p)) { const A = at(p), B = at(q), e = [B[0] - A[0], B[1] - A[1], B[2] - A[2]], w = unit(cross(e, u)); if (w) for (const x of [p, q]) plane(x, ...w, -dot(w, A), dot(e, e) * 2); }
  }
  for (let pass = 0; pass < 60 && t.length / 3 > target; pass++) {
    // Triangles around each point.
    const start = new Uint32Array(n + 1); for (const v of t) start[ids[v] + 1]++; for (let i = 0; i < n; i++) start[i + 1] += start[i]; const fill = start.slice(), touch = new Uint32Array(t.length); for (let i = 0; i < t.length; i++) touch[fill[ids[t[i]]]++] = i;
    const open = new Uint8Array(n); for (const e of edges.keys()) { const a = Math.floor(e / n), b = e % n; if (!edges.has(b * n + a)) open[a] = open[b] = 1; }
    const moves = []; for (const e of edges.keys()) { const a = Math.floor(e / n), b = e % n, single = !edges.has(b * n + a); if (a === b) continue; for (const [p, q] of single ? [[a, b], [b, a]] : [[a, b]]) if (!open[p] || single) moves.push([cost(p, ...at(q)) + cost(q, ...at(q)) + 1e-12 * dot(at(q), at(q)), p, q]); }
    moves.sort((x, y) => x[0] - y[0]); const busy = new Uint8Array(n), to = new Map(); let left = t.length / 3, done = 0;
    for (const [, p, q] of moves) {
      if (left <= target) break; if (busy[p] || busy[q]) continue;
      // Every vertex at p needs one at q in the same surface patch.
      const mates = new Map(), all = new Set(); let gone = 0, ok = true;
      for (let i = start[p]; i < start[p + 1]; i++) { const c = touch[i], f = c - c % 3; all.add(t[c]); let has = false; for (let k = 0; k < 3; k++) if (ids[t[f + k]] === q) { mates.set(t[c], t[f + k]); has = true; } if (has) gone++; }
      if (mates.size !== all.size) continue;
      for (let i = start[p]; i < start[p + 1] && ok; i++) {
        const c = touch[i], f = c - c % 3, now = [0, 1, 2].map((k) => ids[t[f + k]]); if (now.includes(q)) continue;
        const before = normalOf(...now.map(at)), after = normalOf(...now.map((x) => at(x === p ? q : x))), size = Math.hypot(...after), l = Math.hypot(...before) * size; if (!(dot(before, after) > 0.25 * l) || l === 0) { ok = false; continue; }
        const n = [0, 0, 0]; for (let k = 0; k < 3; k++) { const v = mates.get(t[f + k]) ?? t[f + k]; for (let j = 0; j < 3; j++) n[j] += vertices[v * 12 + 3 + j]; } if (dot(after, n) < 0.2 * size) ok = false; // still facing where its light comes from
      }
      if (!ok) continue;
      for (const [a, b] of mates) to.set(a, b); for (let k = 0; k < 10; k++) Q[q * 10 + k] += Q[p * 10 + k]; left -= gone; done++;
      for (const x of [p, q]) for (let i = start[x]; i < start[x + 1]; i++) { const f = touch[i] - touch[i] % 3; for (let k = 0; k < 3; k++) busy[ids[t[f + k]]] = 1; }
    }
    if (!done) break;
    const next = []; for (let i = 0; i < t.length; i += 3) { const v = [0, 1, 2].map((k) => to.get(t[i + k]) ?? t[i + k]), p = v.map((x) => ids[x]); if (p[0] !== p[1] && p[1] !== p[2] && p[0] !== p[2]) next.push(...v); }
    t = Uint32Array.from(next); edges = edgesOf();
  }
  return t;
}
