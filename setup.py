import sys
import subprocess
from pathlib import Path
import shutil
import tarfile
import tempfile
from importlib.metadata import PackageNotFoundError, distribution
from packaging.requirements import Requirement

# weak check, just if it exists, not specific versioning
def requirements_satisfied(requirements_file: str) -> bool:
    with open(requirements_file, encoding="utf-8") as f:
        for line in f:
            line = line.strip()

            if not line or line.startswith("#"):
                continue

            try:
                distribution(Requirement(line).name)
            except PackageNotFoundError:
                return False

    return True


def main():
    # check py ver
    # print('checking py ver')
    pyver = sys.version_info
    pyverstr = f'{pyver.major}.{pyver.minor}.{pyver.micro}'
    if pyverstr != '3.13.0':
        print(f'py {pyverstr} detected. if something isn\'t working, try installing 3.13.0')
    else: print(f'using correct py ver {pyverstr}')

    # check ffmpeg
    # print('checking ffmpeg')
    try:
        subprocess.run(
            ["ffmpeg", "-version"],
            stdout=subprocess.DEVNULL,
            stderr=subprocess.DEVNULL,
            check=True,
        )
        print("ffmpeg is installed")
    except FileNotFoundError:
        print("ffmpeg is not installed or not on PATH. either install ffmpeg or add it to PATH.")
        return

    # check blender exists
    if sys.platform == 'darwin':
        typical_blender_install = Path('/Applications/Blender.app')
        blender_target = typical_blender_install / 'Contents/MacOS/Blender'
    elif sys.platform.startswith('linux'):
        found = shutil.which('blender')
        typical_blender_install = Path(found).parent if found else Path('/usr/bin')
        blender_target = Path(found) if found else typical_blender_install / 'blender'
    else:
        typical_blender_install = Path(r"C:\Program Files\Blender Foundation")
        blender_target = typical_blender_install / "Blender 5.2/blender.exe"

    if not typical_blender_install.exists() or not blender_target.exists():
        print('blender is not installed, or it is installed not at the typical system-wide location')
        print(f'some backend utility scripts rely on it being installed at {typical_blender_install}')
        print('either reinstall it there, or you may need to modify some source files')
    else:
        try:
            out = subprocess.run([str(blender_target), '--version'], capture_output=True, text=True).stdout
            blender_ver = out.splitlines()[0] if out else 'unknown version'
        except OSError:
            blender_ver = 'unknown version'
        if '5.2' not in blender_ver:
            print(f'blender is installed ({blender_ver}), but the version used internally (5.2) is not.')
            print('either install 5.2, or you may need to modify some source files')
        else: print(f'{blender_ver} installed')

    # check unity exists
    # print('checking unity')
    target_unity_version = '2022.3.62f2'
    if sys.platform == 'darwin':
        typical_unity_install = Path('/Applications/Unity')
    elif sys.platform.startswith('linux'):
        typical_unity_install = Path.home() / 'Unity'
    else:
        typical_unity_install = Path(r'C:\Program Files\Unity')
    if not typical_unity_install.exists():
        print(f'DVSim requires Unity to be installed. please install version {target_unity_version}')
        return
    else: print('unity is installed')

    # check unity ver
    typical_editor_install = typical_unity_install / 'Hub' / 'Editor' / target_unity_version

    # standalone (non-hub) install on macos: /Applications/Unity/Unity.app
    standalone_plist = typical_unity_install / 'Unity.app' / 'Contents' / 'Info.plist'
    if not typical_editor_install.exists() and standalone_plist.exists():
        import plistlib
        with open(standalone_plist, 'rb') as f:
            if plistlib.load(f).get('CFBundleVersion') == target_unity_version:
                typical_editor_install = standalone_plist.parent.parent

    if not typical_editor_install.exists():
        print(f'unity version {target_unity_version} not present. DVSim was made for specifically this version, but it might work with others. if something breaks, install and switch to {target_unity_version}')
    else: print(f'using correct unity editor version {target_unity_version}')

    # install requirements
    # print('checking pip')
    alreadysatisfied = requirements_satisfied('requirements.txt')
    if not alreadysatisfied:
        print('installing requirements..')
        subprocess.check_call([sys.executable, "-m", "pip", "install", '-r', 'requirements.txt'])
    else: print('pip requirements already satisfied')

    print('you should be good to go')

if __name__ == '__main__':
    main()