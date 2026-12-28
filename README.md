# Holoforge

A map editor for **STAR WARS Battlefront II (2017)**. Create a new planet from scratch, or change one of the game's own maps, in your browser. Holoforge makes a mod for [Kyber](https://kyber.gg) from it.

![The editor with a map open](docs/editor.jpg)

- **New planets:** choose a kind of land (hills, dunes, a valley, mountains and more) or start from a map of the game. Your planet gets its own name and place in the game and replaces nothing.
- **Objects:** move, turn, resize, copy and remove anything on the map.
- **Library:** about 12,000 objects from every map of the game, with search, categories and pictures.
- **Your own models:** bring in GLB or OBJ files.
- **Terrain and water:** raise, lower, smooth and flatten the ground. Objects and spawn points move with it.
- **Boundary:** see and drag the outlines where players are told to return to the battle, for every mode, team and stage.
- **Textures, sky and light:** replace pictures, change colours, use your own sky.
- **Music:** listen to, replace or silence every track of a map.
- **Planet:** your own planet in the menu and on the loading screen, with your own name and description.
- **Works without clicking too:** programs and AI assistants can do all of this through [commands](API.md).

Holoforge only reads the game folder and never changes it. A mod changes the game only while it is switched on.

## What you need

| | |
|---|---|
| Windows 10 or 11 | |
| STAR WARS Battlefront II (2017) | Up to date. Tested with the Steam version; copies from the EA app and Epic Games are looked for too |
| [Node.js](https://nodejs.org) 22.2 or newer | Runs the editor |
| [.NET SDK](https://dotnet.microsoft.com/download) 10 | Builds the game tools, once |
| [Frosty Editor](https://github.com/CadeEvs/FrostyToolsuite/releases) 1.0.6.4, beta 2 or newer | Reads the game's files. Get `FrostyEditor.zip`, not the Mod Manager |
| [Kyber](https://kyber.gg) | Plays the mods |

## Set it up

1. Download this project (**Code > Download ZIP**, or `git clone`) and unpack it to a short path such as `C:\Holoforge`.
2. Unpack `FrostyEditor.zip` to a folder of its own.
3. Double-click **`Start Holoforge.cmd`**. The editor opens in your browser. Keep the small black window open while you work.
4. The **Folders** window opens when something is missing. The game is normally found by itself. Choose your Frosty folder there.
5. Open a terminal in the project folder and build the game tools:
   ```
   npm run build
   ```
6. Press **Done** in the Folders window. The first time, Frosty prepares the game's files, which takes several minutes. The page shows how far it is. Then the list of maps appears; from then on it is there at once.

Then follow [your first mod](docs/first-mod.md).

## How it finds the game

Holoforge looks in the places where the EA app, Steam (all of its library folders) and Epic Games write down where the game is. If you moved the game or have more than one copy, press **Folders** on the start screen and choose the folder yourself. **Automatic** goes back to finding it. Only folders you chose are saved, in `game/settings.json`.

## Good to know

- Bots keep to the walking routes of the original map. The routes follow the ground you shape, but don't know about objects you move or add, so keep main routes clear.
- Your own models are walk-through or have a simple box as collision, not their exact shape.
- Baked light stays as it is: soft light, reflections and far shadows do not follow your changes.
- Mods that change the same map replace each other. Use one mod per map, or give your map a planet of its own.
- To play a planet of your own together with big mods such as Battlefront Plus, switch off "Show it in the offline menus too" when you export.
- Test on a private match before you share a mod.

More in [known limits and problems](docs/problems.md).

## Documentation

- [Your first mod](docs/first-mod.md): from an idea to playing it in Kyber
- [Known limits and problems](docs/problems.md): what does not work, and what to do about crashes
- [Holoforge for programs](API.md): command line, HTTP and Node
- [How it works](docs/how-it-works.md): for developers, with what we learned about the game's files

## Licence and thanks

Holoforge is free software under the [GNU General Public License, version 3](LICENSE) or later.

It builds on [Frosty Toolsuite](https://github.com/CadeEvs/FrostyToolsuite), which reads the game's files and writes the mods. What the community found out about the game's terrain files, for example in the [Expanded Level Editor](https://github.com/windwo1/ExpandedLevelEditor), helped too. Frosty is not part of this project; you download it yourself.

This is a fan project. It is not made, supported or approved by Electronic Arts, DICE, Lucasfilm, Disney, Kyber or Frosty. It contains no files of the game. All names and trademarks belong to their owners. Share only music, pictures and models that you are allowed to share.
