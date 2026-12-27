# Photoreal round 1 (branch `photoreal-round1`, 27 Dec 2026)

## How to try it
1. Close Unity. In the project folder: `git fetch` then `git checkout photoreal-round1`.
2. Open the project. Unity reimports 124 textures at 4K (a few minutes) and applies the new camera
   settings by itself once (Console: "LAMARIO: photoreal camera applied").
3. Press Play, or run **Tools > Lamario > Capture 6 Random Spots** (stop Play first). Six random places are
   photographed to `Captures/Random_<time>`, and the folder opens.

## What changed and why
See `AI_TEAM/CHANGE_LOG.md`, entry of 2026-12-27. In short: shade is no longer lit almost as brightly as
sunlight, the white mist between trees is thinner, the picture uses a film-like curve (ACES) with no grading
on top, grass and ferns now appear in the depth pass so contact shade forms under them, crowns have darker
hearts and varied colour, the dark collars at trunk feet are gone, and close-up textures load at full size.

## If something looks wrong
- Too dark in the forest: raise `shadeExposure`/`openExposure` on the `LamarioWorldData` object, or set
  `RenderSettings.ambientIntensity` in `LamarioSky.cs` back toward 1.6.
- Pink objects: a shader failed to compile. The Console names it.
- Slower: grass and ferns are now drawn once more for the depth pass. On a 5080 this should cost a few
  milliseconds; set the meadow's `Depth*` passes off by deleting them in `Meadow.shader` if it is too much.
- To go back completely: `git checkout hdrp-photoreal-overhaul`.
