// The size of a JPG picture, read from its header. null when it is no JPG.
export function jpegSize(b) {
  if (b[0] !== 0xff || b[1] !== 0xd8) return null;
  for (let at = 2; at + 9 < b.length;) { if (b[at] !== 0xff) return null; const m = b[at + 1]; if (m === 0xff) { at++; continue; } if (m >= 0xc0 && m <= 0xcf && ![0xc4, 0xc8, 0xcc].includes(m)) return { height: b[at + 5] << 8 | b[at + 6], width: b[at + 7] << 8 | b[at + 8] }; at += 2 + (b[at + 2] << 8 | b[at + 3]); }
  return null;
}
