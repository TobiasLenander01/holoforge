// Making the mod, step by step: where it goes, how it shows up in the game, and how to play it.
import { $, el, button, api, show, guard, check, muted, group, pickFile, stepper, title } from './ui.js';
import { mapPicker, mapName, mapOf, takenIds, drawGlobe } from './home.js';
import { MODES, modeName, sortModes } from '/shared/modes.js';
import { newPlanet, planetOf, cleanName, plainAbout, NAME_MAX, ABOUT_MAX, COVER } from '/shared/target.js';

const STEPS = ['Where', 'Details', 'Play'];
// draw(w, h): draws the view about that large and gives its canvas. Gives a JPG of exactly the size Kyber shows.
export function picture(draw) {
  const c = el('canvas', COVER), from = draw(COVER.width, COVER.height); fit(c, from, from.width, from.height); return new Promise((ok, no) => c.toBlob((b) => (b ? ok(b) : no(new Error('The picture could not be made.'))), 'image/jpeg', 0.88));
}
// Fills the picture and cuts off what is too much.
function fit(c, from, w, h) { const k = Math.max(c.width / w, c.height / h), g = c.getContext('2d'); g.imageSmoothingQuality = 'high'; g.drawImage(from, (c.width - w * k) / 2, (c.height - h * k) / 2, w * k, h * k); }
export async function putCover(ed, blob) { await api(`/projects/${ed.S.id}/files/cover.jpg`, { method: 'PUT', body: blob }); return 'cover.jpg'; }
async function ownPicture() {
  const f = await pickFile('.png,.jpg,.jpeg'); if (!f) return null; let b; try { b = await createImageBitmap(f); } catch { throw new Error('The picture could not be read. Use PNG or JPG.'); }
  return picture((w, h) => { const c = el('canvas', { width: w, height: h }); fit(c, b, b.width, b.height); return c; });
}

const choice = (on, name, text, onclick, { tag, off = false } = {}) => { const i = el('input', { type: 'radio', name: 'where', checked: on, disabled: off, onchange: onclick }); return el('label', { className: `choice${off ? ' off' : ''}` }, i, el('span', {}, el('b', {}, name, tag && el('em', { textContent: tag })), el('small', { textContent: text }))); };

