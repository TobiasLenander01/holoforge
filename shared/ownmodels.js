// The user's own models in a project. Used by the page and by the API.
import { readSource, buildModel, readModel } from './modelfile.js';

export const COLLISION = { none: 'Players walk through it', box: 'One solid box', boxes: 'A solid box per material' };
export const LIMIT = { models: 40, placed: 500 };
export const newId = (list) => { let n = 1; while (list.some((m) => m.id === `m${n}`)) n++; return `m${n}`; };

// files: [{ name, bytes }]. height: metres, or null to keep the size in the file. store(name, bytes) saves a file and gives the name it got.
export async function importModel(files, list, { name, height = null, scale = 1, pivot = 'bottom', collision = 'box', backdrop = false }, store) {
  const source = readSource(files); if (height) { const tall = buildModel(source, { scale: 1, pivot, wanted: 200 }).report.size[1]; if (tall < 1e-6) throw new Error('This model is flat, so its height can\'t be set. Use a scale.'); scale = height / tall; }
  const { bytes, images, report } = buildModel(source, { scale, pivot }), id = newId(list), pictures = {}, base = `model-${id}`;
  const file = await store(`${base}.model`, bytes); for (const i of images) pictures[i.name] = await store(`${base}-${i.name}`, i.bytes);
  return { entry: { id, name: String(name || report.name || 'Model').slice(0, 60), file, pictures, collision, ...(backdrop ? { backdrop: true } : {}), box: readModel(bytes).box.map((v) => +v.toFixed(3)) }, report };
}

// What the 3D view needs: 5 numbers per point, one part per material.
const linear = (v) => (v <= 0.04045 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4);
export function drawable(bytes) {
  const { box, materials, lods } = readModel(bytes), parts = lods[0], vertices = new Float32Array(parts.reduce((n, p) => n + p.vertices.length / 12, 0) * 5), indices = new Uint32Array(parts.reduce((n, p) => n + p.indices.length, 0)), sections = []; let v = 0, i = 0;
  for (const p of parts) { const first = v / 5, start = i; for (let k = 0; k < p.vertices.length; k += 12, v += 5) { vertices.set(p.vertices.subarray(k, k + 3), v); vertices.set(p.vertices.subarray(k + 10, k + 12), v + 3); } for (const x of p.indices) indices[i++] = x + first; const m = materials[p.material]; sections.push({ start, count: p.indices.length, texture: m.texture, colour: m.color.map(linear) }); }
  return { box, vertices, indices, sections };
}
