# Live Terrain Glitch Fix Progress & Handoff

> **Last Updated:** 2026-12-29, 15:40 (lab run 6 and live tests, section 20). The user is away for a few days, so nothing can be tested in the game until they are back.
> **Workspace:** branch `new-planets`, pushed as work in progress. `handoff-tools/` (the lab), `exports/` (test mods, pictures) and `handoff.md` are not in git, they only exist on the user's PC.
> **Status: NOT FIXED YET, but the cause is much clearer (section 20).** The game never stops repainting the ground, even when the player stands still, and throws finished squares away while doing so. With its own limit of 4 squares per picture the ground stays blurry. **TWO values together** make the real terrain sharp: `VisualTerrain.TextureRenderJobCount 32` AND `VisualTerrain.TextureRenderJobsLaunchedPerFrameCountMax 32` (one alone does nothing, sections 18 and 19 were wrong about that). **A map can not set them:** its command objects do nothing in the released game. **Open:** (1) what makes the game repaint forever, (2) otherwise a way to set the two values for players.

If this session runs out of credits, any model can resume immediately from the **Live Checklist** below without re-doing investigation.

---

## 1. Hard Rules & Safety Constraints
- **NEVER modify the game folder** (`D:\SteamLibrary\steamapps\common\STAR WARS Battlefront II`). Always verify `Test-Path "D:\SteamLibrary\steamapps\common\STAR WARS Battlefront II\ModData"` is `False` after running `ModTool`.
- **NEVER touch Kyber's mods folder** (`%APPDATA%\ArmchairDevelopers\Kyber\Mods`). Write exported mods only under `exports/`.
- **NEVER delete user projects** in `game/projects/` (`red-dunes`, `green-valley`, `frost-hills`, `alderaan-thawing-forest`, `my-cloning-facility`, `s7-levels-kashyyyk-02-kashyyyk-02`).
- **NEVER commit or push to git** or download external binaries unless explicitly asked.
- **PowerShell 5.1 shell**: Do not use `&&` or `||` (use `;` and check `$LASTEXITCODE`). Pipe multi-line Python scripts via `@' ... '@ | python -`.
- **Offline tests only**: When giving in-game test steps, always use **Arcade > Team Battle** or **Instant Action** (never online modes or Blast).

---

## 2. Suspected Root Cause (Gemini's theory; plausible, NOT proven in the game)
Binary inspection established:
1. Across the blurry areas (e.g. Geonosis `Mode9` Command Post B in `handoff-tools/screenshots/08-6549.webp`), `HeightfieldTree` leaves are uniform `64 m` (Level 7), `StreamingNodes` are uniform `64 m` (0 external chunks), `TerrainMaskTree` is uniform `32 m`, and `TerrainColorTree` is uniform `256 m`.
2. Frostbite 3's `VisualTerrain` composites all `__2d__` terrain layers at runtime into a fixed-size GPU `VirtualTextureAtlas` (`max 4096 × 4096` = **1,024 pages** of `128 × 128` texels for the entire `8 km × 8 km` 13-level quadtree). On stripped bare maps or wide flattened areas, thousands of un-occluded flat quadtree tiles (receiving `0` `TextureDetailSlopeBoost`) exceed the 1,024-page cache and `TextureClodCutoffPriority` budget, falling back to coarse `32–64 m` ancestor pages (`2–4 px/m`) right next to sharp `64 px/m` pages along 90° virtual-texture tile boundaries.
3. **Corrected by Claude.** Gemini wrote that `VisualTerrainSettings` can't be reached because it sits in the encrypted program file. That is probably wrong: a level can carry a `ConsoleCommandEntityData`, and shipped files use one to change render settings (section 7). Whether `VisualTerrain.*` commands work that way is unproven.
4. `TerrainColorTree` BC3 alpha on Geonosis still holds an old road loop (`alpha=0` on roads, `255` elsewhere), previously untouched by `GroundColour.Soften` / `Paint`.

---

## 3. Architecture of the Fix
- **Hybrid Native-Physics + High-Res Static-Mesh Terrain (`game/ModTool/GroundMesh.cs`)**:
  - Keeps `TerrainEntityData` (`Visible = true`) and `HeightTree` active underneath (`~2.4 cm` below mesh) for exact native physics/raycasts/vehicles, footstep audio, water, `60–100 cm` 3D swaying grass tufts, and `8 km` horizon mountains.
  - `HeightTree.MaximizeDetail(...)` sets `detail = 255` on covered patches so `VisualTerrain` never simplifies valleys above the overlay.
  - Seamless `128 m × 128 m` (`1.0 m` grid, `129 × 129 = 16,641` verts) `SS_PropsPreset` `RigidMeshAsset` chunks using `LodGroups/LodGroupGenericGargantuan` (`LOD0` to `1 km`, visible to `15 km`), tapered smoothly over the outer `16 m` rim to `-15 cm` beneath untouched terrain.
  - Per-chunk integer `yOrigin` + `HalfStep(maxLocal + 0.25f)` ceiling snapping guarantees `0.000000 m` bit-exact Float16 chunk borders.
  - Tangent convention verified against `shared/modelfile.js` (`T = normalize(1, dhdx, 0)`, `tw = -1`) and outward-facing skirt winding verified.
  - **Unpainted biomes**: `2048 × 2048` (`16 m × 16 m` = `128 px/m`) dual-phase variance-preserving super-tile (`_cs` matte smoothness `A ≈ 28`, snow `46`; `_nam` `B = 25, A = 0`), gently harmony-calibrated toward donor `GroundColour` median when not user-replaced.
  - **Painted multi-layer maps (`Alderaan Thawing Forest`)**: `1024 × 1024` (`4 m × 4 m` = `256 px/m`) pure layer tiles + `M = 2` Wang simplex (`Period = 4 m`) `2048 × 2048` transition atlases (`64 × 64` px cells with `8 px` gutter / `48 × 48` inner = `48 px/m`, falling back to `32 × 32` cells if >4,096 keys) with isolated per-cell mip generation (mips 1..3).

---

