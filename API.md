# Holoforge for programs

Everything the editor can do also works without clicking: from the command line, over HTTP, or from Node. All three use the same commands and the same saved projects. The editor may be open at the same time. It takes over changes within two seconds, as one step that Ctrl+Z undoes.

## Command line

```
node holoforge.mjs guide                         every command with its arguments and an example (JSON)
node holoforge.mjs maps                          the maps of the game
node holoforge.mjs new Naboo_03 "My map"         a new project; reads the map from the game if needed (about a minute)
node holoforge.mjs new Naboo_03 "My planet" --planet            the same, but the mod becomes a planet of its own
node holoforge.mjs new empty "My planet" '{"ground":"snow","kind":"dunes"}'    a new planet from empty land; ground: desert, snow or grass
node holoforge.mjs describe my-map               the map: start point, light values and ranges, music tracks, ground, limits, changes
node holoforge.mjs run my-map commands.json      carries out commands; "-" reads them from the input, --dry saves nothing
node holoforge.mjs library                       makes the library of all objects of the game (once)
node holoforge.mjs view my-map out.png '{"from":[660,480,-10],"to":[700,440,60]}'
node holoforge.mjs export my-map                 makes the mod in exports/mods
node holoforge.mjs folders                       where the game and Frosty were found
node holoforge.mjs folders game "D:\Games\STAR WARS Battlefront II"   chooses a folder; "auto" finds it again
```

Answers are JSON on the output. Progress and errors go to the error output, and an error ends with exit code 1.

## A list of commands

```json
[
  { "do": "find", "name": "tree poplar", "limit": 2, "as": "poplars" },
  { "do": "shape", "brush": "raise", "at": [900, 300], "radius": 60, "metres": 15 },
  { "do": "scatter", "ids": "poplars", "at": [900, 300], "radius": 60, "count": 80, "apart": 5, "avoid": 4, "seed": 7, "as": "wood" },
  { "do": "size", "ids": "wood", "by": 1.1 },
  { "do": "light", "mood": "evening", "set": { "sunTurn": 120 } }
]
```

- Commands run in order. If one fails, nothing at all is saved, and the message names the command and the reason.
- `"as"` names a result; later commands in the same list use that name as `ids`. `ids` also takes a number, a list, or a search such as `{ "name": "crate", "near": [680, 40], "radius": 20 }`.
- Metres. X and Z lie flat, Y is up. Angles are in degrees. Colours are 0 to 1, in linear light.
- The map's own objects keep their numbers. Copies and own models are numbered again on every save, so find them again in the next list.
- Water and lights that belong to an object go along with it. `"family": false` changes one object alone.
- Files are full paths on this computer. They are copied into the project.

`guide` always lists the present commands. In short: `find`, `models`, `move`, `turn`, `size`, `copy`, `scatter`, `remove`, `restore` for objects; `height`, `shape`, `new land`, `heights`, `paint`, `original ground`, `water` for the ground; `boundary` for how far players may go; `target` for where the mod goes; `light`, `sky`; `song`, `track`; `planet`; `textures`, `texture`; `add model`, `place`, `model`; `library`, `place asset` for objects from other maps; `title`, `original`.

## New planets

`new land` shapes the whole playing field, in place of everything done to the ground so far. The same `seed` gives the same land again.

```json
[
  { "do": "new land", "kind": "valley", "height": 45, "size": 150, "rough": 0.3, "seed": 12 },
  { "do": "target", "planet": "My planet", "modes": ["Blast", "Mode9"], "menus": true, "cover": "C:\\Pictures\\cover.jpg" }
]
```

- `guide` lists the kinds of land with their limits (`lands`) and the game modes (`modes`). `describe` shows which modes this map can offer (`play`).
- `target` chooses where the mod goes: `planet` for a planet of its own, or `replace` with the name of a map (`"original"` for the one the project is based on). It is remembered.
- `menus` puts the planet into Arcade and Instant Action. Set it to `false` to play together with big mods that change the menus too.
- `description` is the text on the loading screen and in the menus, up to 330 letters, the same for every mode. Without it, a planet from empty land gets a plain sentence with its name.
- `places` names the command posts (`A` to `H`), the whole area (`area`) and the planet (`planet`). The planet's name is the small line above the name of the map while it loads. Without it, a planet from empty land uses its own name there.
- `cover` is a JPG of 1920 x 1080 for Kyber's server list. Without one, `export?prepare` and the command line take a picture of the map.
- A planet keeps its id when you rename it, so a new version of the mod stays the same planet.

