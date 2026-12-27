// Finds the game and Frosty on this computer, and remembers a folder that was chosen by hand. Everything here only reads.
import { promises as fs } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { execFile, spawn } from 'node:child_process';

const STEAM_ID = '1237950', GAME = 'STAR WARS Battlefront II';
const KINDS = {
  game: { name: 'Battlefront II', files: ['starwarsbattlefrontii.exe'], inside: [GAME, `common/${GAME}`, `steamapps/common/${GAME}`] },
  frosty: { name: 'Frosty Editor', files: ['FrostySdk.dll', 'FrostyCore.dll', 'Plugins/MeshSetPlugin.dll', 'Profiles/StarWarsIISDK.dll'], inside: ['FrostyEditor'] },
};
const system32 = (f) => path.join(process.env.SystemRoot ?? 'C:\\Windows', 'System32', f);
const isFile = (f) => fs.stat(f).then((s) => s.isFile(), () => false);
const complete = async (kind, dir) => (await Promise.all(KINDS[kind].files.map((f) => isFile(path.join(dir, f))))).every(Boolean);

// Accepts the folder itself, a file in it, or a folder just above it. Returns the right folder or null.
export async function settle(kind, given) {
  const text = String(given ?? '').trim().replace(/^"+|"+$/g, ''); if (!text || !path.isAbsolute(text)) return null;
  const at = path.normalize(text), start = await isFile(at) ? path.dirname(at) : at;
  for (const dir of [start, ...KINDS[kind].inside.map((d) => path.join(start, d))]) if (await complete(kind, dir)) return path.resolve(dir);
  return null;
}

// One value of the Windows registry, or null.
const registry = (key, value) => new Promise((resolve) => {
  if (process.platform !== 'win32') return resolve(null);
  execFile(system32('reg.exe'), ['query', key, '/v', value], { windowsHide: true, timeout: 5000 }, (e, text) => resolve(e ? null : /\sREG_(?:EXPAND_)?SZ\s+(.+?)\s*$/m.exec(text)?.[1] ?? null));
});
// Steam lists its game folders in a text file: "path" "D:\\SteamLibrary"
export const steamLibraries = (text) => [...text.matchAll(/"path"\s+"((?:[^"\\]|\\.)*)"/g)].map((m) => m[1].replace(/\\(.)/g, '$1'));

// Places where the game may be, the surest first.
async function* gamePlaces() {
  for (const key of [`HKLM\\SOFTWARE\\EA Games\\${GAME}`, `HKLM\\SOFTWARE\\WOW6432Node\\EA Games\\${GAME}`]) yield registry(key, 'Install Dir');
  yield registry(`HKLM\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\Steam App ${STEAM_ID}`, 'InstallLocation');
  const steam = await registry('HKCU\\Software\\Valve\\Steam', 'SteamPath') ?? await registry('HKLM\\SOFTWARE\\WOW6432Node\\Valve\\Steam', 'InstallPath');
  if (steam) { yield steam; yield* steamLibraries(await fs.readFile(path.join(steam, 'steamapps', 'libraryfolders.vdf'), 'utf8').catch(() => '')); }
  const epic = path.join(process.env.ProgramData ?? 'C:\\ProgramData', 'Epic', 'EpicGamesLauncher', 'Data', 'Manifests');
  for (const f of await fs.readdir(epic).catch(() => [])) if (f.endsWith('.item')) { const m = await fs.readFile(path.join(epic, f), 'utf8').then(JSON.parse).catch(() => null); if (/battlefront/i.test(m?.DisplayName ?? '')) yield m.InstallLocation; }
  for (const d of [process.env.ProgramFiles, process.env['ProgramFiles(x86)']]) if (d) for (const s of ['EA Games', 'Origin Games', 'Epic Games', 'Steam']) yield path.join(d, s);
}
// Frosty has no installer, so it leaves no trace in Windows. It is looked for where people usually unpack it.
async function* frostyPlaces(root) {
  yield process.env.HOLOFORGE_FROSTY; const home = os.homedir();
  for (const base of [root, path.dirname(root), path.dirname(path.dirname(root)), ...['Downloads', 'Desktop', 'Documents', 'OneDrive\\Desktop', 'OneDrive\\Documents', ''].map((d) => path.join(home, d)), 'C:\\', 'D:\\', 'E:\\'])
    for (const d of await fs.readdir(base, { withFileTypes: true }).catch(() => [])) if (d.isDirectory() && /frosty/i.test(d.name)) yield path.join(base, d.name);
}
export async function search(kind, root) {
  for await (const place of kind === 'game' ? gamePlaces() : frostyPlaces(root)) { const dir = await settle(kind, place); if (dir) return dir; }
  return null;
}

