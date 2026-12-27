import test from 'node:test'; import assert from 'node:assert/strict';
import * as L from '../shared/lightpreview.js';
const near = (a, b, e = 1e-3) => assert.ok(Math.abs(a - b) <= e, `${a} is not ${b}`);
// Kashyyyk's weather, as loaded from the game.
const look = { fogCurve: [0.1, 0.2, 0.4, 0], values: { sunTurn: 271.385, sunHeight: 25.842, sunColor: [1, 0.88, 0.82], sunStrength: 128000, sunShadowLength: 0.75, skyStrength: 40000, skyTurn: 0.252, fog: true, fogStart: 50, fogEnd: 10000, fogAmount: 0.7, fogTint: [1, 1, 1, 0], heightFog: true, heightFogTop: 100, heightFogDepth: 100, heightFogSight: 3500, exposure: 1.25, eyeMin: 12.5, eyeMax: 14 }, sky: { from: 0, to: 1, level: 0.305, top: [0.14, 0.24, 0.33], horizon: [0.25, 0.33, 0.37], haze: [0.18, 0.28, 0.35] } };

test('sun direction and back', () => { for (const [t, h] of [[0, 10], [90, 45], [271.4, 25.8], [189, 4.7]]) { const d = L.sunDirection(t, h), a = L.sunAngles(d); near(Math.hypot(...d), 1); near(a.turn, t); near(a.height, h); } near(L.sunDirection(90, 0)[0], 1); });
test('the shadow angle matches the one stored in the game', () => near(L.sunAngles(L.shadowDirection(271.385, 25.842, 0.75)).height, 32.85, 0.02));
test('the picture turns with the sun', () => { const v = L.lookValues(look, { sunTurn: 281.385 }); const u = L.skyUv(L.sunDirection(281.385, 26), { turn: v.skyTurn, from: 0, to: 1 })[0], was = L.skyUv(L.sunDirection(271.385, 26), { turn: 0.252, from: 0, to: 1 })[0]; near(u, was); near(L.lookValues(look, { sunTurn: 0, skyTurn: 0.5 }).skyTurn, 0.5); });
test('the sun of the picture is where the game has it', () => { const [u, v] = L.skyUv(L.sunDirection(271.385, 25.842), { turn: 0.252, from: 0, to: 1 }); near(u, 0.498, 0.002); near(v, 1 - 25.842 / 90); });
test('state is sane and follows the sliders', () => {
  const s = L.lightState(look), dark = L.lightState(look, { exposure: 0.25 }); near(s.sunColor[0] / dark.sunColor[0], 2); assert.ok(s.sunColor[0] > 0.1 && s.sunColor[0] < 10, s.sunColor[0]);
  assert.equal(L.lightState(look, { fog: false }).fog, null); const t = L.lightState(look, { fogTint: [1, 0, 0, 1] }).fog.color; assert.ok(t[0] > 0 && t[1] === 0);
  assert.ok(L.toScreen(s.horizon).every(c => c > 0.2 && c <= 1)); assert.ok(L.lightState({ values: {} }).sunColor.every(Number.isFinite));
});
test('fog grows with distance', () => { const s = L.lightState(look, { heightFog: false }); near(L.fogAt(s, 40), 0); near(L.fogAt(s, 10000), 0.7); near(L.fogAt(L.lightState(look, { heightFog: false, fogAmount: 0.35 }), 99999), 0.35); let last = 0; for (let d = 50; d < 10000; d += 200) { const f = L.fogAt(s, d); assert.ok(f >= last); last = f; } assert.ok(L.fogAt(L.lightState(look), 1000, 10, 0) > L.fogAt(L.lightState(look), 1000, 300, 300)); });
test('finds the sun of a picture', () => {
  const w = 512, h = 256, p = new Uint8ClampedArray(w * h * 4).fill(90); for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) if (Math.hypot(x - 128, y - 85.3) < 6) p.fill(255, (y * w + x) * 4, (y * w + x) * 4 + 4);
  const c = L.pictureColors(p, w, h); near(c.sun.u, 0.25, 0.004); near(c.sun.height, 30, 1); assert.ok(c.sun.clear); const v = { sunTurn: 100, skyTurn: 0.1 };
  near(L.skyUv(L.sunDirection(100, 30), { turn: L.matchPicture(c, v).skyTurn, from: 0, to: 1 })[0], 0.25, 0.004); const m = L.matchSun(c, v); near(L.skyUv(L.sunDirection(m.sunTurn, m.sunHeight), { turn: m.skyTurn, from: 0, to: 1 })[0], 0.25, 0.004);
});
test('sliders go there and back', () => { for (const s of [{ min: 0, max: 5, step: 0.05 }, { min: 10, max: 80000, step: 1, log: true }, { min: 0, max: 1250000, step: 1000, log: true }]) for (const p of [0, 0.3, 0.8, 1]) near(L.toSlider(s, L.fromSlider(s, p)), p, 0.02); });
test('squeezed picture values come back', () => { const level = 0.3, x = 0.5, g = 0.45 / level, c = (x * g / (1 + x * g * 0.45)) ** (1 / 2.2); near(L.skyLight(c, level), x); });
