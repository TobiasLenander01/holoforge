// Changes to the light of a map: { looks: { [id]: { key: value } }, skies: { [id]: { file, brightness, fog } }, farShadows }. Used by the page and by the API.
// "section" is scene.features.light. Every function gives a new value and leaves the old one alone; undefined means: everything is original.
const clamp = (v, a, b) => Math.max(a, Math.min(b, v)), equal = (a, b) => JSON.stringify(a) === JSON.stringify(b);

export const mainLook = (section) => section.looks.find((l) => l.main) ?? section.looks[0];
export const lookBy = (section, id) => section.looks.find((l) => l.id === id || l.name.toLowerCase() === String(id).toLowerCase());
// A map can have several weathers; the game picks one when a match starts. "all" changes every one of them.
export const looksFor = (section, look, all) => (all && look.kind === 'outdoor' ? section.looks.filter((l) => l.kind === 'outdoor') : [look]);
export const edited = (edits, look) => edits?.looks?.[look.id] ?? {};
export const valueOf = (edits, look, key) => edited(edits, look)[key] ?? look.values[key];

function tidy(e) {
  const looks = Object.fromEntries(Object.entries(e.looks ?? {}).filter(([, v]) => Object.keys(v).length)), skies = e.skies ?? {}, out = {};
  if (Object.keys(looks).length) out.looks = looks; if (Object.keys(skies).length) out.skies = skies; if (e.farShadows && e.farShadows !== 'keep') out.farShadows = e.farShadows; return Object.keys(out).length ? out : undefined;
}
// Checks and limits a value the way the exporter does. Throws with a sentence for the user.
export function checkValue(s, value) {
  const wrong = () => { throw new Error(`"${s.label}" (${s.key}) needs ${{ switch: 'true or false', color: 'three numbers from 0 to 1', glow: `three numbers from ${s.min} to ${s.max}`, pair: 'two numbers', tint: 'four numbers from 0 to 1' }[s.kind] ?? `a number from ${s.min} to ${s.max}`}.`); };
  if (s.kind === 'switch') { if (typeof value !== 'boolean') wrong(); return value; }
  const n = { color: 3, glow: 3, pair: 2, tint: 4 }[s.kind]; if (!n) { if (!Number.isFinite(value)) wrong(); return clamp(value, s.min, s.max); }
  if (!Array.isArray(value) || value.length !== n || !value.every(Number.isFinite)) wrong(); return value.map((v) => clamp(v, s.min, s.max));
}
// values: { key: value }; undefined puts the original back.
export function setLight(section, edits, looks, values) {
  const next = { ...edits, looks: { ...edits?.looks } };
  for (const l of looks) { const mine = { ...next.looks[l.id] }; for (const [k, v] of Object.entries(values)) { if (!(k in l.values)) continue; const s = section.settings.find((x) => x.key === k), to = v === undefined ? undefined : checkValue(s, v); if (to === undefined || (equal(to, l.values[k]) && !l.off?.includes(k))) delete mine[k]; else mine[k] = to; } next.looks[l.id] = mine; }
  return tidy(next);
}
// Weathers that share one picture in the game have to get the same one. sky: { file, brightness, fog } or null for the original.
export function setSky(section, edits, looks, sky) {
  const names = new Set(looks.filter((l) => l.sky?.replace).map((l) => l.sky.picture ?? l.id)), skies = { ...edits?.skies };
  for (const l of section.looks) if (l.sky?.replace && names.has(l.sky.picture ?? l.id)) { if (sky) skies[l.id] = { ...sky }; else delete skies[l.id]; }
  return tidy({ ...edits, skies });
}
export const setFarShadows = (edits, mode) => { if (!['keep', 'live', 'off'].includes(mode)) throw new Error('Far shadows can be keep, live or off.'); return tidy({ ...edits, farShadows: mode }); };

// Ready-made moods. They start from the map's own brightness, because every map uses a scale of its own.
const sky = (l) => l.values.skyStrength ?? 1000;
export const MOODS = {
  day: { label: 'Bright day', make: (l) => ({ sunHeight: 52, sunColor: [1, 0.95, 0.88], sunStrength: sky(l) * 3.2, skyStrength: sky(l), fogTint: [1, 1, 1, 0], exposure: l.values.exposure, cloudAmount: 0.4 }) },
  evening: { label: 'Warm evening', make: (l) => ({ sunHeight: 9, sunColor: [1, 0.55, 0.27], sunStrength: sky(l) * 1.8, skyStrength: sky(l) * 0.6, fogTint: [1, 0.72, 0.5, 0.35], exposure: l.values.exposure }) },
  grey: { label: 'Grey day', make: (l) => ({ sunHeight: 60, sunColor: [0.92, 0.96, 1], sunStrength: sky(l) * 0.35, skyStrength: sky(l) * 0.8, fogTint: [0.85, 0.92, 1, 0.3], saturation: [0.85, 0.85, 0.85], cloudAmount: 1 }) },
  mist: { label: 'Thick mist', make: (l) => ({ fog: true, fogStart: 0, fogEnd: 900, fogAmount: 0.96, sunStrength: sky(l) * 0.6, skyStrength: sky(l) * 0.8 }) },
  night: { label: 'Moonlight', make: (l) => ({ sunHeight: 38, sunColor: [0.55, 0.72, 1], sunStrength: sky(l) * 0.4, skyStrength: sky(l) * 0.2, fogTint: [0.35, 0.5, 1, 0.4], exposure: l.values.exposure, saturation: [0.75, 0.75, 0.75] }) },
};
export function setMood(section, edits, looks, key) {
  const mood = MOODS[key]; if (!mood) throw new Error(`Unknown mood "${key}". Use ${Object.keys(MOODS).join(', ')}.`); let out = edits;
  for (const l of looks) { const keep = Object.fromEntries(Object.values(MOODS).flatMap((m) => Object.keys(m.make(l))).map((k) => [k, undefined])); out = setLight(section, setLight(section, out, [l], keep), [l], mood.make(l)); } return out;
}
