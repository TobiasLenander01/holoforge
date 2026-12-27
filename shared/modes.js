// The game's modes by the ids that its files use, with the names Kyber shows. offline: where the same places are found when you play without a server.
export const MODES = {
  Blast: { name: 'Blast', players: 16, offline: 'Arcade > Team Battle' },
  PlanetaryBattles: { name: 'Galactic Assault', players: 40 },
  Mode1: { name: 'Supremacy', players: 40, offline: 'Instant Action > Supremacy' },
  PlanetaryMissions: { name: 'Strike', players: 16 },
  Mode5: { name: 'Extraction', players: 16 },
  HeroesVersusVillains: { name: 'Heroes Versus Villains', players: 8 },
  Mode6: { name: 'Hero Showdown', players: 4 },
  Mode9: { name: 'CO-OP Attack', players: 4, offline: 'Instant Action > Missions, attack' },
  ModeDefend: { name: 'CO-OP Defend', players: 4, offline: 'Instant Action > Missions, defend' },
  Mode3: { name: 'Ewok Hunt', players: 20 },
  ModeC: { name: 'Jetpack Cargo', players: 20 },
  Domination: { name: 'Domination' },
  SpaceBattle: { name: 'Starfighter Assault', players: 24 },
  Mode7: { name: 'Hero Starfighters', players: 8 },
};
// Where a map can be chosen without a server, by the modes it has: "Arcade and Instant Action".
export const offlinePlaces = (ids) => [...new Set(ids.map((id) => MODES[id]?.offline?.split(' > ')[0]).filter(Boolean))].sort().join(' and ');
export const modeName = (id) => MODES[id]?.name ?? id;
// In the order of the table, unknown ones last.
export const sortModes = (ids) => { const order = Object.keys(MODES), at = (id) => { const i = order.indexOf(id); return i < 0 ? 99 : i; }; return [...new Set(ids)].sort((a, b) => at(a) - at(b) || a.localeCompare(b)); };