## 4. Live Step-by-Step Checklist
- [x] **Checkpoint A**: Create `terrain-fix-progress.md` & read `shared/modelfile.js` tangent convention (`T=(1,dhdx,0), tw=-1`).
- [x] **Step 1**: Edit `Feature.cs` (`TexturesFeature` before `GroundFeature`, `ReplacedTextures`, idempotent `Bring`), `GameAssets.cs` (`Cargo.Here`), `Feature.Textures.cs` (record `ReplacedTextures`).
- [x] **Step 2**: Edit `ModelAssets.cs` (`Donor.Resolve` + global `SS_PropsPreset` fallback + `Texture(..., customMips)` overload + safe `m_texCoordRatios.Count > 1`), `Feature.Models.cs`.
- [x] **Step 3**: Edit `GroundColour.cs` (BC3 alpha helpers, `Paint` alpha=0, `Soften` median alpha, `Check`/`CheckPainted`, `MedianRgb`).
- [x] **Step 4**: Edit `HeightTree.cs` (`MaximizeDetail`).
- [x] **Step 5**: Create `game/ModTool/GroundMesh.cs` and wire into `game/ModTool/Feature.Ground.cs`.
- [x] **Checkpoint B**: `npm run build` (`0` errors) and `npm test` (`146/146` pass, `0` fail).
- [x] **Step 6**: `handoff-tools/verify_terrain_mod.py`. Gemini wrote it but never ran it to the end; Claude fixed six mistakes (missing base map argument, planet files under `custom/` skipped, terrain file name, 64-bit numbers, rim counted as poke-through, 28-byte vertices).
- [x] **Checkpoint C (Claude)**: Exported Red Dunes, Green Valley and Frost Hills with the mesh ground, for the first time. No `ModData` in the game folder.
- [x] Alderaan Thawing Forest with the mesh ground: PASSES the verifier (1176 pieces, nothing poking through), but costs a lot: 835 MB against 546 MB before, about 11 minutes to export, 6.4 GB of memory. That has to come down if the mesh ground is the one we keep.
- [x] **Checkpoint D (Claude)**: verifier PASSES on Red Dunes (117 pieces), Green Valley (158), Frost Hills (219). Renders look sharp and without squares. This proves the data is consistent, NOT how the game draws it.
- [x] **Track A code**: `game/ModTool/EngineSettings.cs`; `"settings": ["VisualTerrain.X 1", "30: VisualTerrain.Y 0"]` in an edits file runs commands when the map starts (number = seconds to wait). Only used by test mods, the editor does not send any yet.
- [x] **Transparency undone on native ground (Claude)**: Gemini's `Soften` wrote the median transparency (255 on Geonosis) over all new land even with the mesh left out. It is untouched again unless an edits file has `"fade": 0..255`.
- [x] **Test mod 28** is ready: `exports/test-mods/test-28-five-grounds.fbmod` (218 MB, exported in 356 s, both checkers pass, not played yet). `handoff-tools/terrain-variants.mjs` writes five versions of Red Dunes for one mod: 1 Mesh, 2 Signal (ground vanishes for 4 s at 60/100/140 s, proves commands arrive), 3 Fade (H4), 4 Repaint (H4 + H3), 5 Settings (H4 + H1 + H2). `python handoff-tools/settings_check.py <mod>` reads the commands back from the finished mod.
- [x] The user played test mod 28: see section 9.
- [x] **Cause of the blurry native ground found** in lab run 3 (section 16).
- [x] First try of run 4: the lab crashed the game at startup, twice. Its fault, not the mod's. Fixed (section 17).
- [x] Lab run 4 with test mod 30: 47 pictures, then Kyber crashed (section 18).
- [x] Why the commands of a map never arrived, and the fix in `EngineSettings.cs` (section 18).
- [x] Lab run 5 with test mod 31: 33 pictures, no crash during the run. The map's commands did nothing (section 19).
- [x] Lab run 6 with test mod 31 and 58 live orders: contradiction solved, endless repainting proven, commands of a map ruled out (section 20).
- [ ] **NEXT: section 20, "Next steps"**. Start with what can be done without the game.
- [ ] Make the cure standard in the exporter for maps with new ground, drop the mesh ground, export the user's planets and Alderaan with it.
- [x] Cause of the stretched texture and of the boxy shadows found and fixed (section 10). The verifier now catches both: it fails the old mod and passes the new one.
- [x] Red Dunes, Green Valley and Frost Hills exported with the fixes and verified.
- [x] Alderaan exported with the fixes and verified: 1176 pieces, all checks pass. Not part of test 29.
- [ ] **Painted planets cost too much:** Alderaan is 847 MB, takes 12 minutes to export, and this time peaked at 11.5 GB of memory (6.4 GB in the export before the fixes). The rise has not been looked into. Suspects: more corner points per piece (up to 25,600 instead of 16,641 with 4 m tiles), or memory that is freed late.
- [x] Test mod 29 is ready: `exports/test-mods/test-29-sharp-ground.fbmod` (588 MB, three planets).
- [x] Test mod 29, played by the user: sharp, but seams on all three maps (section 12).
- [ ] **New goal from the user: get the real terrain to work.** The mesh ground is only the fallback.
- [x] Way found to change the engine's terrain settings in the running game: a Kyber plugin (section 13).
- [x] Terrain lab built and tested without the game: 14 dry runs of the plugin, the helper script, the evaluation.
- [x] Lab run 1 (`exports/terrain-lab/native-2026-12-29-003305`): 11 of 35 steps, 3 of them wasted in the menu (section 14).
- [x] Lab improved: the player can't be killed, menus pause it, every step starts from freshly painted ground.
- [x] Lab run 2 (`exports/terrain-lab/native-2026-12-29-113428`): no pictures. It waited for the player to walk 60 m away from the start (section 15).
- [x] Lab rebuilt: no walking, spoken messages, nothing it can wait for forever, live control of the running game. 36 dry runs, the helper script, the live tool and the evaluation pass without the game.
- [ ] The user starts the lab once with test mod 28, planet `Dunes 2 Signal`, and leaves the game open when the voice says it is finished.
- [ ] Go on in the running game with `live.ps1`: split up what helped, combine, try the next idea at once.
- [ ] Judge it: `python handoff-tools/terrain-lab/evaluate.py exports/terrain-lab/<run>`, then look at `sheet.png` and the pictures.
- [ ] Bring the setting that cures it to players (section 13, "How a cure reaches the player").
- [ ] Keep the approach that works, remove the other, update `docs/terrain-experiments.md` and `docs/problems.md`.

---

## 5. Files Modified / Created So Far (nothing is committed)
- Gemini, created: `game/ModTool/GroundMesh.cs`, `handoff-tools/verify_terrain_mod.py` (git ignores `handoff-tools/`)
- Gemini, edited: `game/ModTool/` `Feature.cs`, `GameAssets.cs`, `Feature.Textures.cs`, `ModelAssets.cs`, `Feature.Models.cs`, `GroundColour.cs`, `HeightTree.cs`, `Feature.Ground.cs`
- Claude, created: `game/ModTool/EngineSettings.cs`, `handoff-tools/terrain-variants.mjs`, `handoff-tools/settings_check.py`
- Claude, after test 28: `GroundMesh.cs` (tiles, `Lowered`), `ModelAssets.cs` (`tile`), `Feature.Light.cs` (`NoGroundShadows`), `Feature.Ground.cs` (mesh ground only on planets), `Feature.cs` (`MeshGround`), `SurfaceBiome.cs` (`OwnSuns`, `OwnSky`), the verifier, `handoff-tools/simm.py` (a base map per planet)
- Claude, edited: `Exporter.cs` (`settings` and `fade` in an edits file), `GroundColour.cs` and `Feature.Ground.cs` (transparency left alone unless asked), the verifier, `docs/terrain-experiments.md` section 6

---

## 6. Verification Results & Artifacts
- `npm run build`: 0 errors. `npm test`: 146/146, run again after the last C# change (2026-12-28, 23:39).
- `game/cache` of Red Dunes, Green Valley and Frost Hills is an old map format (6, the tool wants 7): open these planets from the game again before exporting them in the editor.
- `python handoff-tools/verify_terrain_mod.py <mod> <out folder> <base map bundle>`, for example `win32/s5_1/levels/mp/geonosis_01/geonosis_01`. About 40 s per planet.
- Memory: one export needs 3.5 GB (Alderaan 6.4 GB). Run one at a time.

---

