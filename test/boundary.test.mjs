// How far players may go: outlines, joining them, and the command.
import test from 'node:test'; import assert from 'node:assert/strict';
import { promises as fs } from 'node:fs'; import path from 'node:path';
import { wrong, joined, distance, areaOf, withOutlines, labelOf, kindOf, outside, whole, friends } from '../shared/boundary.js';
import { ActionError } from '../actions.mjs'; import { world } from './actions.test.mjs';
const box = (x0, z0, x1, z1) => [[x0, z0], [x1, z0], [x1, z1], [x0, z1]], near = (a, b, e) => assert.ok(Math.abs(a - b) <= e, `${a} is not ${b}`);
const use = (stage, team, who = 'foot') => ({ stage, team, who });
const section = () => ({ outlines: [
  { id: 'OOB1#1', mode: 'Mode9', uses: [use(1, 1), use(1, 1, 'vehicles')], points: box(80, 20, 180, 120) }, { id: 'OOB2#1', mode: 'Mode9', uses: [use(1, 2)], points: box(20, 20, 100, 120) }, { id: 'OOB1#2', mode: 'Mode9', uses: [use(2, 1)], points: box(120, 20, 180, 120) },
  { id: 'S#1', mode: 'Mode1', uses: [use(1, 1), use(1, 1, 'air')], points: box(20, 20, 180, 120) }, { id: 'S#9', mode: 'Mode1', uses: [use(3, 2)], points: box(500, 0, 600, 100) } ], starts: { Mode9: [[30, 60, 0], [170, 60, 0], [90, 140, 1], [900, 900, 0]], Mode1: [] } });

test('an outline the game could not use is refused with a reason', () => {
  assert.equal(wrong(box(0, 0, 50, 50)), null); assert.match(wrong([[0, 0], [50, 0]]), /corners/); assert.match(wrong([[0, 0], [50, 50], [50, 0], [0, 50]]), /crosses/); assert.match(wrong(box(0, 0, 5, 5)), /small/); assert.match(wrong([[0, 0], [50, NaN], [50, 50]]), /\[x, z\]/); assert.match(wrong(Array.from({ length: 201 }, (_, i) => [Math.cos(i / 32) * 100, Math.sin(i / 32) * 100])), /200/);
});
test('joining keeps everything inside, also parts that lie apart and corners that bend in', () => {
  const a = [[0, 0], [100, 0], [100, 40], [40, 40], [40, 100], [0, 100]], one = joined([a]); assert.equal(wrong(one), null); near(Math.abs(areaOf(one)), 6400, 160); assert.ok(distance(one, 70, 70) > 20, 'the bend stays');
  const two = joined([box(0, 0, 50, 50), box(200, 0, 260, 50)], { places: [[120, 200]], room: 20 }); assert.equal(wrong(two), null); for (const p of [[25, 25], [230, 25], [120, 210]]) assert.ok(distance(two, ...p) < 0, String(p)); assert.ok(distance(two, 230, 200) > 50);
  const wide = joined([a], { wider: 10 }), thin = joined([a], { wider: -10 }); near(distance(wide, 50, -10), 0, 0.8); near(distance(thin, 50, 10), 0, 0.8); assert.equal(joined([a], { wider: -60 }), null);
});
test('outlines know what they are for, and changes keep only what differs', () => {
  const s = section(), [a, b, , c, ship] = s.outlines; assert.equal(labelOf(s, a), 'Stage 1, team 1'); assert.equal(labelOf(s, c), 'Team 1'); assert.equal(kindOf(ship), 'ships'); assert.equal(kindOf(c), 'ground'); assert.deepEqual(friends(s, c), [c]);
  assert.equal(outside(s, undefined, a).length, 1); const all = whole(s, undefined, a), e = withOutlines(s, undefined, Object.fromEntries(friends(s, a).map((o) => [o.id, all]))); assert.equal(outside(s, e, a).length, 0); assert.ok(distance(all, 900, 900) > 100, 'a place far away belongs to something else');
  const bends = { ...s, outlines: [{ ...a, points: [[0, 0], [100, 0], [100, 40], [40, 40], [40, 100], [0, 100]] }], starts: {} }, open = whole(bends, undefined, bends.outlines[0], true); assert.equal(wrong(open), null); assert.ok(distance(open, 60, 60) < 0, 'own land has no dents'); assert.ok(open.length < 8);
  assert.equal(withOutlines(s, e, { 'OOB1#1': null, 'OOB2#1': b.points, 'OOB1#2': null }), undefined); assert.throws(() => withOutlines(s, e, { x: null }), /no boundary/);
});
test('the boundary command shows, widens, joins and puts back', async (t) => {
  const w = await world(t), refuses = (text, c) => assert.rejects(w.run(c), (e) => e instanceof ActionError && text.test(e.message)); await refuses(/no boundary/, { do: 'boundary' });
  const f = path.join(w.folder, 'scene.json'), scene = JSON.parse(await fs.readFile(f, 'utf8')); scene.features.boundary = section(); await fs.writeFile(f, JSON.stringify(scene));
  const r = (await w.run({ do: 'boundary' }, { do: 'boundary', mode: 'Mode9', stage: 1, team: 2 })).results; assert.equal(r[0].boundaries.length, 4); assert.equal(r[1].boundaries.length, 1); assert.equal(r[1].boundaries[0].outside, 2); assert.equal(w.raw.features.boundary, undefined);
  await w.run({ do: 'boundary', mode: 'Mode9', stage: 1, team: 2, points: box(10, 10, 190, 190) }); assert.deepEqual(Object.keys(w.raw.features.boundary.outlines), ['OOB2#1']);
  const all = (await w.run({ do: 'boundary', mode: 'Mode9', whole: true })).results[0]; assert.equal(all.boundaries.length, 3); assert.ok(all.boundaries.every((b) => b.outside === 0)); const wide = (await w.run({ do: 'boundary', mode: 'Mode1', wider: 10 })).results[0].boundaries; assert.equal(wide.length, 1); near(wide[0].box[0], 10, 0.6);
  await refuses(/crosses/, { do: 'boundary', points: [[0, 0], [90, 90], [90, 0], [0, 90]] }); await refuses(/mode/i, { do: 'boundary', mode: 'Mode77' }); await refuses(/one of/i, { do: 'boundary', wider: 5, whole: true });
  await w.run({ do: 'original', what: 'boundary' }); assert.equal(w.raw.features.boundary, undefined);
});
