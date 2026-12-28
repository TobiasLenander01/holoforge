# Bare Planet Terrain Investigation Log

Detailed record of every visual bug, fix, and in-game A/B test carried out for scratch-built ("bare") planets on the `new-planets` branch (through commit `d239417`). Use this before trying any new terrain fixes so nothing is repeated.

---

## 1. Current Status

| Problem | Snow (`Hoth_01`) | Desert (`Geonosis_01`) | Grass (`Takodana_01`) |
|---|---|---|---|
| Crashes on load / gameplay | Fixed | Fixed | Fixed |
| Speckled canopy cloud shadows | N/A | N/A | **Fixed** (verified in-game, Test 20) |
| Huge directional dark shadows | N/A | Fixed (Test 16) | **Fixed** (verified in-game, Test 20) |
| Grid-patterned / vanishing grass tufts | N/A | N/A | **Fixed** (verified in-game, Test 20) |
| Game mode selection in wizard | Working | Working | Working (no Instant Action in vanilla `Takodana_01`) |
| Blurry / low-res square terrain tiles close up | Hidden by white snow (confirmed present when retextured as sand in Test 19) | **Open** | **Open** |

---

## 2. Fixes That Worked (Verified In-Game)

1. **Takodana speckled cloud shadows (`SurfaceBiome.ClearCloudShadows`)**
   - Root cause: `Levels/Lighting/Takodana/VE_PV_Takodana_Cloudy_01` has `OutdoorLightComponentData.CloudShadowEnable = true` (`CloudShadowCoverage = 0.695`, `CloudShadowExponent = 4`, `CloudShadowSize = 2000`), which projects a blotchy canopy shadow texture across the bare map.
   - Fix: Clone the VE to `Custom/Levels/<planet>/Lighting/VE_Cloudy_Clear`, set `CloudShadowEnable = 0`, and point `Levels/MP/Takodana_01/Cloudy` to the clone (leaving vanilla `Takodana_01` untouched). Redirect user light edits via `ExportContext.ClonedVe`.