## Boundary

`boundary` shows or changes the outlines that players may not leave without "Return to the battle". Computer players ignore them. Every mode has one outline for each team and stage.

```json
[
  { "do": "boundary" },
  { "do": "boundary", "mode": "Mode9", "whole": true },
  { "do": "boundary", "mode": "Mode1", "points": [[500, -420], [1230, -420], [1230, -60], [500, -60]] },
  { "do": "boundary", "mode": "Mode1", "wider": 25 }
]
```

- `whole` gives all stages and both teams one outline that holds all of theirs. `points` sets the corners yourself, 3 to 200 of them. `wider` moves the present outline out, or in when below zero.
- The answer lists every outline, and in `outside` how many starting places and posts it leaves out.
- `original` with `"what": "boundary"` puts everything back.

## Land from another program

`heights` takes the ground from a file: float32, little-endian, row by row from low z to high z, 1 metre apart. NaN leaves the ground as it is.

`paint` puts two layers, such as snow and rock, over the grass of a planet from empty land. So far only Kashyyyk is known to work. The file, little-endian:

- `HFPT`, then int32 version (1) and int32 number of rasters, the finest first.
- Each raster: float32 `x`, `z`, `step` in metres, int32 `width`, `height`, `channels` (2), then the strengths, 0 to 255, both channels of a point next to each other. The first layer covers the second.

Give the layers their looks with `texture`: on Kashyyyk the base is `T_KashyyykBase_Grass_01`, the first layer `T_KashyyykBase_Sand_Waves_01` and the second `T_Naboo_CliffDistance_02_C`.

```json
[
  { "do": "heights", "file": "C:\\Land\\valley.f32", "x": 0, "z": -500, "wide": 1024, "long": 1024 },
  { "do": "paint", "file": "C:\\Land\\snow.bin" },
  { "do": "add model", "files": "C:\\Land\\mountain.glb", "name": "Mountain", "collision": "none", "backdrop": true, "at": [-1700, 60, 750], "as": "peak" }
]
```

`"backdrop": true` is for scenery far away: the model keeps its detail up to 1 km and stays visible beyond.

## A good way to work

1. `describe` the project, then `find` or `models` to see what is there.
2. Try a list with `--dry`, then run it.
3. `view` it and look at the picture. `"gameLight": true` shows the edited light, `{"object": 120}` goes to an object, `"select": [120]` marks it.
4. `export`. The exporter reads the finished mod again and refuses a damaged one. How it looks and plays only the game can show.

## HTTP

The running editor listens on `http://localhost:4178`, for this computer only. Bodies and answers are JSON; errors are `{ "error": "..." }` with a status of 400 or higher. 428 means that a folder or the game tools are missing. 503 means that the maps are still being read from the game, with the progress in `waiting`: send the same request again after a moment. The first time takes several minutes.

| Request | Does |
|---|---|
| `GET /api/guide` | the commands |
| `GET /api/maps`, `POST /api/maps/<map>/load` | lists maps; reads one from the game (a job). `empty.id` is the map without its scenery, for a planet from scratch |
| `GET /api/projects`, `POST /api/projects` `{ "map", "title", "base", "land", "target" }` | lists; creates. `"base": "bare"` starts from empty land, shaped by `land` (as in `new land`). `target`: `{ "kind": "new", "name", "modes", "menus" }` or `{ "kind": "replace", "level" }` |
| `GET /api/projects/<id>/describe` | the map and what is changed |
| `POST /api/projects/<id>/run` `{ "commands": [...], "dry": false }` | carries out commands: `{ "saved", "revision", "results" }` |
| `POST /api/projects/<id>/view` `{ "from", "to", "width", "height", ... }` | a PNG of the map |
| `POST /api/projects/<id>/export?prepare` `{}` | makes the mod (a job); `prepare` first finishes planet pictures, movies and the cover |
| `POST /api/assets` `{}`, `GET /api/assets` | makes the library (a job); reads it |
| `GET /api/folders`, `POST /api/folders` `{ "game": path or null, "frosty": path or null }` | where the game and Frosty are; chooses a folder, `null` finds it automatically |
| `GET /api/job` | progress of the running job: `{ "state", "percent", "text", "result", "error" }` |

Only one job runs at a time. `view` and `prepare` use a hidden window of Edge or Chrome, which must be installed.

## From Node

`actions.mjs` exports `runCommands({ raw, folder, files }, commands)`, `describe(...)` and `guide()`. They read a project and return the changed one without saving it. The modules in `shared/` hold the rules both the page and the commands use.