## 7. Claude's findings (2026-12-28)
**Track A: engine settings from inside the level.**
- The game has the types `VisualTerrainSettings` (189 fields, e.g. `TextureSamplesPerMeterMax`, `TextureDetailFalloffFactor`, `TextureInvisibleDetailReductionFactor`, `TextureOccludedDetailReductionFactor`, `TextureClodEnable`, `TextureLevelOffset`, `TextureSkipMipSpeed`, `TextureRenderJobsLaunchedPerFrameCountMax`, `TextureKeepPoolFullEnable`) and `TerrainStreamingSettings`. Console prefix: `VisualTerrain` (the program file holds the text `VisualTerrain.Enable %d`).
- `default/settings` in the game data has 50 settings groups but none for terrain, so there is nothing to edit there.
- `ConsoleCommandEntityData` is used by shipped files, incl. render settings: `S9/Paintball/Levels/MP/Paintball_01/Setup` (`WorldRender.ProceduralSkyReceiveHeightFog true`) and `Cinematics/Prefabs/Logic/DisableDOF` (`PostProcess.ForceDofEnable 0`). No shipped file uses `VisualTerrain.*`.
- Wiring to copy from `DisableDOF`: `DelayEntityData` (AutoStart true, Delay 0, RemoveDuplicateEvents true, TimeDeltaType_World) -> EventConnection SourceEvent 193453899, TargetEvent 550586970, `EventConnectionTargetType_ClientAndServer` -> `ConsoleCommandEntityData` (Commands list, DynamicCommand "", Realm_ClientAndServer).
- Unknown: default values, whether the commands are accepted from a level, and which of them cures the blur. Settings read only when the terrain is made (probably the atlas size) may come too late.
- Kyber (open source) lifts the console restriction and its Lua plugins have `Console.Execute` and `Console.GetSettings`, so a small plugin could log the live defaults in one game start.

**The game's config scripts are readable (new, nobody had looked).** `initfs_Win32` holds 115 files (Frosty: `FileSystem.EnumerateFilesInMemoryFs`), among them `Scripts/Game.cfg`, `Scripts/UserOptions/Options/Graphics.lua` and a tiny `.cfg` per level.
- They prove the exact syntax and range of the settings: `VisualTerrain.TextureRenderJobCount 4` (1 to 4 by "Texture quality"), `VisualTerrain.TextureRenderJobsLaunchedPerFrameCountMax 4`, `VisualTerrain.TextureSkipMipSpeed 20..40`, `VisualTerrain.TextureDirtyNodeCapacity 256`, FMV mode uses 80 render jobs.
- The texture cache is (size in the `.visualterrain`) x `VisualTerrain.TextureAtlasSampleCountXFactor/YFactor`. The factors come from the graphics card's memory (over 3 GB: 2 x 2), not from the "Terrain quality" option. The user's card has 16 GB, so it gets the largest class. Gemini's "1,024 pages in total" is therefore probably too low.
- Nothing in the scripts sets `TextureSamplesPerMeterMax`, `TextureDetailFalloff*`, `TextureOccludedDetailReductionFactor`, `TextureInvisibleDetailReductionFactor` or `TextureClod*`, so every map runs on the engine's own defaults. Experiment 4 in `docs/terrain-experiments.md` changed only the streaming tree's factors (f5, f9), NOT these texture ones, so they are untested.

**Three explanations that fit, and the settings that tell them apart:**
| | Explanation | Setting that should cure it |
|---|---|---|
| H1 | The page cache is full, so squares fall back to coarse pages (Gemini) | bigger atlas factors, `TextureClodEnable 0` |
| H2 | The engine thinks squares are hidden and lowers their detail | `TextureOccludedDetailReductionFactor 1`, `TextureInvisibleDetailReductionFactor 1`, `OccludedEnable 0` |
| H3 | A square is painted before its source texture has fully streamed in, and is not painted again | `TextureDirtyRetryRate`, `TextureForceUpdateEnable 1`, `RegenerateTexturesEnable 1` |

**Setup notes:** Red Dunes, Green Valley and Frost Hills in `game/cache` are from map format 6, the tool wants 7, so the editor asks to load those maps from the game again before exporting. Claude imported fresh copies into its scratch folder and did not touch the cache.

**H4, the transparency of the big colour picture (`TerrainColorTree`), never tested in the game:** on Geonosis it is 0 only on the patches the artists painted in the play area (x 1232..1836, z -1224..134) and 255 everywhere else. Tests 22 and 23 saw exactly that: "paths sharp, everything else low quality". It is NOT the whole cause: Takodana is 0 on 99.9% and Hoth on 99.2%, and both had blurry squares too. So Geonosis may have two causes on top of each other. What the game does with this value is a guess until test mod 28 is played.

---

## 8. How to Read Test Mod 28
| Seen in the game | Means | Next step |
|---|---|---|
| 1 Mesh is sharp everywhere, no flicker or gaps | The mesh ground works | Keep it as the fallback. Bring down its size on painted planets (Alderaan 835 MB, 1176 pieces) |
| 1 Mesh is missing, flickers or has holes | Drawing fails although the files are right | Look at the material and the 2.4 cm gap first |
| 2 Signal: ground vanishes for 4 s | Commands in a level arrive | Results of 4 and 5 count |
| 2 Signal: nothing happens in 3 minutes | Commands don't arrive | 4 and 5 then only repeat 3. Try the commands in Kyber's own console or a Kyber Lua plugin |
| 3 Fade sharper than 2 | H4 is right on Geonosis | Make `fade` 0 the default for new land |
| 4 Repaint sharper than 3 | H3 is right | Send its settings with every planet |
| 5 Settings sharper than 3 | H1 or H2 is right | Send its settings, then halve the list to find the one that matters |
| 4 or 5 all sharp | The native ground is cured | Drop the mesh ground: smaller mods, faster exports, footprints and grass keep working |

Settings of planets 4 and 5 may stay on until the game closes. That is why the order matters.

Progress, as a judgement and not a measurement: about 35% when Gemini stopped, about 60% now. The rest hangs on this one test, then making the winner the default, checking it on all planets and removing the loser.

---

## 9. Results of Test Mod 28 (played by the user, 2026-12-28)
| Planet | Seen in the game | Conclusion |
|---|---|---|
| 1 Mesh | High quality, no flicker or holes. Texture stretched in some places. Boxy shadows in one of the low parts | **Keep the mesh ground**, fix these two faults |
| 2 Signal | The ground never vanished. Blurry squares | ~~Console commands inside a level do NOT reach the engine~~ WRONG, see section 16: the signal itself could not work |
| 3 Fade | As blurry as 2 | H4 (transparency of the colour picture) is ruled out |
| 4 Repaint | As blurry as 2 and 3 | Says nothing about H3, because commands don't arrive |
| 5 Settings | As blurry as 2 to 4 | Says nothing about H1 and H2, for the same reason |


---

## 10. The Two Faults of the Mesh Ground, and Their Fixes (2026-12-28)
**Stretched texture: cause found.**
- The material `SS_PropsPreset` has a switch, `Shaders/ExternalConditionals/ESS_TexCoord0_Normal_Clamp_01`, in the game called "UV0 Normal Clamp Mode": `None`, `Horizontal`, `Vertical` or `All`. **Its default is `All`**, and the models our pieces are copied from don't set it.
- So colours repeat outside texture positions 0 to 1, but the bump picture is held at its edge and smears. Our pieces ran from -4 to +4, so only one tile of 16 x 16 m in each 128 m piece was right.
- Proof without the game: with held edges, the verifier's picture of the old mod shows the same smeared lines as the user's screenshot.
- Fix in `GroundMesh.cs`: every tile has corner points of its own, and texture positions never leave 0 to 1, in every version of a piece. Fine detail (the second texture positions) repeats a whole number of times per tile, so tiles meet without a line (`tile` in `ModelAssets.Mesh`).
- **Same fault likely in the user's own models** when their pictures repeat: they use the same material. Not checked, not fixed.

