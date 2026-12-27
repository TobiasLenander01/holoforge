// What stands on a map and what belongs together. Used by the page and by the API.
export const EXTRA = /_nongroupable_autogen/i;
const bare = (n) => n.toLowerCase().replace(EXTRA, '|').split('|')[0].replace(/^(pf_)?((o|s\d*)_)?(nab_|nat_nab_|nat_)?/, '');
export const pretty = (n) => n.replace(/^(pf_)?(O|S\d*|PF)_(NAB_|NAT_NAB_|NAT_)?/i, '').replace(/_nongroupable_autogen_gen\d+/i, ' (water or lights)').replace(/_/g, ' ').trim() || n;

// The game stores an object's water and lights as a separate object at the same spot. Gives a Map: object -> what belongs to it.
export function pairsOf(scene, t) {
  const at = new Map(), key = (x, y, z) => `${x},${y},${z}`, extras = [], pairs = new Map();
  scene.objects.forEach((o, i) => { if (EXTRA.test(scene.items[o[2]].name)) return extras.push(i); const k = key(...[9, 10, 11].map((c) => Math.round(t[i * 12 + c]))); if (!at.has(k)) at.set(k, []); at.get(k).push(i); });
  for (const e of extras) {
    const p = [9, 10, 11].map((c) => t[e * 12 + c]), name = bare(scene.items[scene.objects[e][2]].name), b = p.map(Math.round); let best = null, length = 7;
    for (let x = -1; x < 2; x++) for (let y = -1; y < 2; y++) for (let z = -1; z < 2; z++) for (const i of at.get(key(b[0] + x, b[1] + y, b[2] + z)) ?? []) {
      if (Math.hypot(...p.map((v, c) => v - t[i * 12 + 9 + c])) > 0.05) continue; const other = bare(scene.items[scene.objects[i][2]].name); let n = 0; while (n < name.length && name[n] === other[n]) n++; if (n > length) { length = n; best = i; }
    }
    if (best != null) { if (!pairs.has(best)) pairs.set(best, []); pairs.get(best).push(e); }
  }
  for (const [i, list] of [...pairs]) for (const e of list) pairs.set(e, [i, ...list.filter((x) => x !== e)]);
  return pairs;
}
// The object and whatever belongs to it, as long as they are still together. The main object comes first.
export function familyOf(id, { project, pairs, matrixOf, there, nameOf }) {
  if (project.state.get(id)?.model) return [id]; const mates = pairs.get(project.source(id)); if (!mates) return [id]; const a = matrixOf(id), near = (i) => { const m = matrixOf(i); return Math.hypot(m[9] - a[9], m[10] - a[10], m[11] - a[11]) < 0.05; };
  const pool = id < project.count ? mates.filter(there) : [...project.state].filter(([i, v]) => i >= project.count && i !== id && mates.includes(v.i)).map(([i]) => i);
  return [id, ...pool.filter(near)].sort((x, y) => EXTRA.test(nameOf(x)) - EXTRA.test(nameOf(y)));
}
// The game can only copy some objects.
export const copyable = (scene, nocopy, o) => scene.items[o[2]].copy && !(o[0] === 0 && o[4] === 1) && !(o[0] === 1 && nocopy.has(`${o[1]},${o[2]}`));
