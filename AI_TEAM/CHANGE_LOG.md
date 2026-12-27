# PROJECT LAMARIO — CHANGE LOG

Reverse-chronological record of all meaningful changes made by the AI team.

---

## 2026-12-27 — Photoreal round 1: real shade, film curve, grass in the depth pass, no black collars (Claude, branch `photoreal-round1`)
- **Why:** both audits (Lamario audit and path to photorealism; Lamario Photorealism Spec) and Google Lens agree the pictures read as renders. The biggest cause that code can fix: shade lit far too evenly (sky light x1.6, a x1.32 low-sun boost, ambient-occlusion floors of 45 %, a white mist between trees), then graded with contrast +31 on a straight Neutral curve. Darkest 1 % of pixels sat at 10-13 % grey; photographs of woods go nearly black there.
- **Light (`LamarioLighting.hlsl`, `LamarioSky.cs`):** sky light 1.6 -> 1.25, low-sun boost 1.32 -> 1.12, AO floors 0.45/0.85 -> 0.22/0.72. `LamAged` colour noise about half as strong and its fine octave only within ~3 m (speckle).
- **Air (`LamarioCommon.hlsl`, `LamarioShafts.shader`):** moist haze between trunks halved; light-shaft base density 0.0011 -> 0.0005, strength 1.9 -> 1.45.
- **Leaves (`LamarioPlantPass.hlsl`):** colour varies spray by spray inside each crown, a few yellowed leaves; crown hearts 0.85 -> 0.52 of the sky.
- **Grass and ferns (`Meadow.shader`, `Undergrowth.shader`):** new DepthOnly and DepthNormals passes, so SSAO, the lens blur and the haze see every blade (before, they took grass for the ground behind it); meadow grass now takes SSAO; its sky boost 1.42 -> 1.12, blade feet darker.
- **Trunk feet (`LamarioBarkPass.hlsl`, `LamarioPlantPass.hlsl`, `LamarioGroundPass.hlsl`, `Meadow.shader`):** the near-black soil collar (0.088 albedo, occlusion x0.55) and the dark painted disc on the ground are replaced by litter-coloured soil that keeps the bark grain; SSAO gives the contact.
- **Camera (`LamarioPhotoreal.cs` new, `LamarioLook.cs`, scene):** ACES instead of Neutral, contrast 31 -> 0, saturation -13 -> -6, bloom 0.24 -> 0.12, vignette 0.20 -> 0.16, grain 0.16 -> 0.12; open-ground exposure 0.72 -> 1.05 so mid-tones stay where they were; SSAO 1.1 / 0.5 m / direct 0.2. `LamarioPhotoreal` applies the profile and SSAO values once per machine when the project opens (the .asset files are in LFS, which this session could not push), and from Tools > Lamario > Apply Photoreal Camera. `LamarioLook.Pipeline` writes the same values.
- **Lens (`LamarioShafts.shader`):** about one pixel of lateral colour at the corners.
- **Hills (`HillScatter.cs`):** rocks, logs, stumps, shrubs drawn until ~5 px tall, up to 280 m (was 8 px / 170 m).
- **Textures:** 124 textures whose source is above 2K now import at 4096 (ground layers, scans, bark, Pack2); `LamarioLook` and `LamarioScans` ask for 4096 too.
- **Test tool (`LamarioCapture.cs`):** Tools > Lamario > Capture 6 Random Spots photographs six random places over the map from the editor, to Captures/Random_<time>.
- **Checks:** every pass of every shader compiled with glslang against URP 17.6 (456 stages, 0 failed; LamarioPlant's instanced variants could not be checked by that tool); changed C# files parse with Roslyn. **Not verified:** Unity compile, any picture, frame time. Nobody has seen this round in Unity yet.
- **Undo:** `git checkout hdrp-photoreal-overhaul` (nothing on it was changed).

## 2026-12-24 — Trunks stand still, home-made fallen trees gone, greener land (Claude Code)
- **Trunks:** wind bent anything far from the foot of the tree, so leaning and thick trunks swayed. Now measured from the real stem (`LamarioWind.hlsl`). Calculated in the strongest gust: 20 of 34 kinds moved, up to 15 cm; now none.
- **Fallen trees:** modelled ones removed; photoscanned dead trunks instead. 170 garden shrubs and sedges and 52 pale round bushes switched off in the scene.
- **Look:** greener grass and hills, brighter shade, no bottle-shaped trunks, no torn bark close up, no white hills or black pool in storms.
- **Own bug caught before delivery:** the pool fix hid streams above eye height; now limited to the mirror camera.
- **Checks (work copy, final version):** physics all passed, 0 failed shader variants, 0 m2 missing water, nothing in the air, 0.00% flicker at 3 places, 17-22 ms a frame on 5 views.
- **Not verified:** the owner's AI test, a standalone build.
- **Restore point:** `C:\Users\schum\Lamario_URP_Backup_2026-12-24_before_pass18`.

## 2026-12-23 — Real leaves at every distance, clearer water, scanned stumps (Claude Code)
- **Leaves:** beyond about 8 m every twig was one flat picture. All 23 leafy tree models now carry single leaves at every detail level (`Tools/broadleaf/trees.py`, `Assets/Forest/Trees`).
- **Ground:** curled fallen leaves and sticks, silt between shore stones, duller dry stones (`LamarioMeadow.cs`, `Undergrowth.shader`, `LamarioGroundPass.hlsl`, `LamarioStone.shader`).
- **Water:** less milky, sharper reflections, ripples in patches, softer line on land (`StreamWater.shader`).
- **Faults found:** straight dark edges on bare ground (a hard switch in the hollow shading), stretched grain on big stones; both fixed.
- **Replaced:** 7 modelled stumps by scans, 52 garden bushes (Abelia) by a wild shrub (`LamarioStumps.Run`).
- **Picture:** contrast 38, saturation -13.
- **Checks (work copy):** physics all passed, 0 failed shader variants, 0 m2 missing water, 0.00% flicker while nothing moves at 3 places. These ran before the final contrast change; pictures were retaken after it. Speed, two runs each on 5 views: old 22.1 ms, new 21.8 ms.
- **Blind test (local gemma4:26b, before the contrast change):** 4 game pictures all RENDER, 2 real photos PHOTO. The goal is not met. It could not be repeated: the model crashes while loading.
- **Not verified:** a standalone build, the exact spot of the owner's screenshot.
- **Restore point:** `C:\Users\schum\Lamario_URP_Backup_2026-12-23_before_real_leaves` (205 replaced files).

## 2026-12-23 — Grass lit in clumps, real cloud folds, solid trunks (Claude Code)
- **Own faults in the last before/after picture:** root flare split trunks into two legs with torn bark, and leaves grew straight out of bark. Fixed in `LamarioBarkPass.hlsl` and `LamarioPlantPass.hlsl` (close trees only).
- **Grass:** tussocks are lit as one body with a bright and a dark side, less difference from blade to blade with distance, greener (`Meadow.shader`, `LamarioMeadow.hlsl`).
- **Sky and air:** clouds with self-shadowed folds and finer painting (`LamarioClouds.shader`, `LamarioSky.cs`), thinner near haze (`LamarioCommon.hlsl`).
- **Picture:** contrast 24, exposure 0.55, saturation -9 (`LamarioLook.cs`, `MeadowVolumeProfile.asset`).
- **Checks (work copy, final files):** physics all passed, 0 failed shader variants, 0 m2 missing water, 0.00% flicker while nothing moves at 2 places. The seat audit ran before the last leaf edit.
- **Blind test (local gemma4:26b):** 7 game pictures judged, all RENDER; 2 real photos PHOTO. The goal is not met.
- **Not verified:** a standalone build, the exact spot of the owner's screenshot.
- **Restore point:** `C:\Users\schum\Lamario_URP_Backup_2026-12-23_before_clouds_clumps` (9 replaced files).

## 2026-12-23 — Tree feet, mixed grass, fuller far crowns (Claude Code)
- **Tree feet:** the round leaf disc is now ragged and patchy, trunks flare into root buttresses, branch stubs wear bark (`LamarioMeadow.hlsl`, `LamarioGroundPass.hlsl`, `LamarioBarkPass.hlsl`).
- **Grass:** thinner stalks and seed heads, thin grass under crown edges, stronger height variation (`Meadow.shader`, `LamarioMeadow.cs`, `LamarioMeadowBake.cs`; maps rebaked). Plants in the open are no longer 2.7 times too large (`Undergrowth.shader`).
- **Far trees:** crowns looked bare. `LamarioCapture.cs` took its pictures without the 4x edge smoothing the game is set to, which hid this in earlier passes; fixed there, and crowns filled (`LamarioPlantPass.hlsl`, `LamarioTreeFar.shader`).
- **Light:** lower contrast, softness growing with distance (`LamarioShafts`).
- **Checks (work copy, final files):** physics all passed, 0 failed shader variants, 0.00% flicker while nothing moves. Water and seat audits rerun too. Flicker at 2 places after the last edit. Speed over ten measurements a run: new 20.7, 19.8, 18.0, 18.0 ms; old 19.1, 18.0 ms (a denser grass version was slower and was dropped).
- **Blind test (local gemma4:26b, 4 of 7 pictures done):** two hillside pictures called RENDER, the lake picture and a real photo called PHOTO.
- **Not verified:** import in the owner's open editor, a standalone build, the exact spot of the owner's screenshot.
- **Restore point:** `C:\Users\schum\Lamario_URP_Backup_2026-12-23_before_roots_grass` (18 replaced files).

## 2026-12-23 — Real spruces, seated rocks, no more pop-in (Claude Code)
- **Floating rocks:** about 380 scattered rocks and logs hung in the air because they were placed by their bounding box. They are now seated by their real underside (`HillScatter.cs`); 10 hand-placed ones were lowered. `LamarioSeatAudit.Run`: 0 in the air, 5 with a slight overhang.
- **Pop-in:** plants are made ahead of time on all sides and each one eases in at its own distance (`HillScatter.cs`, `LamarioDraw.cs`, `LamPlace` in `LamarioCommon.hlsl`).
- **Spruces:** all fir models replaced. Needles and branches are modelled and rendered in Blender (`Tools/conifers/spray.py`, `textures.py`), trees grown by `Tools/conifers/trees.py`, imported by `LamarioConifers.Run`. Positions are unchanged. Do not run `LamarioLook.Reapply -rebuildFirs`: it brings the old firs back.
- **Light and ground:** light under trees falls from above, less grey haze, calmer moss, finer grain on bare rock near the eye. A rounding error in `LamHash` drew straight seams through ground and rock; fixed.
- **Speed:** untouched stones no longer ask for their position every frame (`WorldPhysicsProp.Changes`), distant squares of forest are drawn in one go (`FarForest.cs`).
- **Checks (work copy, delivered files compared byte for byte):** physics 32/32 twice, 0 failed shader variants, 0 m2 missing water, 0.00% flicker while nothing moves, 5 places.
- **Not verified:** the owner's open editor, a standalone build.
- **Restore point:** `C:\Users\schum\Lamario_URP_Backup_2026-12-23_before_spruces` (replaced files, plus `NEW_FILES.txt`).

## 2026-12-23 — Missing water, real meadow, sunbeams (Claude Code)
- **Missing water:** two river mouths (x 20 z -572, 1601 m2; x 266 z 771, 580 m2) had beds above their water level. `LamarioRiverDig.cs` lowered the beds and shaped gravel banks. `LamarioWaterAudit.cs` compares planned and visible water over the whole map: 2181 m2 missing before, 0 after.
- **Meadow:** single blades of grass, stalks, seed heads, flowers, herbs and ferns (`LamarioMeadow.cs`, `Meadow.shader`, `LamarioMeadowBake.cs`) replace the old tufts; they bend in wind and are coded to lean away from walkers. Undergrowth now grows on slopes up to about 47 degrees.
- **Light:** sunbeams (`LamarioShafts`, a feature in `PC_Renderer.asset`), new exposure and colour, the game starts at 7:12 in the morning. Whitish bushes and nettles are green. Water at screen edges is no longer milky.
- **Checks (work copy, `Assets/` identical apart from five unused `Water_*` meshes only here):** physics 32/32 twice, 0 failed shader variants (one harmless warning), 0.00% flicker while nothing moves at 5 places, 14-27 ms per frame at the places measured.
- **Not verified:** the owner's open editor, a standalone build, a close-up of grass bending underfoot. When the sun takes a step, up to 23% of pixels change in the open meadow (steps happen only while the camera moves).
- **Known weak spots:** dense fir wood is hazy and flat; steep leaf-covered slopes are still uniform.
- **Restore point:** `C:\Users\schum\Lamario_URP_Backup_2026-12-23_before_meadow` (replaced files, plus `NEW_FILES.txt`).

## 2026-12-23 — Living forest: real cliffs, wet bark, falling leaves (Claude Code)
- **Summary:** Cliffs rebuilt as solid 3D rock (244 tiles with colliders) on naturally eroded land; ground textures follow the slope instead of stretching; bark, rock and ground have real relief; rain makes bark shiny, runs down it and drips from trees; wind tears leaves off that fall and lie; feet shift pebbles, press footprints, bend plants and kick leaves. New firs, dead trees, logs, ferns, nettles and other plants from CC0 Poly Haven scans. River foam, far-tree pictures and rainy exposure corrected.
- **Follow-up 00:20:** `HillTerrain` reads its height files from disk while Unity is still importing them (one-time `FileNotFoundException` during the first import); compiler and leaf-name warnings cleared.
- **Rebuild tools:** `LamarioCliffs.Run`, `LamarioRiver.Run`, `LamarioLook.Reapply` (`-rebuildFirs`), `Tools/landscape/`.
- **Checks (separate copy with identical `Assets/`):** `LamarioPhysicsCheck.Run` all passed; `LamarioLook.CheckShaders` 0 failed variants; no flicker in still scenes. The last edit after the physics check was to the cliff shader only.
- **Not verified:** a standalone build; a run inside the owner's open editor. Frame time measured 15-55 ms in batch mode with a second editor open.
- **Restore point:** `C:\Users\schum\Lamario_URP_Backup_2026-12-23_before_living_forest` (replaced files, plus `NEW_FILES.txt`).

## 2026-12-22 — Relief, solid shapes and forest pass (Claude Code)
- **Riverbeds and shores:** flat pictures of pebbles replaced by real stones (`RiverStones.cs`, `Lamario/Stone` shader, `Assets/Ground/Stones/`, 14 shapes at 4 levels of detail). Stones of 9 cm and up near the player have weight.
- **Ground:** within 30 m the ground is real relief from its height maps (tessellation in `TerrainGround.shader` / `LamarioGroundPass.hlsl`). Looks only: the ground collider stays smooth.
- **Rigidbodies:** boxes and spheres replaced by hulls fitted to each model (`LamarioShapes.asset`, made by `LamarioShapeBaker.cs`), weights from real volume and density, pushing with a limited force at the point of contact, rolling resistance (`WorldPhysicsProp.cs`). Prefab files still hold the old values; they are corrected when the game starts.
- **Forest:** seven tall tree species with high crowns, denser and darker woods, ferns and litter, trunk colliders placed at the drawn stems (`FarForest.cs`, `LamarioTrees.cs`).
- **Speed:** hill objects and stones are drawn in shared batches (`HillScatter.cs`, `RiverStones.cs`).
- **Checks, on the final files in a separate copy with identical `Assets/`:** `LamarioPhysicsCheck.Run` all passed; `LamarioLook.CheckShaders` 0 failed (vertex and fragment stages only); standing-still flicker 0.00% at 6 places; 17-27 ms per frame at those places with a second Unity open.
- **Not verified:** a standalone build; a run inside the owner's open editor; walking into tree trunks has no automatic check.
- **Replaced files:** `C:\Users\schum\Lamario_URP_Backup_2026-12-22_before_relief` (`REPLACED_FILES.txt`, `NEW_FILES.txt`).

## 2026-12-22 — Realism pass 2: grey ground, jittery light, stock-sky reflections (Claude Code)
- **Jittery light:** the sun turned a hair every frame and redrew every leaf shadow. It now moves in 0.1 degree steps, only while the camera moves (`LamarioSky.SunHour`); a day lasts 6 h instead of 30 min; ambient occlusion uses a fixed pattern.
- **Grey ground:** see-through blending of leaf layers, too much sky shine in shade and grey litter textures. New litter textures, opaque blending, leaf-tinted shade, loose fallen leaves near the camera (`GrassField.ScatterLeaves`).
- **Reflections:** water and wet surfaces mirrored Unity's stock blue sky at all hours (`realtimeReflectionProbes` is off in Quality settings). `LamarioSky.MirrorSky` now paints the game's own sky and clouds for them; project settings untouched.
- **Also:** black trunk feet, stretched pebbles on steep banks, painted-looking far trees, dotted water reflections, brighter moonlight.
- **Checks:** `LamarioPhysicsCheck.Run` 19/19 (two new light checks), `LamarioLook.CheckShaders` 0 failed, 14 views plus dusk, night, rain and fog, in a separate copy with identical `Assets/`.
- **Not verified:** a standalone build; a run inside the owner's open editor. Replaced files: `C:\Users\schum\Lamario_URP_Backup_2026-12-22_before_realism`.

## 2026-12-22 — Photoreal overhaul on URP (Claude Code)
- **Summary:** Project stays on URP 17.6 (an HDRP conversion was tried and reverted; parked in `Tools/hdrp_attempt/`). New sky, clouds, light, ground, water, plant and tree rendering, distant forests, and corrected physics. Leftover HDRP project settings restored to their URP versions; old copies in `Tools/hdrp_attempt/ProjectSettings/`.
- **One command owns the look:** `Tools > Lamario > Apply Look` (`Assets/Editor/LamarioLook.cs`) sets materials, trees, lighting and render settings. The older builders call it when they finish. Change values there, not on single materials.
- **New runtime scripts:** `LamarioSky.cs`, `LamarioWorldData.cs`. **New shaders:** `LamarioPlant`, `LamarioTreeFar`, `LamarioTreeBake`, `LamarioClouds`, `LamarioSkyView`, `Assets/Shaders/Include/*`. **Rewritten:** `FarForest.cs` drawing, `StreamWater`, `TerrainGround`, `LamarioWeatherSky`, `SimplePlayer.cs`.
- **Physics:** gravity 9.81; weight and floating from real densities; stones collide as their own shape; ground colliders on the whole map (previously only the middle 1.2 km).
- **Checks (batch mode, exit by themselves):** `LamarioPhysicsCheck.Run`, `LamarioLook.CheckShaders`, `LamarioCapture.Run`. All passed on 2026-12-22 in a separate copy of the project with identical `Assets/`.
- **Not verified:** a standalone build; a run inside the owner's open editor.

## 2026-12-13 — `LAM-001` Unity Compile Validated & Completed
- **Summary:** Ran `python AI_TEAM/tools/ollama_worker.py health` (Ollama offline at `http://127.0.0.1:11434`, timed out). Verified Unity is not running, then executed Unity batchmode compile check (`-batchmode -quit -logFile Logs/BatchValidate.log`), which exited with code `0` and 0 `error CS` or exceptions. Marked `BUG-001` as `Resolved` and moved `LAM-001` to `COMPLETED_TASKS.md`.
- **Files Updated:**
  - `AI_TEAM/ACTIVE_TASKS.md`, `AI_TEAM/TASK_QUEUE.md`, `AI_TEAM/COMPLETED_TASKS.md`, `AI_TEAM/BUG_REPORTS.md`, `AI_TEAM/PROJECT_STATUS.md`, `AI_TEAM/NEXT_STEPS.md`, `AI_TEAM/CHANGE_LOG.md`

## 2026-12-13 — `LAM-001` Drafted, Audited & Applied (Pending Unity Compile)
- **Summary:** Dispatched `LAM-001` (`LamarioIntegrityValidator.cs`) to Ollama `gemma4:26b`. Audited staged draft, logged 5 defects as `BUG-001` in `AI_TEAM/BUG_REPORTS.md` (broken `MenuItem` separator, `Path.Combine` leading-slash bug, unsafe additive scene open/close, missing `try/finally` on `UnloadPrefabContents`, and overly broad recursive physics checks), fixed all 5 issues, and applied `Assets/Editor/LamarioIntegrityValidator.cs`. Unity batchmode compile check exited with code `198` (`No valid Unity Editor license found` in `Logs/BatchValidate.log`), so `LAM-001` remains in `Validating` until Unity Hub/license is active.
- **Files Created / Updated:**
  - `AI_TEAM/staging/LAM-001/draft.md`, `AI_TEAM/staging/LAM-001/files/Assets/Editor/LamarioIntegrityValidator.cs`
  - `Assets/Editor/LamarioIntegrityValidator.cs` (new)
  - `AI_TEAM/ACTIVE_TASKS.md`, `AI_TEAM/TASK_QUEUE.md`, `AI_TEAM/BUG_REPORTS.md`, `AI_TEAM/PROJECT_STATUS.md`, `AI_TEAM/AGENT_STATUS.md`, `AI_TEAM/NEXT_STEPS.md`, `AI_TEAM/CHANGE_LOG.md`

## 2026-12-13 — Architecture Switch to Antigravity + Ollama (`gemma4:26b`)
- **Summary:** Removed Claude Desktop and ChatGPT/Codex MCP configurations (`CLAUDE.md`, `lamario_mcp_server.py`, `claude_desktop_config.json`, Codex `[mcp_servers.lamario_workspace]`). Reconfigured Project Lamario to run as a 2-AI autonomous loop: **Antigravity** (Lead Architect, Idea Generator, Auditor, Unity Validator) + **Ollama `gemma4:26b`** (Local Worker writing staged drafts to `AI_TEAM/staging/`).
- **Files Created / Updated:**
  - `AI_TEAM/tools/ollama_worker.py` (new)
  - `AGENTS.md`, `.agents/skills/lamario-coordinator/SKILL.md`
  - `AI_TEAM/TEAM_RULES.md`, `AGENT_STATUS.md`, `TASK_QUEUE.md`, `NEXT_STEPS.md`, `CHANGE_LOG.md`
  - Updated scheduled automation `Lamario Autonomous Coordinator`

## 2026-12-13 — `LAM-000` (Antigravity)
- **Summary:** Initialized `AI_TEAM/` coordination files, `.gitignore`, and Git (`git init`, no unreviewed commits made).

## 2026-12-13 — Autonomous Coordinator Tick (Antigravity)
- **Ollama Health:** `ollama_worker.py health` timed out at `http://127.0.0.1:11434`; recorded `Offline` in `AI_TEAM/AGENT_STATUS.md` and proceeded with Antigravity-only auditing.
- **LAM-001:** Still `Validating` in `ACTIVE_TASKS.md` (Unity batchmode compile check previously exited with code 198: no valid Unity Editor license).
- **LAM-002 (Completed):** Audited `SimplePlayer.cs`, `PhysicsContactSource.cs`, `PhysicsInteractionField.cs`, `EnvironmentalPhysicsRuntime.cs`, and `WaterBuoyancy.cs` against `Docs/EnvironmentalPhysics.md`. Zero defects or per-frame GC allocation hazards found.

## 2026-12-23 — Trunks, far forest, drawing cost (Claude)
- New: `LamarioReduce.cs` (tree simplifier that keeps trunks whole), `LamarioDraw.cs` (one upload, indirect draws), `LamarioPlants.cs`, tools `LamarioLineup.cs`, `LamarioWalkFilm.cs`.
- Trees rebuilt; branches swing as a whole; more falling leaves and visible drips; fewer rock piles; storm light and lightning fixed; force of feet on stones limited.
- Checked in the work copy: physics check passed twice, shader variants 0 failed. Replaced files: `C:\Users\schum\Lamario_URP_Backup_2026-12-23_before_trunks_and_fps` (`NEW_FILES.txt` lists the added ones).

## 2026-12-23 — Real forest (Claude)
- New: `Undergrowth.shader` and `Tools/undergrowth` (ferns and forest herbs modelled in Blender), hanging spruce branches (`Tools/conifers`), seedlings, `LamarioTreeAudit.cs`, `LamarioForestPlants.cs`, `LamarioPlantSheet.cs`.
- Trunks stand still in wind; roots follow the ground; trees keep apart and out of rock (`FarForest.banned`); grass kept out of stones; garden plants, flat ferns and bricks switched off; forest floor recoloured.
- Checked in the work copy: physics passed twice, 0 failed shader variants, 0 missing water, 0 trees in rock. Replaced files: `C:\Users\schum\Lamario_URP_Backup_2026-12-23_before_real_forest` (`NEW_FILES.txt` lists the added ones).

## 2026-12-23 - Real light under trees (Claude)
- New: `LamarioSkylight.cs` (Tools > Lamario > Bake Light Under Trees; run again after trees change) and `Assets/Forest/Generated/Skylight*.asset`: how much sky each place sees, and from which side.
- Leaves pass light on, moist air between trees, colours vary on every surface, ferns bent and varied, camera glare/corners/grain, eye adapts to the real light.
- Checked in the work copy: physics passed, 0 failed shader variants, 0 missing water, no flicker. Local picture judge (gemma4): parts of pictures pass as photographs, whole pictures do not yet. Replaced files: `C:\Users\schum\Lamario_URP_Backup_2026-12-23_before_real_light`.

## 2026-12-23 - True mirror in the water, natural banks (Claude)
- New `LamarioMirror.cs`: second camera below the surface, starts by itself in play, renders every second frame, only when water is in view.
- Banks: `Waterways.Beach` / `LamBeach` (keep the two the same) decide where gravel bars and overhanging turf lie; meadow rebaked.
- Every tree bends differently (`LamarioWind.hlsl`); far tree cards reworked; high thin clouds; mist lies in banks.
- Checked in the work copy: physics passed, 0 failed shader variants, 0 missing water, at most 0.01 % flicker. Local judge (gemma4) still says "render". Replaced files: `C:\Users\schum\Lamario_URP_Backup_2026-12-23_before_true_mirror`.

## 2026-12-23 — Claude: light through leaves, sky, mist, stems, ferns (pass 11)
- Leaves and needles glow against the sun, strongest at a crown's rim (`LamShade`, `LamSurface.seep`).
- Matt surfaces no longer turn chalk white against the sun (far trees, slopes, litter): shine limited in `LamShade`.
- Bright sky keeps its clouds (`LamRoll`, `_LamExposure`); soft glare round the sun; the far sea fades into the sky (`StreamWater`).
- Mist lies in drifting pockets (`LamDrift`) in the haze and the light shafts.
- Trees bend in slow curves only (`LamarioWind.hlsl`): no more kinked trunks or onion-shaped stems.
- Every fern has its own width, angle, curve and missing or half-grown fronds (`Undergrowth.shader`).
- Checked in the test copy: physics all passed, 0 failed shader variants, water missing 0, no flicker standing still.
- Backup: `C:\Users\schum\Lamario_URP_Backup_2026-12-23_before_backlight`

## 2026-12-23 — Claude: a real old meadow (pass 12)
- Grass in uneven tussocks with gaps, laid-flat patches and patches of different grasses; no more pale upright "candles" (`Meadow.shader`).
- Mounds and small slope steps, 0 to 25 cm, never below the smooth land (`MeadowHump`, baked by `LamarioMeadowBake`; `LamHummock`).
- Thickets of herbs and bracken in the open; more sticks, logs, mossy rocks and bushes outside the woods (`GrassScene`, HillScatter layers).
- Trunks widen into roots, have burls, and stand in dark, leaf-covered ground (`MeadowFoot`, `LamarioBarkPass`, `LamarioGroundPass`).
- Near trees differ in width and height by the same numbers as their far cards (`LamarioWind.hlsl`); warm light thrown back from sunlit grass.
- Fewer hidden blades, so speed is unchanged (old 20.9 ms, new 20.6 ms over the same four views).
- Checked in the test copy: physics, shaders, water, seats (0 in the air), no flicker standing still.
- Backup: `C:\Users\schum\Lamario_URP_Backup_2026-12-23_before_old_meadow`

## 2026-12-23 — Claude: new trees, hills, light and physics speed (pass 13)
- All leafy trees regrown (`Tools/broadleaf`, `LamarioBroadleaf`): 29 kinds incl. bushes, single modelled leaves up close, dead and broken limbs.
- Spruces near and at mid range built from modelled shoots, no flat branch panels (`Tools/conifers`, `LamarioConifers`).
- Bushes, saplings and young spruces on hillsides (`FarForest.Scrub`); rust, straw, moss and thatch in the meadow; more fallen twigs.
- Mist follows the land and thickens with distance (`LamHaze`); more sky light in shade; sun on water breaks into flashes (`StreamWater`).
- Physics bug fixed: sticks and stones became solid over the whole view and piled up while walking. Now solid within 36 m, released past 60 m unless moved (`HillScatter.Solidify/Loosen`).
- Checked in the test copy: physics all passed, 0 failed shader variants, water missing 0, no flicker standing still. Speed over four views: old 21.2 ms, new 20.5 ms (first view 3 ms slower, last 3.5 ms faster).
- Not copied: `Tools/broadleaf/trees.bin` (large; `trees.py` makes it again).
- Backup: `C:\Users\schum\Lamario_URP_Backup_2026-12-23_before_new_trees`

## 2026-12-23 - Pass 17: old forest (Claude)
- New trees, see Tools/broadleaf/trees.py `OLD` -> giants.bin: 4 old broadleaf trees with roots, 2 thin poles, 2 fallen trees. Import: `LamarioBroadleaf.Run -oldTrees`.
- FarForest: `Elders` plants giants and fallen trees first (also at the start area and shores), trees grow in groups; fallen stems have colliders. RiverStones keep clear of trunks.
- After tree changes run: TreeAudit, Bake World Map, MeadowBake, Skylight.
- Less grass and more ferns under trees, no plants on loose stones, thin blades near the lens, narrower gravel bars, darker lakes, brighter shade, contrast 38 -> 31.
- Physics check ignores pebbles under the walker's own feet (they are meant to roll).
- Backup: C:/Users/schum/Lamario_URP_Backup_2026-12-23_before_old_forest (NEW_FILES.txt lists added files).