**Boxy shadows: most likely cause, not proven.**
- The user's screenshot shows real shadows (soft edges, the sand runs through them), shaped like patches of a few metres, only in hollows.
- The native ground lies 2.4 cm below the mesh. For shadows the game draws it in coarser patches, and a flat patch over a hollow sticks out above the mesh. Simulated for Red Dunes with the map's shadow sun: patches of 4 m shade 11% of the area by mistake, patches of 8 m 28%.
- Fix 1: `LightFeature.NoGroundShadows` sets `CastTerrainShadowsEnable` to false on the planet's own copy of the sun. 16 of the game's 181 suns have it off too, mostly space maps. The meshes still throw the shadows of the land. **Side effect: native mountains outside the meshes throw no shadows.**
- Fix 2: the coarse versions of a piece now lie at or below the fine one everywhere (`Lowered`), so they can't do the same.

**Found on the way, by checking every planet:**
- **Frost Hills looked like gravel.** Gemini's code used `T_ArcticBase_SnowRocky_02_C` for all of Hoth. That is the picture of its rock layer. Hoth's plain snow has no colour picture, only bumps (the depots of `Hoth_01_Terrain` show it). It is now plain snow colour 242/242/243, measured between the rocks of `SnowRocky_04_C`, with the bumps of `SnowPacked_04_N`. A snow picture that the user replaced is used as it is.
- **The shadow fix reached the original map.** Hoth's skies lie in a folder shared between maps, so changing them changed the original Hoth too. `SurfaceBiome.OwnSuns` now gives a planet its own copy of every shared sky with a sun, before light changes are applied. The verifier fails a mod that changes a sun of an original map.
- `Am.GetEbx(entry, true)` returns null for files a mod adds. This crashed the first export of Green Valley.

**Also changed:** the mesh ground is made for planets (`bare`) only. Reshaped maps of the game keep their painted native ground. Say `skip: ["groundshadow"]` in an edits file to leave the shadow fix out.

**The verifier has new checks:** texture positions inside 0 to 1 in all versions, whole detail steps, coarse versions not above the fine one, no sun that lets the native ground throw shadows, all sizes of a picture show the same and their edges meet. Its renderer holds the edges of the bumps like the game does.

---

## 11. Test Mod 29 (ready, not played yet)
`exports/test-mods/test-29-sharp-ground.fbmod`: **Red Dunes 29**, **Green Valley 29**, **Frost Hills 29**. Made with `ModTool planets` from three edits files, one per project.

Checked in files: 494 pieces, no texture position outside 0 to 1, no coarse version above the fine ground, no sun that lets the hidden ground throw shadows, no sun of an original map changed, 1321 files without faults. The build has no errors and `npm test` passes 146/146.

| Seen in the game | Means | Next step |
|---|---|---|
| Even texture, no boxes in the hollow of Red Dunes | Both faults are cured | Make the size smaller on painted planets, then clean up (below) |
| Smeared lines are still there | Something else holds the edges, or the colour picture is held too | Look at `ESS_TexCoord0_Normal_Clamp_01` in the donor's shader blocks |
| Boxes in the hollow are still there | The native ground is not what throws them | Test the pieces without shadows of their own |
| Thin lines every 16 m | Tiles don't meet in smaller picture sizes | Put a repeating border around the picture |
| Mountains around the map look flat | Side effect of the shadow fix | Decide if it matters. `"skip": ["groundshadow"]` brings the shadows back |

**Clean up after a good test:** remove `fade`. ~~Remove `EngineSettings.cs`~~: NOT before run 4 of the lab, it may be the way to ship the cure (section 16). Then update `docs/problems.md` (ground can look blurry) and `docs/how-it-works.md`.

**Verifier for several planets in one mod:** a fourth argument checks one part, so four processes can run side by side: `files`, `dunes`, `valley`, `hills`. And give a base map per planet, `red_dunes=win32/s5_1/levels/mp/geonosis_01/geonosis_01,green_valley=win32/levels/mp/takodana_01/takodana_01,frost_hills=win32/levels/mp/hoth_01/hoth_01`.

Progress, as a judgement and not a measurement: about 35% when Gemini stopped, about 85% now.

---

## 12. Results of Test Mod 29 (played by the user, 2026-12-29)
The user's words: "The ground textures looks high quality but all maps have tiling issues. I can see seams in the ground. Personally, I feel like the mesh workaround could be a temporary fix but I want an honest take on if we could get the actual terrain to work. I understand that it has been difficult but I feel like there has to be a way and I don't want to give up."

- **Red Dunes 29:** a straight line between two pieces. The sand grain runs on without a break, but one side is darker and greyer, the other lighter and redder. So brightness and tint differ per piece, not the picture.
- **Green Valley 29:** regular stripes on the flat ground and a fine grid on the hills.
- **Frost Hills 29:** whole rectangles are smoother, greyer or beige beside bright snow with bumps, with a thin dark line at the border.
- The offline verifier passed all of this, so it is blind to anything the game adds per piece (light, version of the piece). **A pass of the verifier is not proof that the ground looks right.**

