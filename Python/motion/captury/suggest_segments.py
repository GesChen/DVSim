"""
Suggest gesture segments for raw Captury recordings in input/<name>/.

For each recording, Blender reads the hand and spine motion; a hand counts as active while it is raised
above its resting height or moving quickly relative to the body. Runs of the same active hand(s)
become segments, written to input/<name>/segments.txt (segments.suggested.txt if segments.txt already
exists, so edits are never overwritten). Also writes input/<name>/contact_sheet.png from a camera
video to check the times against.

segments.txt: one clip per line, "<clip-name> <start-seconds> <end-seconds>", '#' comments.
export_armature.py exports each line as Assets/Resources/Mocap/captury/<name>_<clip-name>.fbx.

Usage: python suggest_segments.py <name> [<name> ...]
       python suggest_segments.py --all      (every input folder without a segments.txt)
"""

from __future__ import annotations

import math
import subprocess
import sys
from pathlib import Path

import numpy as np

from export_armature import BLENDER_EXE, INPUT_DIR, find_input_fbx

RAISED = 0.25            # m above the hand's resting height (relative to the spine)
FAST = 0.6               # m/s hand speed relative to the spine
MIN_SEGMENT = 0.8        # s
MAX_GAP = 0.3            # s, gaps of the same label shorter than this are bridged
EDGE = 0.1               # s, segments this close to the recording's start/end may be cut off

DUMP_SCRIPT = r"""
import bpy, sys
path = sys.argv[sys.argv.index("--") + 1]
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=path)
arm = next(o for o in bpy.data.objects if o.type == "ARMATURE")
def bone(suffix):
    return next(b for b in arm.pose.bones if b.name.split(":")[-1].lower() == suffix)
hl, hr, spine = bone("hand_l"), bone("hand_r"), bone("spine")
scene = bpy.context.scene
f0, f1 = (int(v) for v in arm.animation_data.action.frame_range)
print("FPS", scene.render.fps / scene.render.fps_base)
for f in range(f0, f1 + 1):
    scene.frame_set(f)
    vals = [f - f0]
    for b in (hl, hr, spine):
        p = arm.matrix_world @ b.head
        vals += [p.x, p.y, p.z]
    print("F", *("%.5f" % v for v in vals))
"""


def dump_motion(fbx: Path) -> tuple[float, np.ndarray]:
    result = subprocess.run(
        [str(BLENDER_EXE), "--background", "--factory-startup", "--python-expr", DUMP_SCRIPT, "--", str(fbx)],
        capture_output=True, text=True, check=True,
    )
    lines = result.stdout.splitlines()
    fps = float(next(l.split()[1] for l in lines if l.startswith("FPS ")))
    data = np.array([[float(v) for v in l.split()[1:]] for l in lines if l.startswith("F ")])
    return fps, data


def smooth(x: np.ndarray, n: int) -> np.ndarray:
    return np.convolve(x, np.ones(n) / n, mode="same") if n > 1 else x


def active_hand(height: np.ndarray, speed: np.ndarray) -> np.ndarray:
    rest = np.percentile(height, 10)
    return (height > rest + RAISED) | (speed > FAST)


def runs(labels: list[str | None]) -> list[tuple[str, int, int]]:
    out = []
    start = 0
    for i in range(1, len(labels) + 1):
        if i == len(labels) or labels[i] != labels[start]:
            if labels[start] is not None:
                out.append((labels[start], start, i))
            start = i
    return out