// host: { map (of the game), cover() -> JPG of the view, setTarget(target), make(progress) -> result, reload() }
export async function exportWizard(ed, host) {
  const { S } = ed, { map } = host, play = map?.play ?? [], can = play.length > 0, base = S.scene.level, project = S.project, old = project.target; let { projects } = await api('/projects'); projects = projects.filter((p) => p.id !== S.id);
  // The planet and the map to replace are both remembered, so switching between them loses nothing.
  const own = planetOf(old) ?? { name: cleanName(project.title), modes: sortModes(play), menus: true, cover: null }, w = { kind: old?.kind ?? (project.base && can ? 'new' : 'replace'), level: old?.kind === 'replace' ? old.level : base, name: own.name, modes: new Set(own.modes.filter((m) => play.includes(m))), menus: own.menus, world: own.places?.planet ?? '', about: own.about ?? '', blob: null, url: own.cover ? `${ed.fileUrl(own.cover)}?${Date.now()}` : null }; if (!w.modes.size) for (const m of play) w.modes.add(m);
  if (!can) w.kind = 'replace'; const urls = [], useBlob = (b) => { w.blob = b; w.url = URL.createObjectURL(b); urls.push(w.url); };
  const target = (cover) => { const before = planetOf(old), planet = can && (w.kind === 'new' || before) ? newPlanet({ name: w.name, modes: [...w.modes], menus: w.menus, cover, about: w.about, places: w.world || before?.places?.planet ? { planet: w.world || null } : undefined }, { play, taken: takenIds(projects), old: before }) : null; return w.kind === 'new' ? planet : { kind: 'replace', level: w.level, ...(planet ? { planet } : {}) }; };

  // Step 1: where it goes. Gives true to go on.
  async function where() {
    const list = el('div'), pick = (kind) => { w.kind = kind; list.replaceChildren(...(kind === 'replace' ? [mapPicker(base, w.level, (m) => { w.level = m.level; })] : [])); };
    const box = el('div', { className: 'choices', role: 'radiogroup', ariaLabel: 'Where should it go?' }, choice(w.kind === 'new', 'A planet of its own', can ? 'Shows up in the game beside the other maps, under its own name. Nothing is replaced.' : 'Not possible with this map yet.', () => pick('new'), { tag: can && 'Recommended', off: !can }), choice(w.kind === 'replace', 'Replace a map of the game', 'Your version is played in place of that map while the mod is on.', () => pick('replace')));
    setTimeout(() => pick(w.kind)); return show('Where should it go?', [stepper(STEPS, 0), box, list], [{ label: 'Cancel', value: null }, { label: 'Next', value: 'next', primary: true }], { wide: true });
  }
  // Step 2 for a planet of its own.
  async function details() {
    if (!w.url) try { useBlob(await host.cover()); } catch (e) { console.error(e); }
    const wrong = el('p', { className: 'warn', role: 'alert' }), name = el('input', { type: 'text', maxLength: NAME_MAX, value: w.name, spellcheck: false, oninput: () => { w.name = name.value; wrong.textContent = ''; if (project.base) world.placeholder = w.name; hint(); } }), world = el('input', { type: 'text', maxLength: NAME_MAX, value: w.world, spellcheck: false, placeholder: project.base ? w.name : title(map?.planet ?? ''), oninput: () => { w.world = cleanName(world.value); hint(); } }), about = el('textarea', { maxLength: ABOUT_MAX, value: w.about, rows: 3, oninput: () => { w.about = about.value; } }),
      hint = () => { about.placeholder = project.base ? plainAbout({ name: w.world || w.name }) : map?.description ?? ''; }, pic = el('img', { className: 'cover', alt: 'Cover picture of your planet', src: w.url ?? '' });
    hint(); const modes = el('div', { className: 'mode-list' }), drawModes = () => modes.replaceChildren(...sortModes(play).map((id) => { const m = MODES[id], c = check(modeName(id), w.modes.has(id), (on) => { if (on) w.modes.add(id); else w.modes.delete(id); wrong.textContent = ''; }), where = m?.offline && w.menus ? `${m.offline}, and Kyber servers` : 'Kyber servers'; c.lastChild.append(el('small', { textContent: `${where}${m?.players ? `, up to ${m.players} players` : ''}` })); return c; })); drawModes();
    const menus = check('Show it in the offline menus too', w.menus, (on) => { w.menus = on; drawModes(); });
    const body = el('div', { className: 'details' }, el('div', {}, el('label', { className: 'pick' }, el('span', { textContent: 'Name in the game' }), name), el('label', { className: 'pick', title: 'The small line above the name while the map loads' }, el('span', { textContent: 'Planet it is on' }), world), el('label', { className: 'pick', title: 'Shown on the loading screen and in the menus' }, el('span', { textContent: 'Description' }), about), el('div', { role: 'group', ariaLabel: 'Game modes' }, el('h3', { textContent: 'Game modes, and where to find them' }), modes)),
      el('div', {}, el('h3', { textContent: 'Cover for Kyber\'s server list' }), pic, group(button('Use the present view', guard(async () => { useBlob(await host.cover()); pic.src = w.url; }), { ico: 'camera' }), button('My own picture…', guard(async () => { const b = await ownPicture(); if (b) { useBlob(b); pic.src = w.url; } }), { ico: 'upload' })),
        el('h3', { textContent: 'Offline' }), menus, muted('Puts your planet into Arcade and Instant Action. This changes the menu files of the game. Big mods such as Battlefront Plus change them too, so switch this off to play together with them on Kyber servers.')));
    for (;;) {
      const a = await show('Your planet in the game', [stepper(STEPS, 1), body, wrong], [{ label: 'Back', value: 'back' }, { label: 'Make the mod', value: 'next', primary: true }], { wide: true }); if (a !== 'next') return a;
      w.name = cleanName(name.value); if (w.name && w.modes.size) return a; wrong.textContent = w.name ? 'Choose at least one game mode.' : 'Your planet needs a name.';
    }
  }
  // Step 2 for a map that is replaced.
  async function replaced() {
    const m = mapOf(w.level), globe = el('canvas', { className: 'globe' }), other = m.level !== base, both = sortModes(play.filter((x) => m.play?.includes(x))).map(modeName), modes = other && play.length && m.play?.length ? both : m.modes.map(title); setTimeout(() => drawGlobe(globe, m.picture));
    return show(`Replace ${mapName(m)}`, [stepper(STEPS, 1), el('div', { className: 'replace' }, globe, el('div', {}, el('p', {}, `While the mod is on, your version is played wherever the game offers `, el('b', { textContent: `${mapName(m)}, ${title(m.planet) || 'Space'}` }), '. Turn the mod off, and the original is back.'), el('dl', {}, el('dt', { textContent: 'Played in' }), el('dd', { textContent: modes.join(', ') || 'Unknown' })), other && muted(modes.length ? 'Only modes that both maps know work.' : 'These two maps share no game mode, so this may not be playable.'), muted('Mods that change the same map replace each other. Use only one of them at a time.')))], [{ label: 'Back', value: 'back' }, { label: 'Make the mod', value: 'next', primary: true }]);
  }
  // Step 3: the work, and then how to play it.
  async function make() {
    const bar = el('progress', { max: 100, value: 0 }), text = muted('Getting ready'), progress = (p, t) => { bar.value = p; text.textContent = t; }; show('Making your mod', [stepper(STEPS, 2), 'Holoforge writes the mod, then opens it again to check it.', bar, text], [], { locked: true, wide: w.kind === 'new' });
    try { const before = planetOf(old)?.cover ?? null; host.setTarget(target(w.blob ? await putCover(ed, w.blob) : before)); return await host.make(progress); } finally { $('dialog').close(); }
  }

  try {
    for (let at = 0; ;) {
      if (at === 0) { if (await where() !== 'next') return; at = 1; }
      const a = await (w.kind === 'new' ? details() : replaced()); if (a === 'back') { at = 0; continue; } if (a !== 'next') return; at = 1;
      let r; try { r = await make(); } catch (e) {
        if (/from the game again/.test(e.message)) { if (await show('Load the map again', 'The game or the editor was updated since you opened this map. Load it again, then export. Your changes are kept if the map itself is the same.', [{ label: 'Not now', value: false }, { label: 'Load again', value: true, primary: true }])) await host.reload(); return; }
        console.error(e); if (await show('The mod was not made', [e.message, muted('Your work is saved.')], [{ label: 'Close', value: null }, { label: 'Back', value: 'back', primary: true }]) !== 'back') return; continue;
      }
      return void await howTo(r, w.kind === 'new' ? S.project.target : null, mapOf(w.level));
    }
  } finally { for (const u of urls) URL.revokeObjectURL(u); }
}

