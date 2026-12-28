# How it works

For people who want to change Holoforge, or make their own tools for the game.

## The parts

```
browser page (public/)  <->  local server (server.mjs, gamemaps.mjs)  <->  ModTool.exe (game/ModTool, C#)  <->  Frosty  <->  game files
```

| Where | What |
|---|---|
| `public/` | The page. `home.js` is the start screen with the steps to a new planet, `landpicker.js` the choice of land, `setup.js` the Folders window, `editor.js` the editor, `guide.js` the steps in it, `exporter.js` the steps to a mod, `gamerender.js` the 3D view (plain WebGL2), `tools/` one file per tool |
| `shared/` | Rules used by the page and by programs. `project.js` is what a project holds, with undo; `target.js` where its mod goes; `landscapes.js` makes new land; `modes.js` names the game modes |
| `server.mjs` | The web server. Answers only this computer |
| `gamemaps.mjs` | Maps, projects, saving with backups, and running the game tools one job at a time |
| `folders.mjs` | Finds the game and Frosty |
| `actions.mjs`, `holoforge.mjs`, `pictures.mjs` | Commands for programs, the command line, and drawing in a hidden browser window. See [API.md](../API.md) |
| `game/ModTool/` | Reads the game and writes mods. One `Feature.*.cs` per tool |
| `test/` | Tests without the game: `npm test` |

There are no npm packages. Node's own modules and the browser are enough.

Folders that are made while you use it, and are not part of the project: `game/cache` (maps read from the game, can be deleted), `game/projects` (your maps), `game/deleted-projects` (maps deleted on the start screen), `exports/mods`.

## From map to mod

1. `ModTool import` reads a level into `game/cache/<map>`: `scene.json` (objects, tools, limits), `transforms.bin`, `meshes.bin`, `textures.bin`, `terrain.bin` and more. If `scene.json` changes, raise `Importer.Format` and `SCENE_FORMAT` in `gamemaps.mjs` together.
2. The page shows it. A project holds only your changes, not game data.
3. `ModTool export` applies the changes to the game's files in memory, checks the result (`GameRules.cs`), writes the `.fbmod`, then opens it again and compares it with what was meant.

New files start as a copy of a simple one from the game. So everything this code does not understand keeps a value the game accepts. For the same reason, files are changed in place where possible.

Objects from other maps are not copied into the mod. The mod only lists which of the game's own files have to load with this map too.

Reading the list of maps can take minutes the first time, longer than a browser waits for an answer. So requests that come too early get status 503 with the progress, and are sent again.

## Planets of your own

`maps.json` says for each map which game modes a new planet made from it can offer (`play`), and whether it can be used as empty land (`bare`). Empty land is read with `ModTool import ... bare` into a folder of its own, `<map>-bare`: the same map without its scenery. What still belongs to the old buildings goes too: objects in the map's own layers when the project is made (`leftovers` in `shared/grounds.js`), and what can't be seen, such as invisible walls, lamplight, indoor smoke and burning wrecks, when the mod is made (`Old` in `GroundFollow.cs`). Maps with two weathers let chance pick one at the start of a match; empty land always gets the main one (`OneWeather` in `Feature.Light.cs`). `GROUNDS` in the same `grounds.js` lists the maps that the wizard offers as desert, snow and grass.

Next to the heights, each square of the ground stores three things made from them, and `HeightTree.cs` keeps them true to the new shape: the lowest and highest ground of each part, a rough copy that is never above the ground and hides what is behind hills, and how finely each patch is drawn. If the first two are too generous, the game spends its time on ground nobody sees, and the ground you do see stays blurry for longer. How finely a patch is drawn is learned from the map's own patches that are equally uneven.

The game paints the ground around the camera into one big picture, and a number in the map's `VisualTerrain` file says how big: 4096 on 29 maps, 2048 on 10. Empty land shows more ground at once than a small picture has room for, so its maps get 4096 (`Room` in `Feature.Ground.cs`). This did not cure the blurry ground on desert land in the game: the cause is still open.

