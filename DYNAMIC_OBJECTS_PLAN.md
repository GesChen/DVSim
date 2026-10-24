# Plan: dynamic objects for DVSim scenes

Goal: make the human scenes more complex by adding moving objects (balls, walking
people, TVs playing video, cars) that show up in the event stream, segmentation IDs
and bounding boxes.

Terminology: "scene" = an environment inside `Assets/Scenes/Main.unity`
(mocap studio, apartment 0, warehouse, city, ...). Main is the only simulator scene.

## Status

- [x] macOS setup (Unity 2022.3.62f2, Blender 5.2, git-lfs, `dvsim` mamba env)
- [x] macOS fixes: output path separators, post-process launcher (+ Homebrew PATH),
      `CREATE_NEW_CONSOLE` in `postprocessoutput.py`
- [x] Mocap studio moved to the origin (studio + its lighting at `0,0,0`)
- [x] First object set: `Objects/studio object` (DVO_ObjectGroup) with `black board`,
      selected by Objects preset 0
- [x] Step 1 – balls in the studio (`rolling ball`, `bouncing ball`; verified in
      events, bboxes and the ID channel). Also fixed: IDs of objects inside sets were
      missing from `meta.json` `uniqueids`, which crashed the data.mkv worker.
      Bouncing ball uses the Asset Store basketball (mesh in `Assets/Assets/balls`,
      materials/textures in `Assets/Materials/balls/basketball`). Committed on branch
      `macos-dynamic-objects` (3ab6b9f).
- [x] Step 2 – walkers in the studio (`Objects/studio walkers`, two lanes behind the
      human). Fixed walker IDs missing from the ID image and walker bboxes 100x off;
      verified (walkers labelled in data.mkv, boxes at 5.6–12.1 m and moving).
- [x] Scene switching: `Manager → Test Permutation` (see below); verified with
      `0,5,0,0,0` writing to its own folder with walkers only.
- [x] Step 3 – apartment 0 moved to (0.48, 0, -4.9): human on open floor in the
      living/dining room, camera 2.57 m in front with a clear view (verified, real
      depth everywhere). Found with `Assets/Editor/FloorMapExport.cs`
      (menu DVSim → Export Floor Map Of Selection → `Logs/floormap_<name>.txt`).
      Clearance around the human is only ~1.0 m to the left; open floor ~3 m to the right.
- [x] Step 4 – TV in apartment 0 (`Objects/apartment 0 dynamics`: tv stand, tv, tv screen
      with `DVO_VideoScreen` playing `Resources/Videos/testpattern`; preset 6). Verified:
      ~261 events/pixel on the screen, screen has its own ID (Lit + emission, not Unlit).
- [x] Grass (6) and parking lot (7) work with the studio presets 0/4/5 (open ground,
      day lighting with sun shadows). Fixed: DVObjects nested in environments (grass
      plane, city library cars) are now registered in `uniqueids` too.
- [x] Step 5 – city: human already on open sidewalk at the origin, no move; preset 3
      (existing pedestrians + cars) verified, all labelled. City geometry carries the
      environment's own ID (198061758) instead of 0.
- [x] Warehouse moved to (-10.21, 0, -6.28) with `warehouse lighting` (same values);
      frl apartment3 moved to (3.48, 1.49, 3.27). Both verified (real depth everywhere).
- [ ] Per-scene walkers for warehouse / frl apartment3 / apartment 0 (studio lanes
      hit racks / walls there); balls (preset 4) fit all three.
- [x] Batch runner (see "Batch runs"); verified with 3- and 2-line batches.
      Permutations have 6 numbers since CameraMotion was added; older 5-number run
      folders are from before the camera tilt.
- [x] Captury pipeline on macOS with segment trimming; Haowen_001 waves added.
- [x] Captury automation (suggest_segments, export --all, Sync menu, batch ranges,
      run previews); 16 predefined clips synced as Animation 6–21. Batch resume
      ("completed" flag in meta.json) verified.
- [x] Static camera (`camera 2`) tilted 10° down: full body incl. feet in every frame
      (verified over the 32 s captury test clip, lowest mask row 675/720).
- [x] Camera motion as 6th permutation group `CameraMotion` (`DVO_CameraMotion`):
      static / orbit (random radius 2.8–4 m, height 1.2–2 m, speed, direction) / swing
      (pans 55–85° away so the human leaves the view, random holds). Handheld tremor is
      applied on top (`DVM_HandheldTremor.SetBaseRotation`). Verified: orbit swept 419°
      with the human always fully framed; swing took the human out of view ~35% of the run.
- [x] Tools: `Python/events/export_masks.py` (per-frame binary masks of the human or any
      label from data.mkv) and `Python/events/sample_video.py` (RGB | events | segmentation
      review videos).
