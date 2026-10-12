from __future__ import annotations

import shutil
import subprocess
import sys
from pathlib import Path


BLENDER_EXE = Path(
    "/Applications/Blender.app/Contents/MacOS/Blender" if sys.platform == "darwin"
    else r"C:\Program Files\Blender Foundation\Blender 5.2\blender.exe"
)

SCRIPT_DIR = Path(__file__).resolve().parent
INPUT_DIR = SCRIPT_DIR / "input"
OUTPUT_DIR = SCRIPT_DIR / "output"

# DVO_PoseAnim loads animations through Resources, e.g. AnimObjAssetPath "Mocap/captury/<name>"
COPY_OUTPUT_DIR = SCRIPT_DIR.parent.parent.parent / 'Assets/Resources/Mocap/captury/'


def find_input_fbx(folder: Path) -> Path:
    fbx_files = sorted(
        path
        for path in folder.iterdir()
        if path.is_file() and path.suffix.lower() == ".fbx"
    )

    if not fbx_files:
        raise FileNotFoundError(f"No FBX found directly inside: {folder}")

    if len(fbx_files) > 1:
        raise RuntimeError(
            f"Expected one FBX inside {folder}, but found {len(fbx_files)}: "
            + ", ".join(path.name for path in fbx_files)
        )

    return fbx_files[0]


def read_segments(folder: Path) -> list[tuple[str, str, str]]:
    """input/<name>/segments.txt: "<clip-name> <start-s> <end-s>" per line, '#' comments (see suggest_segments.py)"""
    path = folder / "segments.txt"
    if not path.is_file():
        return []
    segments = []
    for line in path.read_text().splitlines():
        line = line.split("#", 1)[0].strip()
        if line:
            name, start, end = line.split()
            segments.append((name, start, end))
    return segments


def export(folder_name: str, segments: list[tuple[str, str, str]], skip_existing: bool = False) -> None:
    input_folder = INPUT_DIR / folder_name

    if not BLENDER_EXE.is_file():
        raise FileNotFoundError(f"Blender executable not found: {BLENDER_EXE}")

    if not input_folder.is_dir():
        raise NotADirectoryError(f"Input folder not found: {input_folder}")

    bpy_script = SCRIPT_DIR / "export_armature_bpy.py"

    if not bpy_script.is_file():
        raise FileNotFoundError(f"Blender script not found: {bpy_script}")

    input_fbx = find_input_fbx(input_folder)

    OUTPUT_DIR.mkdir(parents=True, exist_ok=True)
    COPY_OUTPUT_DIR.mkdir(parents=True, exist_ok=True)

    jobs = [(f"{folder_name}_{name}", [start, end]) for name, start, end in segments] or [(folder_name, [])]

    for clip_name, trim in jobs:
        output_fbx = OUTPUT_DIR / f"{clip_name}.fbx"
        copied_fbx = COPY_OUTPUT_DIR / output_fbx.name

        if skip_existing and copied_fbx.is_file():
            print(f"Exists, skipped: {copied_fbx.name}")
            continue

        command = [
            str(BLENDER_EXE),
            "--background",
            "--factory-startup",
            "--python",
            str(bpy_script),
            "--",
            str(input_fbx),
            str(output_fbx),
            *trim,
        ]

        print(f"Input:  {input_fbx}")
        print(f"Output: {output_fbx}" + (f" ({trim[0]}-{trim[1]} s)" if trim else ""))

        subprocess.run(command, check=True)

        if not output_fbx.is_file():
            raise RuntimeError(f"Expected output was not created: {output_fbx}")

        shutil.copy2(output_fbx, copied_fbx)

        print(f"Copied: {copied_fbx}")


def main() -> None:
    usage = (
        "Usage: py export_armature.py <input-folder-name> [<clip-name> <start-s> <end-s>]...\n"
        "       py export_armature.py --all\n"
        "Without segments on the command line, input/<name>/segments.txt is used if present,\n"
        "otherwise the whole recording is exported. --all exports every input folder that has a\n"
        "segments.txt, skipping clips already in Assets/Resources/Mocap/captury."
    )
    if len(sys.argv) < 2:
        raise SystemExit(usage)

    if sys.argv[1] == "--all":
        for folder in sorted(p for p in INPUT_DIR.iterdir() if p.is_dir()):
            segments = read_segments(folder)
            if not segments:
                print(f"{folder.name}: no segments.txt, skipped (run suggest_segments.py first)")
                continue
            print(f"== {folder.name}")
            export(folder.name, segments, skip_existing=True)
        return

    # optional segments: <clip-name> <start seconds> <end seconds>, each exported as <folder>_<clip-name>.fbx
    if (len(sys.argv) - 2) % 3 != 0:
        raise SystemExit(usage)

    folder_name = sys.argv[1]
    segments = [tuple(sys.argv[i:i + 3]) for i in range(2, len(sys.argv), 3)]
    export(folder_name, segments or read_segments(INPUT_DIR / folder_name))


if __name__ == "__main__":
    main()