2. **Takodana huge directional dark shadows & disappearing grass (`GroundFollow.cs`, `SurfaceBiome.cs`, `shared/grounds.js`)**
   - Root causes:
     - `Takodana_01` contains dark indoor/underwater visual environments (`2× VE_No_Sun`, `VE_PV_Takodana_Interior`, `2× VE_Takodana_Underwater_01`) that darken the world when the camera intersects them.
     - 199 `OccluderPlaneEntityData` / `OccluderVolumeEntityData` entities remained in `Takodana_01/Occluders`.
     - 4 `Mesh_Light_Cone_00` light-cone sheets remained in `leftovers()`.
     - `TerrainData.OccluderEnable = true` culled reshaped hills, shadows, and scattered grass based on camera angle. (Vanilla `Crait_01`—the game's own wide-open flat map—ships with `OccluderEnable = false`.)
   - Fix:
     - Set `Excluded = true` on `VisualEnvironmentReferenceObjectData` matching `No_?Sun|Sun_?OFF|Interior|Basement|Underwater`.
     - Set `Visible = false` and bury all `Occluder*` entities on bare maps.
     - Add `light_cone` to `SHEETS` in `shared/grounds.js` so `Mesh_Light_Cone_00` is removed.
     - Set `TerrainData.OccluderEnable = false` on bare maps (`SurfaceBiome.DisableTerrainOccluder`).
     - Also bury Hoth's `electricit` FX and hide old terrain decals (`GroundCover.HideOld()`).

3. **Uniform ground paint without losing fine tiles (`GroundPaint.CoverAll`)**
   - Root cause: Original `Clear()` left rocky stains and square gaps where shader combinations did not allow removing layers, and an early `CoverAll()` only kept squares where Layer 0 had previously existed (dropping 37 fine 64 m tiles on Takodana and 20 on Geonosis where Layer 0 had been hidden under buildings/cliffs).
   - Fix: `CoverAll(int cover, bool soft)` collects every distinct `(size, ix, iz)` square across **all** layers (`finerLost = 0`) and fills all 4 children whenever any child exists. Verified by `GroundPaint.CheckFull()`. Uses Layer 0 alone on `Hoth_01` and `Geonosis_01`, and Layer 0 + Layer 11 (`T_NAT_TAK_TakodanaBase_Grass_01_CS`, soft density `[145..255]`) on `Takodana_01`.

4. **Multi-donor bundling & game mode selection (`Exporter.cs`, `NewMap.cs`, `public/home.js`, `holoforge.mjs`)**
   - `EditFile.folder` lets `ModTool planets` combine planets from different donor maps into a single `.fbmod`.
   - `NewMap.cs` propagates `keep` textures across sibling planets sharing a donor bundle and preserves chunk `H32` hashes.
   - Step 2 of the planet wizard (`public/home.js`) lets the user choose which supported game modes to enable.

---

## 3. Blurry Terrain Tiles: Everything Tried and Ruled Out

**Symptom:** Adjacent axis-aligned square terrain tiles right next to the player show razor-sharp detail on one side of the tile border and blurry/smooth low-resolution ground on the other side. Happens on all three donors (`Geonosis_01`, `Takodana_01`, and `Hoth_01` when given a textured sand surface—plain white snow on Hoth merely hides it).

**Do not re-test any of the following—every single one has been ruled out in-game:**

| # | Hypothesis / Experiment | Test Mod | In-Game Result | Conclusion |
|---|---|---|---|---|
| 1 | Tightening `HeightTree` min/max bounds, fixing occluder heights, removing `detail = 255` everywhere | Test 17 | Hoth looked clean (white snow); Geonosis & Takodana stayed blurry | **Ruled out** |
| 2 | Increasing `VisualTerrain` atlas size (`bytes 117 & 121`: `2048 → 4096`) | Tests 18, 20, 21 | Still blurry on Geonosis (and Takodana is already `4096 × 4096` in vanilla) | **Ruled out** |
| 3 | Using `Hoth_01` as a single universal base for snow, sand, and grass (swapping textures + lighting) | Test 19 (`test-19-three-terrains.fbmod`) | `Snow Peaks` flawless; `Golden Dunes` on `Hoth_01` showed the **exact same 90° sharp-vs-blurry square tile corner**, plus winter soldiers, snowfall VFX, icy specular shader, white horizon mountains, and Hoth loading screen | **Ruled out** (Hoth is not immune; white snow only masks the blur, and Hoth hard-bakes winter theme) |
| 4 | Setting `TerrainStreamingTree` hidden-LOD reduction factors (`f5`, `f9`: `2, 5 → 1, 1`) + zeroing all `HeightTree` occluder grids + restoring all lost fine paint squares (`finerLost = 0`) | Test 21 (`Red Dunes 1 Fix`) | Still blurry | **Ruled out** |
| 5 | Forcing `HeightTree` `detail = 255` across all touched patches (`maxDetail`) | Test 21 (`Red Dunes 2 MaxDet`) | Still blurry | **Ruled out** |
| 6 | Leaving `GroundPaint` and `GroundColour` 100% untouched vanilla | Test 21 (`Red Dunes 3 OrigPaint`) | Still blurry | **Ruled out** (`Repaint` / `CoverAll` / `GroundColour.Soften` are not the cause) |
| 7 | DirectX 12 (`GstRender.EnableDx12 1` in `ProfileOptions_profile`) | Verified with user | Kyber forces DX11 (`DX12` option is not even exposed under Kyber) | **Ruled out** |
| 8 | In-game Graphics / Texture Quality / Terrain Quality settings (`Medium` vs `Ultra`) | Re-tested `test-20` on **Ultra** | Exact same low-quality ground spots on Ultra | **Ruled out** |
| 9 | `NewMap` custom bundle / Kyber loading (`FirstMip`, `H32`, `MeshVariationDatabase`) | Test 22 (`Geo 2 FullVanilla`: full `Geonosis_01` WITH `World_Content`, untouched terrain) | **Looks completely normal** | **Ruled out** (`NewMap` & Kyber load terrain accurately) |
| 10 | Cloning `TerrainStreamingTree` to a custom path + new `ResRid` | Test 22 (`Geo 3 TinyNudge`: bare, cloned tree, only 1 point at `-1024,-1024` nudged `0.15 m`) | Identical to `Geo 1 OrigBare` (paths sharp, rock/cliff areas blurry) | **Ruled out** |
| 11 | Omitting `World_Content` alone (0 bytes of terrain edited) | Test 22 (`Geo 1 OrigBare`: bare, 100% untouched vanilla terrain, exact vanilla spawn heights) | **Paths are sharp; cliffs and spots where rocks/cliffs used to sit are low quality/smooth** | **Key finding:** even 100% unmodified vanilla terrain already has low-quality ground baked where scenery covered it |
| 12 | Flattening heightfield (`HeightTree.Apply`) alone without `Close`/`Even`/`Repaint`/`Room`/`OccluderEnable`/`old`/`shadows` | Test 23 (`Split 1 FlatOnly`) | Paths sharp, old-rock areas low quality (plus spikes where `Even()` was skipped) | **Ruled out** as sole cause of under-rock blur |
| 13 | `HeightTree.Close()` + `HeightTree.Even()` alone (no flattening) | Test 23 (`Split 2 EvenOnly`) | Same as `Geo 1 OrigBare` (paths sharp, other areas low quality) | **Ruled out** |
| 14 | Bare cleanup alone (`Room` 4096 + `OccluderEnable = false` + burying old occluders + far shadows off, no flattening) | Test 23 (`Split 3 CleanOnly`) | Same as `Split 2 EvenOnly` (just lighter mountains) | **Ruled out** |

---

## 4. Technical Findings from Game Files

- **Donor map viability for grass:**
  - `Yavin_01`: `Yavin_012` (scenery) has `AutoLoad = false` and event/property/link connections wired into `GameModes` — cannot be cleanly stripped bare.
  - `Takodana_02`: `Content` has `AutoLoad = true` but 5 event connections wired into `Mode1` (Supremacy) and `GameModes`, and has no Arcade (`Blast`).
  - `Kashyyyk_02`: `bare = true`, Instant Action only (no Arcade), but Layer 0 is beach sand & mud rather than grass.
  - `Takodana_01`: `bare = true`, clean native grass (`Layer 0 + Layer 11`), supports Arcade (`Blast`) + GA/Strike/HvV/Showdown, but has no Instant Action in vanilla.
- **`World_Content` / `Content` contents:** Audited all child layers and resources of `Geonosis_01/World_Content`, `Takodana_01/Content`, and `Hoth_01/Content`. None contain any terrain settings or special terrain shaders—only static models, Havok physics, decals, occluders, and VEs.
- **`TerrainStreamingTree` structure verified against Frosty LevelEditor source:**
  - Header (`0..25`): `unblurredSamplesPerNodeSidePot=256`, `trackTextureDetailFalloff=1`, `invisibleDetailReductionFactor=2`, `occludedDetailReductionFactor=5`, `resourceBlurriness=0`, `unknown=2`, `nodeCount`, `freeStreamingEnabled=1` (identical across all 39 maps).
  - Sections: `0 = HeightfieldTree`, `1 = TerrainMaskTree`, `2 = TerrainColorTree`, `3 = TerrainMaterialTree` (RLE physics/sound material IDs), `4 = DestructionDepthTree`, `0xFF` followed by `nodeCount × 23` streaming node records.
  - `HeightTree` leaf depth is `64 m` (Level 7) across the entire `Geonosis Mode9` and `Takodana TDM` play areas, and `GroundPaint` is `32 m` across almost all of `Geonosis Mode9` and `64 m` across all of `Takodana TDM` — so the blur inside the play area is not simply missing Level 7 height nodes.
- **Geonosis Layer 0 vs path layers:**
  - Layer 0 (`__1m_1v__2d__0_graph`) binds `T_GEO_BaseSandFlat_01_CS/_NHA`, `T_GEO_BaseSandslope_01_CS/_NHA`, and `T_Naboo_TerrainMask_01`.
  - On vanilla Geonosis paths, DICE painted detailed gravel/pebble/track layers (`L1`, `L7`, `L12`, `L13`, `L14`) with 3D `MeshScattering` pebbles, leaving smooth sand underneath removed rocks and cliffs.

---

## 5. Recommended Path Forward (Next Time)

Instead of fighting DICE's baked `TerrainStreamingTree` / `VisualTerrain` virtual-texture pipeline (no public BF2 editor compiles `TerrainStreamingTree` from scratch):

- **Mesh-based terrain (how major Kyber custom-planet mods like Coruscant, Mustafar, and Mandalore work):**
  - Hide or sink the donor's `TerrainEntityData` (`Visible = false`, or keep it below as a fallback) and generate the ground at export time as **tiled/sculpted 3D static meshes (`StaticModelEntityData`) with Havok collision and standard tiling PBR textures** (reusing Holoforge's existing `Feature.Models.cs` + Havok pipeline).
  - Benefits:
    1. **100% uniform, razor-sharp ground everywhere** (standard GPU mipmaps + anisotropic filtering; zero Virtual Texture tile blur or under-rock low-res zones).
    2. **Decouples ground biome from donor map & game modes** — snow, sand, grass, or any custom PBR ground can run on a donor that supports **both Arcade and Instant Action** without dragging along mismatched weather/soldiers.
  - Trade-offs:
    - Native `TerrainDynamicDecal` (footprints/craters) and automatic `TerrainMeshScattering` only attach to `TerrainEntityData` (though foliage/rocks can still be placed via Holoforge's scatter tool as regular models).
    - Needs mesh chunking + per-chunk Havok collision generation from the heightfield grid (step 3 of the roadmap: *Collision that follows models* pairs directly with this).
