// The window that shows where the game and Frosty are. Both are found automatically when possible, and can be chosen by hand.
import { el, icon, button, api, show, group, muted } from './ui.js';

const FROSTY = 'https://github.com/CadeEvs/FrostyToolsuite/releases';
const KINDS = [
  ['game', 'Battlefront II', () => 'The folder with starwarsbattlefrontii.exe. Holoforge only reads from it.'],
  ['frosty', 'Frosty Editor', () => ['A free program that Holoforge uses to read the game\'s files. Download FrostyEditor.zip, version 1.0.6.4 (beta 2 or newer), from the ', el('a', { href: FROSTY, target: '_blank', rel: 'noopener', textContent: 'Frosty page' }), ', unpack it, and choose that folder.']],
];
const HOW = { found: 'Found automatically', chosen: 'Chosen by you', missing: 'Not found' };

// Resolves to the folders as they are when the window closes.
export async function showFolders() {
  let state = await api('/folders'); const box = el('div', { className: 'folders' }), problems = {};
  // Problems are shown at the folder itself, because messages in the corner lie behind this window.
  const attempt = async (kind, typed, work) => { try { delete problems[kind]; await work(); draw(); } catch (e) { problems[kind] = { text: e.message, typed }; draw(); } };
  const set = (kind, value) => attempt(kind, value, async () => { state = await api('/folders', { method: 'POST', body: JSON.stringify({ [kind]: value }) }); });
  const browse = (kind) => attempt(kind, undefined, async () => { const { path } = await api(`/folders/${kind}/pick`, { method: 'POST', body: '{}' }); if (path) await set(kind, path); });
  function draw() {
    box.replaceChildren(...[...KINDS.map(([kind, name, hint]) => {
      const f = state[kind], bad = problems[kind], input = el('input', { type: 'text', value: bad?.typed ?? f.path ?? '', placeholder: 'Paste the path of the folder here', ariaLabel: `Folder of ${name}`, spellcheck: false });
      input.onchange = () => { if (input.value.trim()) set(kind, input.value); };
      return el('section', { className: `folder ${f.how}` }, el('div', { className: 'head' }, icon(f.path ? 'check' : 'close'), el('b', { textContent: name }), el('small', { textContent: HOW[f.how] })),
        group(input, button('Browse', () => browse(kind), { ico: 'folder' }), f.how === 'chosen' && button('Automatic', () => set(kind, null), { ico: 'reset', title: 'Find this folder automatically again' })),
        bad && el('p', { className: 'warn', role: 'alert', textContent: bad.text }), f.lost && muted(`"${f.lost}" is not there any more.`), el('p', { className: 'muted' }, hint()));
    }), !state.tools && el('section', { className: 'folder missing' }, el('div', { className: 'head' }, icon('close'), el('b', { textContent: 'Game tools' }), el('small', { textContent: 'Not built yet' })),
      el('p', { className: 'muted' }, 'Run this once in the folder of Holoforge. It needs the .NET SDK.'), el('code', { textContent: 'dotnet build game/ModTool -c Release' }))].filter(Boolean));
  }
  draw(); await show('Folders', box, [{ label: 'Done', value: true, primary: true }], { wide: true }); return api('/folders');
}