- [x] Rolling ball uses a soccer ball (mesh `Assets/Assets/balls/soccer_ball.fbx`, URP
      materials `Assets/Materials/balls/soccer_ball/`); `DVO_Ball.diameter` scales a
      mesh to a real size at start (0.22 m), whatever the model's units.
- [x] Drone: `Objects/drone` set with `quad_drone` (`DVO_Drone`: random smooth path in a
      box above the human from the run seed, banking, spinning propellers, one id/bbox);
      presets 7 (drone) and 8 (studio balls + walkers + drone). Model/material/textures
      extracted from the Asset Store DronePack to `Assets/Assets/drones` and
      `Assets/Materials/drones` (1024 px PNG, URP Lit); the package itself is not committed.

## Steps

### Step 1 – Balls in the studio
- Fix `DVO_ObjectGroup.Init` so it also calls `Init()` on its children
  (otherwise `DVO_ConstTransform` etc. start from 0,0,0 inside a set).
- New script `DVO_Ball`: modes *roll* (straight line, spin matches distance) and
  *bounce* (parabolic hops with floor contact). Driven by `UpdateState(time)`.
- Ball mesh: Unity built-in Sphere; material from `Assets/Materials`.
- Check: ball moves, has its own ID / bbox, produces events.

### Step 2 – Walkers in the studio
- Reuse `DVO_TrafficSimulator` + `Prefabs/person.prefab` (no code).
- New paths inside the studio (Shift-click in Scene view), bake, keep paths clear
  of the main human's space around the origin.

### Step 3 – Apartment 0
- Currently at (13.2, 0, 7.7); the human at the origin is outside it.
- Move it (and its lighting) so the human stands on open floor; check furniture
  clearance against the human's motion range.

### Step 4 – TV in apartment 0
- TV object: Unity cube + quad screen (or a supplied model).
- New script `DVO_VideoScreen`: pre-extract video frames with ffmpeg (low res,
  e.g. 320x180), show frame `floor(t * fps)` from simulation time.
  Unity's VideoPlayer is not used because it runs on wall-clock time and the
  simulation does not (30 s simulated took ~50 s).

### Step 5 – City
- Check whether the human is inside the city and clear of the car paths.
- Reuse `moving cars` (+ `moving people`) which already have city paths.

## Choosing a scene: Manager → Test Permutation

`DVManager.TestPermutation` (used when `Perm Zero Test Run` is ticked) picks one index
per group, in the order of the Manager's Variables list. Empty = all zeros. The output
goes to `Assets/.Output/Permutations/<indices joined by _>/`, so different combinations
no longer overwrite each other. Out-of-range indices are refused with a Console error.

Indices are child order (or preset order for Objects): append new choices at the end
instead of reordering, or existing numbers change meaning.

| # | Group | Choices |
|---|---|---|
| 0 | Environment | 0 mocap studio · 1 Test Environment · 2 smaller mediumcity · 3 frl apartment3 · 4 apartment 0 · 5 warehouse · 6 gras · 7 parking lot |
| 1 | Objects (presets) | 0 studio balls + walkers · 1 none · 2 test objects · 3 city people + cars · 4 studio balls only · 5 studio walkers only · 6 apartment 0 TV · 7 drone · 8 studio balls + walkers + drone |
| 2 | Animation | 0 captury test · 4 Haowen_001 wave_left · 5 Haowen_001 wave_right · 6–21 predefined captury clips (clap_hands … Wave, alphabetical) (1–3 reference missing files) |
| 3 | Human Model | 0 SMPLX-mesh-neutral · 1 GenHuman |
| 4 | Weather | 0 clear · 1 rain (outdoor scenes only) |
| 5 | CameraMotion | 0 static · 1 orbit (needs ~4 m free around the human: not in apartments) · 2 swing |

All environments now contain the human at the origin. Object presets are tied to a
scene's coordinates.

Verified combinations (Environment, Objects):

| Environment | Objects presets |
|---|---|
| 0 mocap studio | 0, 1, 4, 5, 7, 8 |
| 2 city | 1, 3 |
| 3 frl apartment3 | 1, 4 |
| 4 apartment 0 | 1, 6 |
| 5 warehouse | 1, 4 |
| 6 grass | 0, 1, 4, 5, 7 |
| 7 parking lot | 0, 1, 4, 5 |

## Batch runs

`Manager → Batch Permutations`: one permutation per line (`0,1,4,0,0`), `#` for comments.
**DVSim → Batch Run → Start** validates every line first, then for each one: sets
Test Permutation, plays, waits for the sensors to hand off to post-processing, stops,
waits until post-processing removed its `postprocess.pending` markers, next line.
`Manager → Max Simulated Seconds` caps each run (0 = full animation). Stop with
**DVSim → Batch Run → Stop** (or by stopping Play). Keep Unity in front while it runs.