// root: the folder "game" of Holoforge. Only folders chosen by hand are kept in its settings.json; the others are found again at every start.
export function createFolders({ root, writeSafely, HttpError, find = search, tools }) {
  const file = path.join(root, 'settings.json'), found = {};
  const settings = async () => { try { const s = JSON.parse(await fs.readFile(file, 'utf8')); return s && typeof s === 'object' ? s : {}; } catch { return {}; } };
  async function one(kind, chosen) {
    const own = chosen ? await settle(kind, chosen) : null; if (own) return { path: own, how: 'chosen' };
    if (!found[kind] || !await complete(kind, found[kind])) found[kind] = await find(kind, root);
    return { path: found[kind], how: found[kind] ? 'found' : 'missing', ...(chosen && { lost: String(chosen) }) };
  }
  async function status() { const s = await settings(), [game, frosty, ready] = await Promise.all([one('game', s.game), one('frosty', s.frosty), isFile(tools)]); return { game, frosty, tools: ready }; }
  return {
    status,
    // Both folders, or an error that makes the start screen ask for them.
    async need() {
      const s = await status(), lacks = ['game', 'frosty'].filter((k) => !s[k].path).map((k) => KINDS[k].name);
      if (lacks.length) throw new HttpError(428, `${lacks.join(' and ')} ${lacks.length > 1 ? 'were' : 'was'} not found. Choose the folder on the start screen, or with "node holoforge.mjs folders".`);
      if (!s.tools) throw new HttpError(428, 'The game tools are not built yet. Run "dotnet build game/ModTool -c Release" in the folder of Holoforge.'); return { game: s.game.path, frosty: s.frosty.path };
    },
    // A path keeps that folder; null goes back to finding it automatically.
    async choose(wanted) {
      const s = await settings();
      for (const kind of Object.keys(KINDS)) {
        if (wanted?.[kind] === undefined) continue; if (wanted[kind] === null) { delete s[kind]; delete found[kind]; continue; }
        s[kind] = await settle(kind, wanted[kind]) ?? (() => { throw new HttpError(400, kind === 'game' ? 'Battlefront II is not in that folder. Choose the folder that holds starwarsbattlefrontii.exe.' : 'That folder does not hold a complete Frosty Editor with support for Battlefront II. Choose the folder that holds FrostyEditor.exe.'); })();
      }
      await fs.mkdir(root, { recursive: true }); await writeSafely(file, JSON.stringify(s, null, 2)); return status();
    },
  };
}

// The normal Windows window for picking a folder. Web pages may not see full paths, so the server opens it. Resolves to null when it was cancelled.
export function pickFolder(kind, start) {
  const script = `[Console]::OutputEncoding=[Text.Encoding]::UTF8; Add-Type -AssemblyName System.Windows.Forms; $o=New-Object System.Windows.Forms.Form -Property @{TopMost=$true;ShowInTaskbar=$false;Opacity=0;StartPosition='CenterScreen'}; $o.Show(); $o.Activate();
$d=New-Object System.Windows.Forms.FolderBrowserDialog; $d.Description=$env:HF_TEXT; $d.ShowNewFolderButton=$false; if($env:HF_START){$d.SelectedPath=$env:HF_START}; if($d.ShowDialog($o) -eq 'OK'){[Console]::Write($d.SelectedPath)}; $o.Close()`;
  return new Promise((resolve, reject) => {
    const child = spawn(system32('WindowsPowerShell\\v1.0\\powershell.exe'), ['-NoProfile', '-STA', '-ExecutionPolicy', 'Bypass', '-Command', script], { windowsHide: true, env: { ...process.env, HF_TEXT: `Choose the folder of ${KINDS[kind].name}`, HF_START: start ?? '' } });
    let text = ''; child.stdout.setEncoding('utf8').on('data', (d) => (text += d)); child.on('error', () => reject(new Error('The window for choosing a folder could not be opened. Type the path instead.'))); child.on('close', () => resolve(text.trim() || null));
  });
}
