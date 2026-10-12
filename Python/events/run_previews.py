"""
Contact sheet per simulation run: 10 frames spread over each run's color.mp4, saved as preview.png next to it,
to check many runs (e.g. new animations) at a glance in Finder / Explorer.

Usage: python run_previews.py [permutation-glob ...]     e.g.  python run_previews.py "0_1_*"
       (default: every run under Assets/.Output/Permutations, skipping runs that already have a preview)
"""

import subprocess
import sys
from pathlib import Path

PERMUTATIONS = Path(__file__).resolve().parents[2] / "Assets" / ".Output" / "Permutations"
COLUMNS, ROWS = 5, 2


def duration(video: Path) -> float:
    out = subprocess.run(["ffprobe", "-v", "error", "-show_entries", "format=duration", "-of", "csv=p=0", str(video)],
                         capture_output=True, text=True).stdout.strip()
    return float(out) if out else 0.0


def preview(video: Path) -> Path:
    out = video.with_name("preview.png")
    seconds = duration(video)
    fps = COLUMNS * ROWS / max(seconds, 0.1)
    label = f"{video.parent.parent.name}  {video.parent.name}  {seconds:.1f} s"
    subprocess.run([
        "ffmpeg", "-v", "error", "-y", "-i", str(video), "-vf",
        f"fps={fps},scale=320:-1,drawtext=text='%{{pts\\:hms}}':x=5:y=5:fontsize=16:fontcolor=yellow:box=1:boxcolor=black@0.6,"
        f"tile={COLUMNS}x{ROWS},pad=iw:ih+30:0:30,drawtext=text='{label}':x=8:y=6:fontsize=18:fontcolor=white",
        "-frames:v", "1", str(out),
    ], check=True)
    return out


def main() -> None:
    patterns = sys.argv[1:] or ["*"]
    force = bool(sys.argv[1:])
    videos = sorted({v for p in patterns for v in PERMUTATIONS.glob(f"{p}/*/color.mp4")})
    if not videos:
        print(f"no runs matching {patterns} in {PERMUTATIONS}")
    for video in videos:
        if not force and video.with_name("preview.png").exists():
            continue
        print(preview(video))


if __name__ == "__main__":
    main()