function howTo(r, planet, map) {
  const step = (...kids) => el('li', {}, ...kids), b = (t) => el('b', { textContent: t }), part = (name, ...items) => el('section', {}, el('h3', { textContent: name }), el('ol', {}, items)), name = planet?.name ?? mapName(map), offline = planet ? planet.menus && [...new Set(planet.modes.map((m) => MODES[m]?.offline).filter(Boolean))] : null;
  const modes = planet ? planet.modes.map(modeName) : [];
  return show('Your mod is ready', [stepper(STEPS, 3), el('p', {}, `${r.summary}. `, el('code', { textContent: r.file })), el('div', { className: 'how' },
    part('Turn it on', step('Copy the file into Kyber\'s mods folder: in Kyber, open ', b('Mods'), ' and click the folder icon. Replace the old file when you export again.'), step('Restart Kyber, so it sees the new file.'), step('Add the mod to a collection and choose that collection.')),
    offline?.length > 0 && part('Play alone', step('Start the game from Kyber.'), ...offline.map((o) => { const [first, ...rest] = o.split(' > '); return step('Open ', b(first), ' > ', b(rest.join(' > ')), ' and choose ', b(name), ' as the place.'); }).slice(0, 1), offline.length > 1 && step('You also find it under ', ...offline.slice(1).flatMap((o, i, l) => [i ? (i === l.length - 1 ? ' and ' : ', ') : '', b(o)]), '.')),
    part(planet ? 'Play with others' : 'Play it', step('In Kyber, host a server with this collection.'), step('Choose the map ', b(name), planet ? ` and a mode: ${modes.join(', ')}.` : ` on ${title(map.planet) || 'Space'}.`), step('Everyone who joins needs the same mod.')),
    planet && part('Together with other mods', step('Put this mod last in the collection. If two mods change the same file, the last one counts.'), planet.menus ? step('To play with a big mod such as Battlefront Plus, export again without the offline menus and choose the planet on a Kyber server.') : step('It changes no menus, so it fits beside big mods such as Battlefront Plus.')),
    planet?.menus && el('section', { className: 'note' }, el('h3', { textContent: 'Before you turn the mod off' }), el('p', { textContent: 'Choose one of the game\'s own places in Arcade and Instant Action first. The game remembers the last choice, and your planet is gone without the mod.' })))],
  [{ label: 'Show file', keep: guard(() => api('/reveal', { method: 'POST' })) }, { label: 'Done', value: null, primary: true }], { wide: true });
}
