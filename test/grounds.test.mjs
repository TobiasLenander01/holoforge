import test from 'node:test';
import assert from 'node:assert/strict';
import { GROUNDS, bareMaps, groundOf, leftovers } from '../shared/grounds.js';

test('the best ground comes first, and unknown ones only when asked for', () => {
  const maps = [{ name: 'Hoth_01', bare: true }, { name: 'Other_01', bare: true, title: 'Other' }, { name: 'Geonosis_01', bare: true }, { name: 'Takodana_01', bare: false }];
  assert.deepEqual(bareMaps(maps).map((m) => m.name), ['Geonosis_01', 'Hoth_01']); assert.deepEqual(bareMaps(maps, true).map((m) => m.name), ['Geonosis_01', 'Hoth_01', 'Other_01']);
  assert.equal(groundOf(maps[0]).name, 'Snow'); assert.equal(groundOf(maps[1]).name, 'Other'); assert.equal(new Set(GROUNDS.map((g) => g.name)).size, GROUNDS.length);
});

test('old buildings go; the horizon, snowfall and everything of a game mode stay', () => {
  const layer = (name, group, locked = false) => ({ name, group, locked }), item = (name, parts = 1) => ({ name, parts: Array(parts).fill({ mesh: 0 }) });
  const scene = { name: 'Hoth_01', layers: [layer('Hoth_01', 'Hoth_01'), layer('Default_Lighting', 'Hoth_01'), layer('Default_FX', 'Hoth_01'), layer('Mode9', 'Mode9'), layer('GenericLighting', 'GenericLighting'), layer('Hoth_01', 'Hoth_01', true)],
    items: [item('LightWall_S_01'), item('pf_lightwall_s_01_hoth_lit', 0), item('FX_PF_FallingSnow', 0), item('Crate_01'), item('BD_TerrainSlice_01_A'), item('TreeShadow_01'), item('PF_FootPrints', 0)],
    objects: [[0, 0, 0], [1, 1, 1], [1, 2, 2], [0, 3, 3], [0, 0, 4], [0, 4, 5], [1, 2, 6], [0, 5, 0]] };
  assert.deepEqual(leftovers(scene), [0, 1, 5]);
});

test('sheets that only cast shadows go from every weather, but not from the lobby or a game mode with other names', () => {
  const layer = (name, group = name) => ({ name, group, locked: false }), item = (name) => ({ name, parts: [{ mesh: 0 }] });
  const scene = { name: 'Takodana_01', layers: [layer('Cloudy'), layer('LobbySplitScreen'), layer('Mode6'), { ...layer('MistyDawn'), locked: true }],
    items: ['Square_Shadow_01', 'TakodanaPlaneEnlighten_01', 'EnlightenMesh_GenericCube', 'Crate_Shadowed', 'BD_Hill'].map(item), objects: [[0, 0, 0], [0, 0, 1], [0, 1, 2], [0, 2, 3], [0, 0, 4], [0, 3, 0]] };
  assert.deepEqual(leftovers(scene), [0, 1]);
});
