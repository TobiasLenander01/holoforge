// Colours in the game are linear and can be brighter than 1; a colour picker shows 0 to 255.
const enc = (v) => (v <= 0.0031308 ? v * 12.92 : 1.055 * v ** (1 / 2.4) - 0.055), dec = (c) => (c <= 0.04045 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4);
export const strengthOf = (c) => Math.max(1e-4, ...c);
export const toHex = (c) => { const k = strengthOf(c); return `#${c.map((v) => Math.round(Math.min(1, Math.max(0, enc(Math.max(0, v) / k))) * 255).toString(16).padStart(2, '0')).join('')}`; };
// Keeps the brightness the colour had.
export const fromHex = (hex, strength = 1) => { const c = [1, 3, 5].map((i) => dec(parseInt(hex.slice(i, i + 2), 16) / 255)), k = Math.max(1e-4, ...c); return c.map((v) => Math.round((v / k) * strength * 1e4) / 1e4); };
export const same = (a, b) => JSON.stringify(a) === JSON.stringify(b);