def find_segments(fps: float, data: np.ndarray) -> list[tuple[str, float, float, bool]]:
    lh, rh, spine = data[:, 1:4], data[:, 4:7], data[:, 7:10]
    window = max(1, round(0.2 * fps))

    def hand(h):
        rel = h - spine
        speed = np.r_[0, np.linalg.norm(np.diff(rel, axis=0), axis=1)] * fps
        return active_hand(smooth(rel[:, 2], window), smooth(speed, window))

    left, right = hand(lh), hand(rh)
    labels = ["both" if l and r else "left" if l else "right" if r else None for l, r in zip(left, right)]

    # bridge short gaps / flickers, then drop short runs
    segments = runs(labels)
    merged: list[list] = []
    for label, a, b in segments:
        if merged and merged[-1][0] == label and (a - merged[-1][2]) / fps <= MAX_GAP:
            merged[-1][2] = b
        else:
            merged.append([label, a, b])

    duration = len(data) / fps
    result = []
    counts: dict[str, int] = {}
    for label, a, b in merged:
        t0, t1 = a / fps, b / fps
        if t1 - t0 < MIN_SEGMENT:
            continue
        counts[label] = counts.get(label, 0) + 1
        cut_off = t0 < EDGE or t1 > duration - EDGE
        result.append((f"{label}{counts[label]}", round(t0, 2), round(t1, 2), cut_off))
    return result


def timeline(fps: float, data: np.ndarray) -> str:
    lh, rh, spine = data[:, 1:4], data[:, 4:7], data[:, 7:10]
    step = max(1, round(0.25 * fps))
    rows = ["  time   left hand  right hand   (height above spine)"]
    for i in range(0, len(data), step):
        l, r = lh[i, 2] - spine[i, 2], rh[i, 2] - spine[i, 2]
        rows.append(f"{i / fps:6.2f}s  {l:+6.2f} m   {r:+6.2f} m   L{'#' * int(max(0, l + 0.6) * 20):<30} R{'#' * int(max(0, r + 0.6) * 20)}")
    return "\n".join(rows)


def contact_sheet(folder: Path, duration: float) -> Path | None:
    videos = sorted(folder.glob("stream*.avi"))
    if not videos:
        return None
    fps = min(2.0, 40.0 / max(duration, 1e-3))
    columns = 5
    rows = math.ceil(duration * fps / columns)
    out = folder / "contact_sheet.png"
    subprocess.run([
        "ffmpeg", "-v", "error", "-y", "-i", str(videos[0]), "-vf",
        f"fps={fps},scale=240:-1,drawtext=text='%{{pts\\:hms}}':x=5:y=5:fontsize=18:fontcolor=yellow:box=1:boxcolor=black@0.6,"
        f"tile={columns}x{rows}", "-frames:v", "1", str(out),
    ], check=False)
    return out if out.exists() else None


def process(name: str) -> None:
    folder = INPUT_DIR / name
    fps, data = dump_motion(find_input_fbx(folder))
    duration = len(data) / fps
    segments = find_segments(fps, data)

    print(f"\n== {name}: {duration:.1f} s at {fps:g} fps")
    print(timeline(fps, data))

    lines = [
        f"# suggested segments for {name} ({duration:.1f} s); check them against contact_sheet.png,",
        "# rename clips (e.g. right1 -> wave_right), adjust times, delete lines you don't want.",
        "# <clip-name> <start-seconds> <end-seconds>",
    ]
    for clip, t0, t1, cut_off in segments:
        line = f"{clip} {t0} {t1}"
        lines.append(f"# {line}   (touches the start/end of the recording, may be cut off)" if cut_off else line)
    text = "\n".join(lines) + "\n"

    target = folder / "segments.txt"
    if target.exists():
        target = folder / "segments.suggested.txt"
    target.write_text(text)
    print(text)
    print(f"written: {target}")

    sheet = contact_sheet(folder, duration)
    if sheet:
        print(f"contact sheet: {sheet}")


def main() -> None:
    if len(sys.argv) < 2:
        raise SystemExit(__doc__)
    if sys.argv[1] == "--all":
        names = [p.name for p in sorted(INPUT_DIR.iterdir()) if p.is_dir() and not (p / "segments.txt").exists()]
        if not names:
            print("every input folder already has a segments.txt")
    else:
        names = sys.argv[1:]
    for name in names:
        process(name)


if __name__ == "__main__":
    main()