**What the seams on Red Dunes are (measured in the user's pictures 5 and 6):** along the whole line, one side has the same extra reddish light on top of what the other side has (about +0.06 red, +0.015 green, +0.002 blue in picture 5), no matter how bright the ground is there. The detail is the same on both sides. So this is indirect light that the game gives to each piece as a whole, not a picture that doesn't tile. That it comes from the light probes is an inference. It is a weakness of any ground made of separate models. The stripes on Green Valley (repeating picture) and the rectangles on Frost Hills are not explained yet. `start.ps1 -Plan mesh` on Red Dunes 29 or Frost Hills 29 shows whether the native ground pokes through there.

---

## 13. Can the Real Terrain Be Cured? The Terrain Lab (2026-12-29)
**Assessment (a judgement, not a measurement): probably yes, about 60%.**
- For: test 22 showed that a complete copy of Geonosis looks right with the same terrain files, and that it gets blurry as soon as the scenery is gone, with 0 bytes of terrain changed. So the files are fine, and the engine itself decides to paint squares coarsely. It has about 25 settings for exactly that decision, and none of them had been tested before the lab, because the commands of test 28 never arrived.
- For: DICE's startup script says it uses "more aggressive terrain occlusion settings" (`OccluderPatchFacesPerSide 8`, `OccluderLodScale 0.3`). An engine that wrongly takes open ground for hidden fits what we see (H2).
- Against: it is unknown whether one of the settings cures it, and the way to ship it in a mod is untested.
- If no setting changes anything, the blur is decided in code that is encrypted on disk (also in Kyber's copy, checked). We don't break copy protection, so then the mesh ground is the way, and its light has to be fixed.

**What makes the lab possible**
- Kyber (v2.0.0-beta10, functions checked in the installed `Kyber.dll`) loads a Lua plugin from the folder in the environment variable `KYBER_DEV_PLUGIN_PATH`. Offline Arcade runs Kyber's server inside the game, so it loads there. The launcher passes its environment on to the game, like its own `KYBER_*` variables.
- `Console.GetSettings("VisualTerrain")` gives the live settings object. Its 189 fields can be read and written. So can `TerrainStreaming` (15 fields).
- Kyber's `print` crashes on nil. Settings objects must be kept for good, because Kyber releases them when Lua forgets them.

**The files, in `handoff-tools/terrain-lab/`**
| File | What it does |
|---|---|
| `Start terrain lab.cmd` | Double-click in Explorer. Starts `start.ps1` |
| `start.ps1` | Starts the KYBER Launcher with the plugin, follows Kyber's log, takes a picture of the game window at every step. `-Plan mesh` for the seams, `-Fresh` to begin again. After a crash, run it again: it leaves out the step that crashed |
| `plugin/server/__init__.lua` | Reads all defaults, then tries 32 steps one by one, and puts each back. About 11 minutes. How a step works: sections 14 and 15. Listens for live orders the whole time |
| `live.ps1` | Sends Lua code to the running game, shows the answer, takes a picture (section 15) |
| `dryrun.py` | Runs the plugin in a real Lua engine with an imitation of Kyber (18 situations, 2 plans). Run it after every change |
| `evaluate.py` | Measures the detail of the ground in every picture against the baselines. Writes `result.txt`, `defaults.json`, `sheet.png` |

Results land in `exports/terrain-lab/<plan>-<date>/`. Nothing is written to the game folder or Kyber's folders.

**How to read it**
| Result | Means | Next step |
|---|---|---|
| `signal_ground_off` shows no ground | Settings act at once | All other steps count |
| The ground stays | Settings are read only when a map loads | Set them in the plugin before the map loads, run again |
| An `h2_*` step is sharp | The engine took open ground for hidden | Ship that setting |
| `h3_*` | Squares are painted too early and never again | Ship it, or trigger a repaint after loading |
| `h1_*` | The memory for squares is full, or squares are painted too slowly | Ship it, try bigger atlas factors before loading |
| `h5_*`, `h6_*` | The rule for detail by distance and slope, or the painting itself | Ship it |
| `view_*` show coloured squares or numbers | The engine's own debug views work | They show directly which level each square got |
| Nothing is sharper | None of these settings decides it | Try atlas factors and streaming sizes before loading, then give up on settings |

**How a cure reaches the player (idea, untested):** a mod can't change the startup scripts (`initfs`), but it can change `default/settings`. Kyber loads that file through its mod loader before anything else, and it already carries render settings (`DecalSettings`, `EnlightenRuntimeSettings`). So add a `VisualTerrainSettings` object there. It needs all 189 values, or the rest would become 0: take them from the lab's `defaults.json`.

Progress towards the real terrain, as a judgement: the way to test is ready, the cause is not found yet. The mesh fallback stands at about 80%, because of the seams.

## 14. Lab Run 1 (2026-12-29, 00:35 to 00:41)
**What is certain**
- **The settings act at once in the running game.** `VisualTerrain.DrawEnable false` made the ground vanish. So this is the first way that really reaches the engine.
- All 204 values were read: `exports/terrain-lab/native-2026-12-29-003305/defaults.json`. Many are -1, which seems to mean "use the value in the map's own file" (the `VisualTerrain` resource also holds a row of -1).
- **The same ground, from the same spot and camera, went from blurry to about 2.5 times sharper between 00:38:08 and 00:38:24, and stayed so** (pictures 004 and 006 to 011). Detail of the blurry square 10.7 -> 25.6, of the slope 10.3 -> 27.7. So the engine CAN paint this ground sharply with the unchanged files.
- It is not perfectly sharp even then: squares of different sharpness still lie side by side (picture 008).

**What did it is not known.** In those 16 seconds the ground was switched off for 6.6 s and on again, `RegenerateTexturesEnable` was pulsed, `DrawTextureDebugColors` was switched on, and time passed.
| Suspect | For and against |
|---|---|
| `DrawTextureDebugColors` switched on | It was the only thing that was new in those seconds. It draws no colours in the released game, but may make the engine paint all squares anew |
| Ground off and on | Done once before, for 5 s, without effect (picture 004) |
| `RegenerateTexturesEnable` pulse | Pulsed before pictures 004, 019 and 020 as well, without effect |
| Only time | The player had stood there for at least 22 s at picture 004 and 38 s at picture 006 |

This fits H3 best (squares painted too early and never again), but it is not proof.
- `h2_occluder_off` and `h2_prio_occlusion_off`: no difference (1.01), while the player stood still. Whether they matter while the ground is first painted is still open. All other `h1`, `h2`, `h5`, `h6` steps have not run.
- No `view_*` step shows anything in the released game, so they are gone from the plan.

**What went wrong, and the changes**
| Fault | Now |
|---|---|
| Once the ground was sharp, every later step was compared with sharp ground | Every step: make the setting, move the player to another place, picture there after 5 s, and back, wait 5 s, picture. This is also how a setting shipped in a mod would act. The `why_*` steps take a picture before and after instead |
| The lab went on in the Custom Arcade menu (pictures 012 to 017 are worthless) | It pauses when the camera is near the middle of the world (the menu's camera) |
| The player was killed | Kyber's `SetImmortal`. If the player is dead anyway, it waits |
| Some values made no sense, such as half of -1 | Chosen from the values that were read |
| The user could not tell whether it was still running, and closed the game | A soft tick for every picture, a low beep when it waits |
| Closing the game by hand made a step count as "crashed the game" | A step is left out only after the second time |

The functions `GetPlayers`, `SetImmortal` and `GetPosition` work in the game (run 2). `Teleport` was found in the installed `Kyber.dll`, but has not been used in the game yet. Each is announced in the log before its first use, so if one closes the game, it is left out next time.

**How to read a run**
- `result.txt` ends with the detail of every baseline in order. If it jumps and stays high, the step before the jump cured the ground for good, and the steps after it say nothing.
- A `why_*` step is sharp: that action repaints the ground. Then find out how a map can trigger it after loading.
- Another step is sharp although the ground was painted anew: that setting is a candidate for `default/settings` (section 13).
- The baselines are sharp from the start: being moved is itself the cure, or the way of moving differs from walking. Compare with a spot reached on foot.

## 15. Lab Run 2 and Live Control (2026-12-29, 11:35 to 11:39)
**Run 2 says nothing about the terrain.** The lab wanted a place at least 60 m from where the player started, counted only the walk after the first 4 seconds, and then waited for 3 minutes with a low beep every 4 seconds. The user did nothing wrong. What it did prove: `SetImmortal` works, the menu is recognised, no crash.

**Changes**
- Nobody has to walk. The lab moves the player between two spots where the camera stood in run 1 and the ground was blurry: `(1524.8, 167.9, -752.7)` and `(1520.0, 165.7, -947.4)`, 195 m apart. Both get a picture in every step. On another map it uses places where soldiers were seen.
- It never waits for a place. If moving fails twice, it goes on without.
- The computer's soldiers are made immortal too, so the match does not end during the test.
- A voice says when it starts, pauses and is finished. Pictures also work while another window covers the game.
- New suspect, **H7: the ground's source pictures (sand, rock) are not loaded finely enough when a square is painted.** They are loaded by another part of the engine, `TextureStreaming` (54 settings), which has never been touched. Three `h7_*` steps, last in the plan because they use memory.

**Live control: one game start, as many experiments as needed**
- Kyber gives plugins no file library, but `loadfile` works. The plugin looks for `exports/terrain-lab/live/1.lua`, `2.lua`, ... twice a second, runs each once, and logs `LIVE <number> <ok> <answer>`.
- From PowerShell, while the game runs:
  - `handoff-tools\terrain-lab\live.ps1 -Code "return LAB.state()"` checks that it answers
  - `live.ps1 -Code "LAB.pause(); LAB.set(V..'TextureClodEnable', false); LAB.go(2); LAB.after(4, function() LAB.go(1) end)" -Wait 10 -Shot clod_off` makes a setting, moves the player away and back, and takes a picture
  - `live.ps1 -Code "LAB.back()"` puts every setting back as the game had it
- All functions are listed at the top of `live.ps1`. A mistake in the code is reported and does no harm. A setting that closes the game costs one start.
- Kyber also has the console commands `Kyber.LoadLevel <level> <mode>` and `Kyber.HotReloadLua server`, which `Console.Execute(...)` can call from a live order. Untested. `LoadLevel` might start the next map without the menus.

**Read a run like this:** `result.txt` marks steps as BETTER, with the letter of the place. Trust a step only if it is better at both places.

## 16. Lab Run 3: The Cause (2026-12-29, 13:40 to 13:52)
Run: `exports/terrain-lab/native-2026-12-29-133836`, Dunes 2 Signal of test mod 28, native ground, two places 195 m apart.

**What is certain**
- **`h1_more_jobs` makes the native ground sharp at both places** (detail 1.71 and 1.42 times the baseline, best tenth 3.1 and 4.3 times). Checked by eye at full size: `050` and `051` against `047`, `048`, `052`, `053`. When the values were put back, the next pictures were blurry again. No other step differed by more than 4%.
- It set three values together: `TextureRenderJobCount` 4 -> 32, `TextureRenderJobsLaunchedPerFrameCountMax` 4 -> 32, `MaxNonVisibleTextureUpdateCount` 1 -> 256. Which one does it is not known yet.
- The first two come from the graphics option **Texture Quality** (`Scripts/UserOptions/Options.Graphics.lua`): Low 1/1, Medium 2/2, High and Ultra 4/4. So the glitch should be worse on lower quality. DICE's own script for recording films uses 80/80 (`Scripts/FMV.cfg`). `MaxNonVisibleTextureUpdateCount` is set by no script.
- More time does not help: 20 more seconds of standing still changed nothing (`why_only_waiting` 0.98). So the squares don't just come late, the ones we need never get their turn.
- Teleporting, live settings, immortality, and pictures all work in the real game.

**Why a planet without scenery needs more (not proven):** if some squares ask to be painted again all the time, they use up all 4 places and the rest starves. What asks all the time is unknown.

**The screen froze** between pictures 076 and 077, while `h5_slope_boost` (`TextureDetailSlopeBoost 8`) was on. The match went on behind it. Pictures 077 to 093 are one and the same, so `h5_mip_bias`, `h6_*` and `h7_*` were NOT tested. They don't matter for the cure. The crash in Kyber's log at 13:54:08 came when the user closed the frozen game.

**CORRECTION of section 9:** test 28 did NOT prove that commands in a level never arrive. Its signals could not show anything: `VisualTerrain.Enable 0` was never seen to do something in a running game (the lab used `DrawEnable`, which does), and `DrawTextureDebugColors` draws nothing in the released game. Its planets 3 to 5 only used settings that the lab now shows to be useless. So `EngineSettings.cs` may work after all.

**Ways to ship the cure, best first**
| Way | For and against |
|---|---|
| Commands in the map (`EngineSettings.cs`, `"settings"` in an edits file) | Built. Runs after the graphics options, per map. Untested whether it arrives. Test mod 30 |
| `VisualTerrainSettings` added to `default/settings` | Changes a file that all maps share. The graphics options overwrite the two job values afterwards, so it only helps if `MaxNonVisibleTextureUpdateCount` is the one. `VisualTerrainSettings` is a `DataContainer`, not a `SystemSettings` like all 50 groups in that file, so the game may refuse it |
| A Kyber plugin (`.kbplugin`) | Works for certain, but the player has to install it next to the mod |

**Test mod 30**, `exports/test-mods/test-30-sharp-native-ground.fbmod` (238 MB, exported in 199 s with 3.75 GB of memory; 321 files with 0 faults, 15 command lists wired correctly, not played yet; made with `handoff-tools/terrain-cure.mjs`): Red Dunes 30, Green Valley 30, Frost Hills 30 on the native ground (`skip: ["mesh"]`). The map sends the cure at 0 s on the player's side and at 12 s on both sides (new word `both` in `EngineSettings.cs`, wired like the game's `DisableDOF`), and marks at 4, 6 and 8 s.

**The lab's new plan `cure`** (default, about 6 minutes, 60 dry runs pass)
- Logs the watched values 3 s after the player spawned, and every change after that (`VALUE` lines): shows which commands arrive.
- Then goes back to the game's own values (4, 4, 1), tries the three values one by one and in several sizes, whether ground that is blurry already gets sharp (`cure_late`), and whether it stays sharp afterwards (`cure_pulse`).
- Then compares up to 8 other places without and with the cure (`tour_cure`), and leaves the cure on.
- Measures pictures per second in every step, to see what the cure costs.
- Notices a frozen screen, says so, and leaves the step out next time.

**How to read run 4**
| `result.txt` says | Next step |
|---|---|
| `TextureRenderJobCount 4 -> 32` shortly after the map starts | Commands arrive. Make the cure standard for maps with new ground, drop the mesh ground |
| Only `... -> 82` or the values change at 12 s | Only the wiring with `both` works. Use that |
| None of these, but `live.ps1 -Code "return LAB.get('WorldRender.ProceduralSkyReceiveHeightFog')"` says `true` | The game lets just some commands through (compare with a map without commands). Go to `default/settings` |
| Nothing changes | Commands don't arrive. If `only_hidden_256` is sharp: `default/settings`. Otherwise a plugin |

**After run 4, while the game is still open:** `live.ps1 -Code "return LAB.state()"`, then try Green Valley 30 and Frost Hills 30 (`Kyber.LoadLevel`, untested) and take pictures there, so the user does not have to start them one by one.

**Memory:** a frozen game keeps 11.6 GB after its window is closed, which leaves too little for an export. Ask the user to end it in Task Manager.

## 17. The Lab Crashed the Game at Startup (2026-12-29, 14:13 and 14:14)
**Cause, certain:** the plugin asked for the camera in the game's very first frame. Kyber's `Utils.GetClientCameraTransform` copies from `GameRenderer::Get()->renderView` without checking that it exists (`LuaUtilFunctions.cpp`), and `pcall` can't catch that. It has been a race since the first version of the lab: runs 2 and 3 reached the same moment and got an answer, both starts of run 4 did not. The crash trace runs through Kyber's Lua only, test mod 30 is not in it (the mod itself has not been on a map yet).

**Fixed**
- The plugin touches nothing of the game before a soldier has spawned: no camera, no settings, no players, no live orders. **Keep it that way.**
- It no longer reads `WorldRender` by itself, because that group was never read before. Do that with `live.ps1` when the run is over.
- `dryrun.py` now counts every such early call as a crash. The bad version fails 12 of 60 dry runs, the fixed one passes all 60.
- `start.ps1` says so when the game closes before the test began, and no longer advises to try again.

## 18. Lab Run 4: One Value Is Enough, and Why the Map Could Not Send It (2026-12-29, 14:20 to 14:27)
Run: `exports/terrain-lab/cure-2026-12-29-141913`, Red Dunes 30, native ground, 47 pictures.

**The cure is one value**
| Step (4 = the game's own value) | Detail at place A / B |
|---|---|
| `TextureRenderJobCount 32`, the rest as the game has it (`only_count_32`) | **1.73 / 1.38** |
| All three values (`cure_all`) | 1.74 / 1.36 |
| Count and starts 80 | 1.72 / 1.42 |
| Count and starts 16 | 1.56 / 1.42 |
| Count and starts 8 | 1.34 / 1.32 |
| Only `TextureRenderJobsLaunchedPerFrameCountMax 32` | 0.76 / 0.99 |
| Only `MaxNonVisibleTextureUpdateCount 256` | 1.02 / 0.96 |

- Ground that is blurry already gets sharp 6 s after the value is set (`cure_late` 1.40).
- It does not stay sharp when the value is put back (`cure_pulse` 1.01), so it has to stay on.
- Tour: sharper at all 6 of the 8 other places that the run got to (1.08 to 1.69), confirmed by eye.
- The game ran at a steady 30 pictures per second in every step, so it was limited to 30. **What the cure costs is therefore not known.**

**Why the commands of the map never arrived (test mods 28 and 30).** Nothing changed the watched values: they were 4, 4, 1 and 80, 80 all the time. The rule, checked in all of the game's files:
- **None of the 7630 `LayerData` files of the game has links of its own.** 42 of 44 `LevelData` and 889 of 1384 `SubWorldData` files do.
- A layer holds the objects. The link between them sits in the level or sub-world that holds the layer, and points at both from outside. All 183 delays that start by themselves in 8 maps are linked like that. No list or register of these objects exists.
- `EngineSettings.cs` had put the objects AND the links into the layer with the land. Event numbers, flags and sides were right.
- **Fixed:** the links go into the `LevelData`. The export refuses a mod where the level doesn't hold the layer, or where the layer has links. `settings_check.py` checks the finished mod: test mod 30 fails with 18 faults.
- Not proven yet: that the game then runs the commands. `ConsoleCommandEntityData` could still be switched off in the released game.

**Why the game froze (runs 3 and 4 have the same crash trace).** A fault in Kyber beta 10: `LuaDataContainer::WrapValueType` never sets the field `owned`. When Lua throws away a position or a direction, `ValueTypeGc` reads whatever was in memory there, and sometimes frees memory of the game. The last line before both crashes is `Freeing value type`. Lua cleans up for the first time after some minutes, so short runs were fine. (The pictures of run 3 already stood still before that, so `h5_slope_boost` stays left out.)
- **Fixed in the plugin** (`tame`): the first object of each kind is kept, and its kind loses `__gc`. Use `tame(...)` around every position, direction or transform, also in live orders.
- `dryrun.py` imitates it: the plugin of run 4 fails 19 of 21 dry runs, the new one passes all 84.

**Test mod 31**, `exports/test-mods/test-31-sharp-native-ground.fbmod` (`handoff-tools/terrain-cure.mjs`, number 31): the same three planets on native ground. The map sends `TextureRenderJobCount 32` at 0 s and again at 15 s, and two marks: 81 at 2 s on the player's side, 82 at 4 s on both sides.

**The lab's new plan `check`** (default, about 4 minutes)
- Notes what the map has set (`MINE`), then compares it with the game's own values (`mod_values`, `tour_cure`).
- If the value did not arrive, it sends mark 83 through Kyber's console, to see whether the console takes it at all.
- Six steps with 4 places look for the reason why 4 are not enough. Idea H8: some squares never count as finished ("dirty") and are painted again all the time. If `dirty_rarely` is sharp, the fault is in our map files and can be cured there, without any setting.
- After that the player can start Green Valley 31 and Frost Hills 31 in the same game. The lab only takes a tour there.

**How to read run 5** (`evaluate.py`, end of `result.txt`)
| It says | Next step |
|---|---|
| `TextureRenderJobCount 32` under "found on the map", `mod_values` BETTER | **Cured in a normal mod.** Make it standard for maps with new ground, take out the mesh ground, `fade` and the marks |
| 4, but mark 82 | Only commands on both sides work: use `both` |
| 4, no marks, but 83 | The console works, the map's objects don't. Try `SettingEntityData` (50 of the game's files use it, as far as seen only to READ a setting) or a sub-world |
| 4 and no 83 | Commands are closed in the released game. If `dirty_rarely` or another step is sharp: cure the files. Otherwise a Kyber plugin |

If a new test mod is made, start the lab with `-Fresh`, or it leaves out the steps that are done.

## 19. Lab Run 5: The Commands of the Map Still Do Nothing, and a Contradiction (2026-12-29, 14:47 to 15:07)
Run: `exports/terrain-lab/check-2026-12-29-144726`, Red Dunes 31, native ground, 33 pictures. The freeze of runs 3 and 4 did not come back.

**What it showed**
- The map changed nothing: 4, 4, 1 and both marks at 80, although `settings_check.py` finds no fault in the wiring. The link in the level was needed by the game's rules, but it was not the whole reason.
- The console itself works: mark 83, sent through `Console.Execute`, arrived.
- None of the ideas about 4 places helped: `TextureDirtyRetryRate` 0.01 and 0.1, `DynamicMaskEnable` off, `MeshScatteringEnable` off, `TextureCompressJobCount` 32, `SlotReuseWaitCount` 0, `MipmapBias` -2 all give 0.97 to 1.02. **H8 (squares that never count as finished) is ruled out as far as these settings go.**

**CAREFUL: the step `tour_cure` of plan `check` is not the cure.** It uses the values found on the map, here 4, 4, 1. Run 5 has no picture with the cure, so it says nothing about whether the cure works on test mod 31.

**The contradiction.** After the run, by hand (`live.ps1`), at place B with the same view as in run 4:
| Detail of the ground | |
|---|---|
| Run 4, 4 jobs | 15.0 and 15.9 |
| Run 4, 32 jobs (`cure_all`, `only_jobs_32`, `only_count_32`) | 22.6, 23.6, 23.1 |
| By hand, 4 jobs | 14.8 |
| By hand, 32 jobs, three pictures without moving | 13.5, 14.3, 17.5 |
| By hand, 32 jobs, after going away and coming back | 13.7 |

The value was really 32 (read back). Known differences to run 4: the game was in the background (`front=False`), the value came through the console instead of from Lua, and it was test mod 31 instead of 30. Not known which one matters. Do not call the cure ready for players before this is settled.

**The game crashed at 15:06:38, and a live order of Claude's did it**, not the mod. `EventManager.Listen` in a live order makes Kyber's list of listeners longer while Kyber runs through it (`_Xbad_function_call`). The plugin now refuses `Listen` after loading. Use `LAB.after` instead.

**Useful facts from Kyber's source**
- Event numbers have names: `0x20d14a5a` = `Execute`, `0x0b87df4b` = `Out`.
- `EntityManager.GetList("ConsoleCommandEntity", realm)` finds the objects in the running map (411 on the player's side, 203 on the server's). `e.data.Flags` tells which one is ours, as the flags are in the mod file. Lua can not read the texts in `Commands`.
- `e:Event(EntityEvent("Execute"))` pushes one object, `e:FireEvent(EntityEvent("Out"))` sends something out of one, along its links.
- The line `[Console] > ...` in Kyber's log only shows commands from Kyber's own queue, never those of a map.
- `ConsoleCommandTriggerEntityData` is the other way round (a command starts an event), so it is no way to set a value.

**The lab's new plan `proof`** (default, about 3 minutes, test mod 31 again, nothing to copy)
1. `cure_lua`: exactly `only_count_32` of run 4. **The control: if this is not BETTER, nothing else in the run counts.**
2. `cure_console`: the same value through the console. `cure_lua_three`: all three values. A baseline after every step.
3. `probe`: looks for our objects, pushes `Execute` into the list with mark 81, and `Out` from the delay in front of the list with mark 82.
4. Three other places without and with the cure. The cure stays on at the end, so the ground can be looked at.
Every picture now notes whether the game was in front (`LAB FRONT`).

**How to read run 6** (`evaluate.py`)
| It says | It means |
|---|---|
| `cure_lua` BETTER, `cure_console` BETTER | The cure works on test mod 31, also through the console. Then try it by hand with the game in the background: probably that was the difference |
| `cure_lua` BETTER, `cure_console` not | The way the value is set matters. Look at what the console does differently |
| `cure_lua` not BETTER | Test mod 31 differs from 30 in something that matters. Compare the two mods, and run test mod 30 again |
| No `OURS` lines | The game never makes our objects. The layer or the flags are wrong |
| `OURS`, mark81 81, mark82 82 | The list and the link work when pushed. The delay does not start by itself: use another start |
| `OURS`, mark81 81, mark82 80 | The list works, the link does not arrive |
| `OURS`, mark81 80 | The released game ignores `ConsoleCommandEntityData` for this. Another object, or a Kyber plugin |

## 20. Lab Run 6 and Live Tests: The Ground Is Repainted Forever (2026-12-29, 15:14 to 15:30)
Run: `exports/terrain-lab/proof-2026-12-29-151425`, Red Dunes 31, native ground, 21 pictures, then live orders in the same game (pictures in `exports/terrain-lab/live/pictures`).

**1. The cure is TWO values, not one**
| TextureRenderJobCount / JobsLaunchedPerFrameCountMax | Detail at the same place |
|---|---|
| 4 / 4 (the game) | 17.2 |
| 32 / 4 | 15.9 |
| 4 / 32 | 17.7 |
| **32 / 32** | **36.0 and 36.8** |
| 32 / 4 right after 32 / 32 | 35.0 |

The last row explains the mistake of run 4: `only_count_32` came right after a step with both values and inherited its effect. `MaxNonVisibleTextureUpdateCount` is not needed. It works the same with the game in the background, and through the console. In run 6 the cure was also better at all three other places (1.14 to 1.51).

**2. The commands of a map do nothing in the released game.** Our objects exist in the running map, but `Execute` pushed straight into them changes nothing, neither with their own `Commands` nor with `DynamicCommand` set by hand (also not with a harmless Kyber command). So `EngineSettings.cs` can not work, however it is wired. Take it out, or keep it only as a note.

**3. The game never stops painting.** Frame times come from the game's own display (`PerfOverlay.DrawFps` and `DrawGraph`). The player stands still:
| | Graphics card per picture | Detail |
|---|---|---|
| 32 / 32 | 8.2 to 10 ms | 31 to 33 |
| Painting stopped (0 launched), after 32 / 32 | **4.7 ms** | **31, stays sharp** |
| 4 / 4 | 5.2 to 5.7 ms | 12 to 14 |

- Everything is painted, and still it goes on. That uses up the 4 places.
- Lowering the count while standing still makes the ground blurry again within 5 s (24: 29.5, 16: 30.0, 8: 22.5, 4: 13.4). So finished squares are thrown away and painted again.
- **What the cure costs here (3440 x 1440): about 4 ms per picture on the graphics card and 1 to 2 ms on the processor.** "30 pictures per second" in the earlier runs was wrong: that is the speed of the game's simulation, not of the picture.

**4. Detail displacement makes every square expensive.** `DetailDisplacementEnable` off: graphics card 9.4 -> 3.9 ms, processor 10.5 -> 5.1 ms, ground just as sharp at 32 / 32. That is cheaper than the untouched game. But it is NOT the cause: with 4 / 4 and displacement off the ground is still blurry (15.3 and 18.4).

**5. Does NOT stop the endless painting** (each one alone, at 32 / 32, by frame time): `DynamicMaskEnable`, `TextureKeepPoolFullEnable`, `TextureClodEnable`, `PrioritizationOcclusionEnable`, `MeshScatteringEnable`, `DecalEnable`, `OccludedEnable` with `OccluderEnable`, `DensityMapEnable` with `GlobalColormapEnable`, `CastEnvmapReflectionEnable`, both `...StreamingPrioritizationEnable`, `TextureStreaming.UpdateEnable`, `TerrainStreaming.KeepPoolFullEnable` (all off), `TextureDirtyRetryRate`, `MaxNonVisibleTextureUpdateCount`, `LodCenterExtrapolationTime`, `TerrainStreaming.DataLoadJobCount` (all 0), `TextureLevelOffset` 2, `TextureSamplesPerMeterMax` 16 and 64 (coarser ground, same cost, so it is not simply a full memory).

**NEVER set `TextureVtIndirectionJobEnable` in a running game:** it crashed 0.1 s later (15:30:17, access violation). The rest of that round was not tested: `TextureStreamingPrioritizationJobEnable`, `TextureLayerCullingEnable`, both `...DetailReductionFactor` 0 and 1, `TextureSkipMipSpeed` with `TextureClodCutoffPriority` 0, `TextureSamplesPerMeterMax` 8 with `TextureKeepPoolFullEnable` off, `DetailOverlayEnable`.

**6. Other ways to set the two values** (the game's own scripts, `Scripts/UserOptions/Options.lua`, after Texture Quality has been applied)
- `-VisualTerrain.TextureRenderJobCount 32 -VisualTerrain.TextureRenderJobsLaunchedPerFrameCountMax 32` on the command line, but only if the engine sets `allowCommandlineSettings`. Not known for the released game.
- `-customconfig <file>`, and `/local/local.cfg` (not known which folder `/local` is).
- Kyber's command line tool has `--game-args`. Whether the launcher has such a field was not checked.
- A Kyber plugin does it for certain: the lab is one.
- `ScriptEntityData` and `LuaRunnerScriptEntityData` exist as types in the game, but no blueprint, level or layer of the game uses them. Not tested.

**Next steps, best first**
1. **Is the endless painting the game's own, or does our map cause it?** Play the untouched Geonosis with the lab (Team Battle), stand still, compare the frame time at 4 / 4 and with painting stopped (`JobsLaunchedPerFrameCountMax 0`). If the untouched map stops painting by itself, compare its terrain files with ours piece by piece. That decides whether the maps can be cured without any setting. The lab needs a plan for this: it must show the frame time display and note it for every step.
2. The rest of the round in point 5.
3. Launch options (point 6): start the game once with them and read the two values with the lab.
4. If the files can not cure it: a small Kyber plugin next to the map, 32 / 32, perhaps with displacement off so that it costs nothing.
5. The mesh ground stays the fallback (sharp, but with seams between tiles, section 12).