Resuming: **Start (skip completed runs)** skips permutations whose run reached its end
(`"completed": true` in meta.json, written by the sensor) and has all final outputs and
no `postprocess.pending`. A stopped, crashed or interrupted batch therefore resumes by
starting it again, also after restarting Unity. A run stopped early still gets
post-processed but is marked incomplete and redone. **Start (overwrite existing runs)**
redoes everything. Starting is refused while a post-process of a queued permutation is
still running.

## Adding Captury recordings

1. Copy each raw Captury folder to `Python/motion/captury/input/<name>/` (git-ignored;
   not under `Assets/`, Unity would import the ~1 GB of videos).
2. `python Python/motion/captury/suggest_segments.py --all` writes, per new recording,
   `segments.txt` (suggested gesture time ranges from hand height/speed, cut-off ends
   commented out) and `contact_sheet.png` (camera frames every 0.5 s). Check, rename
   clips, adjust times. Format: `<clip-name> <start-s> <end-s>`, `#` comments.
3. `python Python/motion/captury/export_armature.py --all` exports every listed segment
   to `Assets/Resources/Mocap/captury/<name>_<clip>.fbx` (+ `output/`), skipping existing
   ones. Single recording: `export_armature.py <name>` (uses its segments.txt, else the
   whole recording) or `export_armature.py <name> <clip> <start> <end> ...`.
4. Unity: **DVSim → Sync Captury Animations** appends an Animation entry per new clip
   (settings copied from `captury test`, skeleton checked against it), then save.
5. Batch lines accept ranges and `*`: `0,1,4-40,0,0` = every animation 4–40 in the studio.
   Invalid combinations inside a range (e.g. animations whose clip is missing) are skipped
   with a warning; an invalid plain line stops the batch before it starts.
6. `python Python/events/run_previews.py` writes `preview.png` (10 frames) next to every
   run's `color.mp4` for a quick visual check.

Compatibility (measured 2026-10-12): all 19 captury clips share the same 84-bone skeleton,
root `root`, 60 fps. Performers differ (head-feet 1.42–1.53 m) and stood up to 0.3 m off
the capture centre; auto-grounding (`useCustomOffset` off) puts the first-frame feet on
the animation's floor spot, so every clip starts at the same place.

Haowen_001: `wave_right` 0.5–3.6 s (Animation 5), `wave_left` 4.3–9.0 s (Animation 4).

## Organization

One object set per scene, all direct children of `Objects`, each with
`DVO_ObjectGroup`, selected through Objects → Variations presets:

```
Objects
├─ studio object / studio dynamics   balls + walkers
├─ apartment 0 dynamics              balls + walkers + TV
├─ warehouse dynamics                balls + walkers
└─ city traffic                      cars + walkers
```

## Rules to remember

- At Play every group (object with `DVVariable`) switches off its direct children,
  then switches on choice 0 (first child, or Objects preset 0). Lighting follows the
  selected environment's `DVO_Environment.lighting`. Deeper objects keep their
  checkbox; nothing shows if a parent is off.
- Presets point at direct children of `Objects` (the sets), not at objects inside them.
- Every rendered object needs exactly one `DVO_` component (ID, segmentation, bbox).
- Motion goes in `UpdateState(time)`, not Unity's `Update()`, so runs are reproducible.
- Verify a run: Play → Pause → greyed names in the Hierarchy are off.
- Wait for post-processing to finish (`done` at the end of
  `Assets/Scripts/postprocessoutput.log`, ~1–2 min) before pressing Play again; the
  next run overwrites the frames the previous post-process is still reading.
- Keep test runs short; raw `frames/` + `data/` captures are ~1.7 GB per simulated second.
- Commit new assets with their `.meta` files; check `git lfs status` before pushing.

The drone flies around (0, 2.6, -1) ±2.5 m, ±0.5 m height: fine in the studio,
warehouse, outdoors; too high for the apartments (ceilings ~2.5 m) unless its center /
heightRange are lowered.

## Asset sources

- Unity built-ins (Sphere, Cube, Quad, ...) for simple shapes.
- Already in the project: SMPL-X bodies (`Assets/Assets/humans`), SMPLitex skins
  (`Resources/SMPLitex_occlude`), CMU mocap walk cycles (`Resources/Occluders`),
  Poly Haven / ambientCG textures (`Assets/Materials`).
- External, check licenses before adding (output data may be redistributed):
  Poly Haven, ambientCG, Kenney, Quaternius (CC0); Sketchfab, Unity Asset Store
  (per-asset licenses); Mixamo (rigged characters/animations, Adobe terms).
