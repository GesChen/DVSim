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
- [ ] Step 2 – walkers in the studio
- [ ] Step 3 – make apartment 0 usable
- [ ] Step 4 – TV in apartment 0
- [ ] Step 5 – city cars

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

## Asset sources

- Unity built-ins (Sphere, Cube, Quad, ...) for simple shapes.
- Already in the project: SMPL-X bodies (`Assets/Assets/humans`), SMPLitex skins
  (`Resources/SMPLitex_occlude`), CMU mocap walk cycles (`Resources/Occluders`),
  Poly Haven / ambientCG textures (`Assets/Materials`).
- External, check licenses before adding (output data may be redistributed):
  Poly Haven, ambientCG, Kenney, Quaternius (CC0); Sketchfab, Unity Asset Store
  (per-asset licenses); Mixamo (rigged characters/animations, Adobe terms).
