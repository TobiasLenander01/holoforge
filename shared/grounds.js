// The bare maps that a planet from scratch can start from, one per kind of ground.
// Each brings its own matching terrain shaders, horizon mountains, weather, soldiers, audio and loading screen.
export const GROUNDS = [
  { id: 'snow', map: 'Hoth_01', name: 'Snow', text: 'snow and ice', tint: [[.62, .68, .76], [.27, .32, .40]] },
  { id: 'sand', map: 'Geonosis_01', name: 'Desert', alias: 'desert', text: 'red sand and rock', tint: [[.58, .36, .20], [.30, .17, .10]] },
  { id: 'grass', map: 'Takodana_01', name: 'Grass', text: 'grass and hills', tint: [[.20, .32, .12], [.18, .20, .10]] },
];

export const groundById = (id) => {
  const s = String(id ?? '').trim().toLowerCase();
  return GROUNDS.find((g) => g.id === s || g.name.toLowerCase() === s || g.alias === s || g.map.toLowerCase() === s) ?? null;
};

// The maps whose empty land can be used as a base, in the order above.
// all: also include other bare maps of the game (such as Kashyyyk_02, Geonosis_02, Hoth_02).
const rank = (name) => { const i = GROUNDS.findIndex((g) => g.map === name); return i < 0 ? 999 : i; };
export const bareMaps = (maps, all = false) => maps
  .filter((m) => m.bare && (all || rank(m.name) < 999))
  .sort((a, b) => rank(a.name) - rank(b.name) || a.name.localeCompare(b.name));

export const groundOf = (m) => GROUNDS.find((g) => g.map === m?.name) ?? { id: m?.name ?? 'snow', map: m?.name, name: m?.title ?? m?.name ?? 'Snow', text: 'the land of that map', tint: GROUNDS[0].tint };

// What bare land still has of the old place: lamps, their light, ice pillars, sheets that cast shadows, and occluders, which hide what is behind the old hills. They sit in the map's own layers.
// Everything a game mode brings (cover, capture points, places to start), the horizon (BD) and effects such as falling snow (FX) stay.
// Sheets that only cast a shadow or guide light also hang over the land in the layers of its weathers (Cloudy, MistyDawn ...), so those go everywhere but in the lobby.
const SHEETS = /(^|_)(square|tree|plane)?_?shadow(mesh)?s?(_|$)|enlighten|light_cone/i;
export function leftovers(scene) {
  const own = scene.layers.map((l) => (l.group === scene.name || l.group === 'GenericLighting') && !l.locked), light = scene.layers.map((l) => /lighting$/i.test(l.name)), out = [];
  scene.objects.forEach(([, layer, item], id) => { const it = scene.items[item]; if (own[layer] ? !/^(BD|FX)_/i.test(it?.name ?? '') && (light[layer] || it?.parts.length) : !scene.layers[layer]?.locked && !/^(Lobby|EOR)/i.test(scene.layers[layer]?.group ?? '') && it?.parts.length && SHEETS.test(it.name)) out.push(id); }); return out;
}
