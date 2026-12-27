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
- **From scratch** starts on desert, snow or grass. Each takes its ground, sky and light from a map of the game, and the far landscape of that map stays as the horizon.
- **New land has one kind of ground** all over: sand, snow or grass. Rock and roads of the old land are removed from it. A little of them can stay at the edge of the new land. Shadows far away are off, unless you choose **Draw while playing** in **Sky and light**.
- **A planet with grass is not in Instant Action.** The map it is made from has no Supremacy and no missions, so only Arcade can offer it. Desert and snow are in both.
- **Dark shadows or tufts of grass come and go on new grass land when you turn the camera.** A known fault of planets from scratch that is not solved yet.
- **Ground is blurry until you come closer.** On new desert and grass land it can also stay blurry close by. That is not solved yet. The game draws sharp ground piece by piece, and only 1 piece per frame with **Texture quality** on low, 2 on medium and 4 on high or ultra. Bare land shows much more ground at once than a map full of buildings, so there it is easier to see. Set **Texture quality** to high or ultra in the game's video options.

## What can't be changed

- **Walking routes of bots** go up and down with the ground, but their paths stay those of the original map. Bots don't know about new objects, or about slopes that became too steep.
- **Soft light, reflections and far shadows** are baked too. The sun, sky, fog and colours can be changed.
- **The colour of water** stays as it is.
- **Collision of your own models** is a box or nothing.
- **Your own models** can't be added to some maps, because these have no simple model that new ones could be based on. Among them are Endor 02, Hoth 02, Jakku 02, Naboo 01, Naboo 02 and all space maps (their file names start with SB). Holoforge says so when you open the tool.
- **Some library objects** get a simpler look on your map, because the map lacks their material. Some can't be placed at all, for example most leafy trees on maps that have no similar ones.
- **Parts of Endor 01, Endor 04 and Scarif 02** are locked, because they store collision in a way Holoforge doesn't know.
- **Removed objects** are shrunk and sunk out of sight, because the game expects its lists to stay complete.
- **Music, textures and planets** can be shared by several maps. Holoforge says so when a change shows up elsewhere too.
- **Campaign maps** are not offered.