The ground file holds two more trees after the heights: how strong each layer (sand, rock, gravel) is, and one colour picture over everything. Both were painted for the old land, so on new land `GroundPaint.cs` leaves only the bottom layer (on grass also one layer of near grass on top, because the bottom one is a picture for hills far away), and `GroundColour.cs` puts a soft average of the usual colours there. The layers that are seen together in one place must be a combination that map has a shader for. The combinations the map itself uses are the ones allowed; where clearing would need another one, a small spot gets its layers back. The other rules of the file are written at the top of `GroundPaint.cs`, and every export reads its result again and checks them. The stored far shadows of empty land are switched off, because they show the old hills and buildings.

Holes in the ground of empty land are closed (`HeightTree.Holes.cs`), both when it is read and when the mod is made. A square of the ground has a byte that says whether it has holes; it is set for exactly those squares in all maps that were checked.

`NewMap.Move.cs` gives a changed map its own copy of every file that is different, and of every file that refers to one of those, down to the level itself. Everything else is loaded from the original map. Each copy is turned back and compared with its original, byte for byte. So the original map stays as it was, and only menus and texts are changed files of the game.

A project remembers `base` (`"bare"`, or nothing for the whole map) and `target`. Both go to `ModTool export`:

- `{ "kind": "new", "name", "path", "modes", "menus", "cover" }`: a planet of its own. `path` is made from the first name and never changes after that, so a new version of the mod stays the same planet.
- `{ "kind": "replace", "level" }`: a map of the game. Without a target, the map the project is based on is replaced.

`landscapes.js` always gives the same land for the same settings. It works out the playing field from the places where players start (`features.ground.spots`), keeps that field walkable, and fades into the original ground at the edge. The result is stored like any other change of the ground, so undo, saving and the exporter need nothing special.

## Rules of the game's files

A mod that breaks one of these opens fine in Frosty, but crashes the game while the map loads. The untouched game follows all of them. `GameRules.cs` stops the export if a mod does not.

| Rule | What happens otherwise |
|---|---|
| Every file that is referred to loads with the same map, or before it. | Crash on loading |
| A `SchematicsAsset` needs its `ClassInfoAsset` (`..._class`). Only the name in `InstanceType` links them; it is not listed as a dependency. | Crash at "Spawning server entities" |
| A shader preset (`..._graph/blocks`) and a model's settings (`..._mesh/blocks`) name pictures by the **inner** id of the texture, not by its file id. All of them have to load, also the default pictures of a preset that the model replaces. | Crash while the bundle loads. The first four bytes of the picture's id can show up in the crash log |
| Every model has a row in the `MeshVariationDatabase` of the bundle it loads with. | Model missing or crash |
| `MaterialId` in that row belongs to one material only, and is the name of a "Names" block in the model's `_mesh/blocks` file. | Crash on loading |
| A boundary (`VolumeVectorShapeData`) is a closed line of 4 to 195 corners that never crosses itself. Holds for all 504 in the game. | Not known; the export refuses it |
| Every planet (`PlanetInformationAsset`) loads with the entries of all of its maps. | Not known; the export checks it |
| A settings block with the hash 0 is the empty block, and stays 0. | Crash on loading |

How to find the next one: the crash log of Kyber (`%APPDATA%\ArmchairDevelopers\Kyber\Logs`) shows the last bundle that was loaded and the registers. Look for a number from there inside the files the mod brings, compare with a mod that works, form a rule, and check it against *all* of the game's own files before adding it.

## Terrain

When the ground changes, `GroundFollow.cs` moves what stands on it but has no model: spawn points, command posts, areas, cameras, effects. `NavMesh.cs` bends the walking routes of bots, without adding or removing any.

`HeightTree.cs` reads the heights straight from the `TerrainStreamingTree` file: squares of samples in several sizes, the coarse ones covering the whole map. The low/high pairs beside them and the shapes used for hiding things have to follow every change. Campaign maps keep parts of the ground in other files; those are not supported.

## Building

`npm run build` builds `game/ModTool` against your Frosty folder. That folder comes from the first of these that is set: `-p:Frosty=...`, the variable `HOLOFORGE_FROSTY`, the choice in the Folders window, or a folder `frosty` in the project.

Before you send a change:

1. Run `npm test`.
2. If you touched `ModTool`, load a map, export it, and play it in a private match. The tests don't need the game, so they can't tell whether the game accepts a mod.

Never add files of the game, or mods that contain them, to the repository.
