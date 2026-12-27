// Reads the "textures" part of a loaded map, and does the same colour changes as the exporter so that the page can show them. No page code in here.

export const ROLES = {
  color: { name: 'Colour', order: 0, hint: 'The picture on the surface.' },
  normal: { name: 'Bumps (normal map)', order: 1, hint: 'Small dents and edges that catch the light.' },
  mask: { name: 'Surface mask', order: 2, hint: 'Shine, metal, dirt and other settings, one per colour channel.' },
  glow: { name: 'Glow', order: 3, hint: 'Where the surface gives off light.' },
  detail: { name: 'Close-up detail', order: 4, hint: 'A small pattern that shows near the camera.' },
};
const LETTERS = { C: 'colour', E: 'glow', N: 'bumps', S: 'smoothness', M: 'metal', O: 'shadow in corners', A: 'cut-out or shadow', H: 'height', W: 'wear', R: 'roughness', L: 'light through' };

// "CCCS" -> [{channels: 'RGB', holds: 'colour'}, {channels: 'A', holds: 'smoothness'}]
export function channelParts(texture) {
  const parts = [], c = texture.channels || '';
  for (let i = 0; i < c.length; i++) { const last = parts[parts.length - 1]; if (last && last.letter === c[i]) last.channels += 'RGBA'[i]; else parts.push({ letter: c[i], channels: 'RGBA'[i], holds: c[i] === 'A' && c[0] === 'N' ? 'close-up pattern or shadow' : LETTERS[c[i]] ?? 'mask' }); }
  return parts.map(({ channels, holds }) => ({ channels, holds }));
}

export const shortName = (texture) => texture.name.slice(texture.name.lastIndexOf('/') + 1);
export const canAdjust = (texture) => !texture.why && texture.role !== 'normal' && !(texture.channels || '').startsWith('N');

// All textures of one model: [{texture (index), roles, parameters, materials: [0, 2]}], colour first. material limits it to one material (section.mat).
export function texturesOfMesh(section, mesh, material = null) {
  const entry = section?.meshes[mesh]; if (!entry) return [];
  const found = new Map();
  const add = (texture, parameter, slot) => {
    if (texture < 0) return; let f = found.get(texture); if (!f) found.set(texture, f = { texture, role: section.list[texture].role, parameters: [], materials: [] });
    if (parameter && !f.parameters.includes(parameter)) f.parameters.push(parameter); if (slot !== null && !f.materials.includes(slot)) f.materials.push(slot);
  };
  entry.m.forEach((row, slot) => { if (material === null || material === slot) for (let i = 0; i < row.length; i += 2) add(row[i + 1], section.parameters[row[i]], slot); });
  if (material === null) for (const t of entry.v ?? []) add(t, '', null);
  return [...found.values()].sort((a, b) => ROLES[a.role].order - ROLES[b.role].order || a.texture - b.texture);
}

// Models (indexes into scene.meshes) that show a texture.
export function meshesWithTexture(section, texture) {
  return section.meshes.flatMap((e, i) => e && (e.v?.includes(texture) || e.m.some((row) => row.some((v, k) => k % 2 === 1 && v === texture))) ? [i] : []);
}

// "Used by 12 models on this map, and on 3 other maps"
export function usageText(section, texture) {
  const t = section.list[texture], n = t.uses, ground = section.ground?.includes(texture), maps = t.maps?.length ?? 0;
  const here = [n > 0 ? `${n} ${n === 1 ? 'model' : 'models'}` : '', ground ? 'the ground' : ''].filter(Boolean).join(' and ') || 'nothing visible';
  const more = maps > 0 ? `, and on ${maps} other ${maps === 1 ? 'map' : 'maps'}` : t.shared ? ', and may appear on other maps' : '';
  return `Used by ${here} on this map${more}`;
}

export function searchTextures(section, text, role = null) {
  const words = text.toLowerCase().split(/\s+/).filter(Boolean);
  return section.list.flatMap((t, i) => (!role || t.role === role) && words.every((w) => t.name.toLowerCase().includes(w)) ? [i] : []);
}

export const NO_ADJUST = Object.freeze({ brightness: 1, contrast: 1, saturation: 1, tint: [1, 1, 1] });
export const isNeutral = (a) => !a || ((a.brightness ?? 1) === 1 && (a.contrast ?? 1) === 1 && (a.saturation ?? 1) === 1 && (a.tint ?? [1, 1, 1]).every((v) => v === 1));

// Changes RGBA pixels in place, exactly like the exporter.
export function adjustPixels(px, adjust) {
  const { brightness: b, contrast: c, saturation: s, tint } = { ...NO_ADJUST, ...adjust };
  for (let i = 0; i < px.length; i += 4) {
    const r = px[i] / 255, g = px[i + 1] / 255, l = px[i + 2] / 255, y = 0.2126 * r + 0.7152 * g + 0.0722 * l;
    for (let k = 0; k < 3; k++) { let v = k === 0 ? r : k === 1 ? g : l; v = y + (v - y) * s; v = ((v - 0.5) * c + 0.5) * b * tint[k]; px[i + k] = Math.floor(Math.max(0, Math.min(1, v)) * 255 + 0.5); }
  }
  return px;
}

// The edit in the form the exporter wants, or null when it changes nothing.
export function textureEdit({ file = null, adjust = null, flipGreen = false, use = null } = {}) {
  const e = {}; if (file) e.file = file; if (file && use) e.use = use; if (flipGreen) e.flipGreen = true;
  if (!isNeutral(adjust)) { const clamp = (v) => Math.max(0, Math.min(4, +v)); e.adjust = { brightness: clamp(adjust.brightness ?? 1), contrast: clamp(adjust.contrast ?? 1), saturation: clamp(adjust.saturation ?? 1), tint: (adjust.tint ?? [1, 1, 1]).map(clamp) }; }
  return Object.keys(e).length ? e : null;
}
