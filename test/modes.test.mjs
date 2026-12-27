import test from 'node:test';
import assert from 'node:assert/strict';
import { offlinePlaces } from '../shared/modes.js';

test('the wizard says where a map can be played without a server', () => {
  assert.equal(offlinePlaces(['Blast', 'Mode9', 'ModeDefend', 'Mode6']), 'Arcade and Instant Action');
  assert.equal(offlinePlaces(['Blast', 'PlanetaryBattles']), 'Arcade'); assert.equal(offlinePlaces(['Mode1']), 'Instant Action'); assert.equal(offlinePlaces(['Mode6', 'Unknown']), '');
});
