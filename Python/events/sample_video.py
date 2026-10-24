"""
Side-by-side review video of a run: RGB | events | segmentation, frame-synchronised at the frame capture rate.
  events:        ON (brighter) red, OFF (darker) blue, accumulated per video frame, on black
  segmentation:  RGB dimmed, main human green, every other labelled object magenta

Usage: python sample_video.py <permutation-glob> [...] [--out <folder>] [--label SMPLX-mesh-neutral] [--width 640]
       writes <folder>/<permutation>_<camera>.mp4 (default folder: Assets/.Output/Samples)
"""

import argparse
import json
import subprocess
from pathlib import Path

import numpy as np

OUTPUT = Path(__file__).resolve().parents[2] / "Assets" / ".Output"


def decode(video: Path, pix_fmt: str, channels: int, dtype, width: int, height: int):
    proc = subprocess.Popen(["ffmpeg", "-v", "error", "-i", str(video), "-f", "rawvideo", "-pix_fmt", pix_fmt, "-"],
                            stdout=subprocess.PIPE)
    size = width * height * channels * np.dtype(dtype).itemsize
    while True:
        buf = proc.stdout.read(size)
        if len(buf) < size:
            break
        yield np.frombuffer(buf, dtype=dtype).reshape(height, width, channels)


def make(run: Path, out: Path, label: str, panel_width: int) -> Path:
    meta = json.loads((run / "meta.json").read_text())
    width, height = meta["config"]["resolution"]["x"], meta["config"]["resolution"]["y"]
    fps = meta["config"]["frameCapFPS"]

    remap = json.loads((OUTPUT / meta["config"]["idRemapFile"]).read_text())
    bboxes = json.loads((run / "bboxes.json").read_text())
    main_ids = {remap.index(str(b["id"])) for f in bboxes for b in f["bboxes"]
                if b["label"] == label and str(b["id"]) in remap}

    events = np.load(run / "events.npz")["arr_0"]
    frame_of = (events["t"].astype(np.float64) * fps / 1e9).astype(np.int64)
    order = np.argsort(frame_of, kind="stable")
    frame_of, events = frame_of[order], events[order]
    bounds = np.searchsorted(frame_of, np.arange(frame_of.max() + 2))

    panel_height = round(height * panel_width / width / 2) * 2
    out.mkdir(parents=True, exist_ok=True)
    target = out / f"{run.parent.name}_{run.name.replace(' ', '_')}.mp4"
    writer = subprocess.Popen([
        "ffmpeg", "-v", "error", "-y", "-f", "rawvideo", "-pix_fmt", "rgb24", "-s", f"{width * 3}x{height}", "-r", str(fps),
        "-i", "-", "-vf", f"scale={panel_width * 3}:{panel_height}", "-c:v", "libx264", "-crf", "20", "-pix_fmt", "yuv420p",
        str(target)], stdin=subprocess.PIPE)

    colors = decode(run / "color.mp4", "rgb24", 3, np.uint8, width, height)
    data = decode(run / "data.mkv", "rgba64le", 4, "<u2", width, height)
    for i, (rgb, ids) in enumerate(zip(colors, data)):
        ev = np.zeros((height, width, 3), np.uint8)
        if i + 1 < len(bounds):
            e = events[bounds[i]:bounds[i + 1]]
            rows, cols = height - 1 - e["y"].astype(np.int64), e["x"].astype(np.int64)  # event y counts from the bottom
            ev[rows[e["p"]], cols[e["p"]], 0] = 255
            ev[rows[~e["p"]], cols[~e["p"]], 2] = 255

        seg = (rgb * 0.45).astype(np.uint8)
        obj = ids[..., 1]
        main = np.isin(obj, list(main_ids))
        other = (obj > 0) & ~main
        seg[main] = (0.4 * seg[main] + [0, 153, 0]).astype(np.uint8)
        seg[other] = (0.4 * seg[other] + [153, 0, 153]).astype(np.uint8)

        writer.stdin.write(np.concatenate([rgb, ev, seg], axis=1).tobytes())
    writer.stdin.close()
    writer.wait()
    return target


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("runs", nargs="+")
    parser.add_argument("--out", type=Path, default=OUTPUT / "Samples")
    parser.add_argument("--label", default="SMPLX-mesh-neutral")
    parser.add_argument("--width", type=int, default=640, help="width of each of the three panels")
    args = parser.parse_args()
    runs = sorted({r for p in args.runs for r in (OUTPUT / "Permutations").glob(f"{p}/*") if (r / "data.mkv").exists()})
    for run in runs:
        print(make(run, args.out, args.label, args.width))


if __name__ == "__main__":
    main()
