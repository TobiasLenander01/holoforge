# Known limits and problems

## Setting up

| Message | What to do |
|---|---|
| Battlefront II was not found | Press **Folders** on the start screen and choose the folder with `starwarsbattlefrontii.exe`. |
| That folder does not hold a complete Frosty Editor | Choose the folder with `FrostyEditor.exe`, from the full `FrostyEditor.zip`. The Mod Manager is not enough. |
| The game tools are not built yet | Run `npm run build` in the project folder. It needs the .NET SDK. |
| Preparing the game's files | Only the first time, and again after an update of the game. It takes several minutes. Keep the black window open. |
| Node.js is needed | Install [Node.js](https://nodejs.org) 22.2 or newer and start again. |
| Holoforge is already running | It opens the running one. Close the other black window if you want to start fresh. |

The game was updated? Load your map again when Holoforge asks for it.

## The game crashes while the map loads

1. Make sure Kyber has the newest file. Export again, replace the file in Kyber's mods folder, restart Kyber.
2. Use a collection with only this one mod.
3. Take back the last thing you changed, and try again. Objects from the library are the most likely cause.
4. Tell us in an issue: the map, what you changed, and the last lines of Kyber's log in `%APPDATA%\ArmchairDevelopers\Kyber\Logs`. Look through the log first and take out anything private.

## Planets of your own

- **The planet is not in Arcade or Instant Action.** Export with **Show it in the offline menus too**. If another mod changes the menus as well, only one of the two counts. Put your mod last in the collection.
- **Arcade or Instant Action behave oddly after you turned the mod off.** The game still remembers your planet. Turn the mod on again, choose one of the game's own places, then turn it off.
- **"Can't become a planet of its own yet."** Not every map can. The list in **Create a new planet** shows only those that can.
- **From scratch** is at first always a red desert. Around your land, the cliffs of the original map stay as the horizon.

## What can't be changed

- **Walking routes of bots** are baked into the map.
- **Soft light, reflections and far shadows** are baked too. The sun, sky, fog and colours can be changed.
- **The colour of water** stays as it is.
- **Collision of your own models** is a box or nothing.
- **Your own models** can't be added to some maps, because these have no simple model that new ones could be based on. Among them are Endor 02, Hoth 02, Jakku 02, Naboo 01, Naboo 02 and all space maps (their file names start with SB). Holoforge says so when you open the tool.
- **Some library objects** get a simpler look on your map, because the map lacks their material. Some can't be placed at all, for example most leafy trees on maps that have no similar ones.
- **Parts of Endor 01, Endor 04 and Scarif 02** are locked, because they store collision in a way Holoforge doesn't know.
- **Removed objects** are shrunk and sunk out of sight, because the game expects its lists to stay complete.
- **Music, textures and planets** can be shared by several maps. Holoforge says so when a change shows up elsewhere too.
- **Campaign maps** are not offered.
