// The grounds that a planet from scratch can start on. Each is a map of the game without its scenery, and gives the planet its colours, sky and light.
// The first one is what you get when nothing is chosen. tint: colour of flat land and of slopes in the small pictures.
export const GROUNDS = [
  { map: 'Geonosis_01', name: 'Desert', text: 'red sand and rock', tint: [[.50, .29, .15], [.24, .11, .07]] },
  { map: 'Hoth_01', name: 'Snow', text: 'snow and ice', tint: [[.62, .68, .76], [.27, .32, .40]] },
  { map: 'Takodana_01', name: 'Grass', text: 'grass and earth', tint: [[.20, .27, .10], [.21, .16, .10]] },
];
const at = (name) => { const i = GROUNDS.findIndex((g) => g.map === name); return i < 0 ? GROUNDS.length : i; };
// The maps whose land can be used, the best ones first. all: also those without a name of their own here.
export const bareMaps = (maps, all = false) => maps.filter((m) => m.bare && (all || at(m.name) < GROUNDS.length)).sort((a, b) => at(a.name) - at(b.name));
export const groundOf = (m) => GROUNDS[at(m.name)] ?? { map: m.name, name: m.title ?? m.name, text: 'the land of that map', tint: GROUNDS[0].tint };
// What bare land still has of the old place: lamps, their light, ice pillars, sheets that cast shadows, and occluders, which hide what is behind the old hills. They sit in the map's own layers.
// Everything a game mode brings (cover, capture points, places to start), the horizon (BD) and effects such as falling snow (FX) stay.
// Sheets that only cast a shadow or guide light also hang over the land in the layers of its weathers (Cloudy, MistyDawn ...), so those go everywhere but in the lobby.
const SHEETS = /(^|_)(square|tree|plane)?_?shadow(mesh)?s?(_|$)|enlighten/i;
export function leftovers(scene) {
  const own = scene.layers.map((l) => (l.group === scene.name || l.group === 'GenericLighting') && !l.locked), light = scene.layers.map((l) => /lighting$/i.test(l.name)), out = [];
  scene.objects.forEach(([, layer, item], id) => { const it = scene.items[item]; if (own[layer] ? !/^(BD|FX)_/i.test(it?.name ?? '') && (light[layer] || it?.parts.length) : !scene.layers[layer]?.locked && !/^(Lobby|EOR)/i.test(scene.layers[layer]?.group ?? '') && it?.parts.length && SHEETS.test(it.name)) out.push(id); }); return out;
}
