"""
Per-frame binary masks of one labelled object (default: the main human) from a run's data.mkv.

data.mkv stores an object index per pixel in its G channel (indices into Assets/.Output/allids.json, 0 = background),
one frame per 1/frameCapFPS seconds of simulation time, aligned with color.mp4. This writes, next to data.mkv,
  mask_<label>.npz   masks: bool [frames, height, width], times_ns: int64 [frames] simulation time of each frame
and with --png also mask_<label>/00000.png ... (white = object).

Usage: python export_masks.py <permutation-glob> [--label SMPLX-mesh-neutral] [--png]
       e.g. python export_masks.py 0_8_5_0_0      python export_masks.py "0_1_*" --png
"""

import argparse
import json
import subprocess
from pathlib import Path

import numpy as np

OUTPUT = Path(__file__).resolve().parents[2] / "Assets" / ".Output"


def object_ids(run: Path, label: str) -> set[str]:
    bboxes = json.loads((run / "bboxes.json").read_text())
    return {str(b["id"]) for frame in bboxes for b in frame["bboxes"] if b["label"] == label}


def export(run: Path, label: str, png: bool) -> None:
    meta = json.loads((run / "meta.json").read_text())
    width, height = meta["config"]["resolution"]["x"], meta["config"]["resolution"]["y"]
    fps = meta["config"]["frameCapFPS"]

    remap = json.loads((OUTPUT / meta["config"]["idRemapFile"]).read_text())
    ids = object_ids(run, label)
    indices = [remap.index(i) for i in ids if i in remap]
    if not indices:
        print(f"{run}: no object labelled {label!r}")
        return

    raw = subprocess.run(["ffmpeg", "-v", "error", "-i", str(run / "data.mkv"), "-f", "rawvideo", "-pix_fmt", "rgba64le", "-"],
                         capture_output=True, check=True).stdout
    frames = np.frombuffer(raw, dtype="<u2").reshape(-1, height, width, 4)
    masks = np.isin(frames[..., 1], indices)
    times = (np.arange(len(masks)) * 1e9 / fps).astype(np.int64)

    name = label.replace(" ", "_")
    np.savez_compressed(run / f"mask_{name}.npz", masks=masks, times_ns=times)
    if png:
        folder = run / f"mask_{name}"
        folder.mkdir(exist_ok=True)
        import cv2
        for i, m in enumerate(masks):
            cv2.imwrite(str(folder / f"{i:05d}.png"), m.astype(np.uint8) * 255)
    print(f"{run}: {len(masks)} masks of {label!r}, {masks.mean() * 100:.1f}% of pixels on average -> mask_{name}.npz")


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("runs", nargs="+", help="permutation folder name(s) or globs under Assets/.Output/Permutations")
    parser.add_argument("--label", default="SMPLX-mesh-neutral")
    parser.add_argument("--png", action="store_true", help="also write one PNG per frame")
    args = parser.parse_args()

    runs = sorted({r for pattern in args.runs for r in (OUTPUT / "Permutations").glob(f"{pattern}/*") if (r / "data.mkv").exists()})
    if not runs:
        print("no matching runs")
    for run in runs:
        export(run, args.label, args.png)


if __name__ == "__main__":
    main()
