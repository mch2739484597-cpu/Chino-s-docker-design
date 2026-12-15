"""Export the public build inputs. Run from any directory with Python 3."""
from pathlib import Path
from zipfile import ZipFile, ZIP_DEFLATED
import sys
import re
import json
import hashlib
from tempfile import NamedTemporaryFile

root = Path(__file__).resolve().parents[1]
work = root / "work"
out = root / "outputs"
version = re.search(r"^AppVersion=(.+)$", (work / "LumaDock.iss").read_text(encoding="utf-8-sig"), re.M)[1].strip()
target = out / f"Chino Docker design-{version}-GitHub-source.zip"
descriptor = json.loads((root / "updates/release.json").read_text(encoding="utf-8"))
windows = out / f"Chino Docker design-{version}-Windows.zip"
binary_version = re.search(r"^VersionInfoVersion=(.+)$", (work / "LumaDock.iss").read_text(encoding="utf-8-sig"), re.M)[1].strip()
tag_version = version if binary_version == version + ".0" else binary_version
beta = "--beta" in sys.argv[1:]
if beta:
    beta_version = re.search(r"^VersionInfoProductTextVersion=(.+)$", (work / "LumaDock.iss").read_text(encoding="utf-8-sig"), re.M)[1].strip()
    base_version = version.split("-beta", 1)[0]
    if (version not in (base_version, beta_version) or
            not re.fullmatch(re.escape(base_version) + r"-beta(?:[.]\d+)?",beta_version)):
        raise ValueError("Expected a matching beta version")
    out = out / f"v{beta_version}"
    out.mkdir(parents=True, exist_ok=True)
    target = out / f"Chino Docker design-{beta_version}-source.zip"
if not beta and (not windows.is_file() or descriptor["tag_name"] != f"v{tag_version}" or descriptor["draft"] or descriptor["prerelease"]):
    raise ValueError("Build the matching Windows ZIP with work/package-release.ps1 first")
if not beta:
    asset, = descriptor["assets"]
    if (asset["name"] != windows.name.replace(" ", ".") or asset["size"] != windows.stat().st_size or
            asset["digest"] != "sha256:" + hashlib.sha256(windows.read_bytes()).hexdigest()):
        raise ValueError("The tagged update manifest and Windows ZIP do not match")
patterns = [
    ".gitignore", "LICENSE", "README.md", "Release-notes.md", "docs/使用说明.md", "docs/网易云音乐联动说明.md", "docs/多屏使用说明.md", "THIRD-PARTY-NOTICES.md", "licenses/*", "updates/release.json",
    "work/*.cs", "work/*.cpp", "work/*.hlsl", "work/*.xaml", "work/Desktop.manifest",
    "work/BrandMarks.xml", "work/Chino Docker design.ico", "work/LumaDock.iss", "work/ChinoMusicSetup.iss",
    "work/build-webchat.ps1", "work/IslandChatPage.js", "work/tests/IslandChatPageTests.js", "work/build.ps1", "work/build-genie.ps1", "work/package-release.ps1", "work/package-source.py",
    "work/weather/cities.gz", "work/weather/*.py", "work/weather/*.md",
    "work/helper/*.cs", "work/helper/ShortcutBlank.ico", "work/tour/tour*.png",
    "work/tests/*.cs", "work/tests/*.ps1", "work/gesture-check.txt",
    "outputs/Chino Docker design 使用说明.html", "outputs/Chino Docker design 功能导览.html",
]
files = set()
for pattern in patterns:
    found = [p for p in root.glob(pattern) if p.is_file()]
    if not found:
        raise FileNotFoundError(pattern)
    files.update(found)
with NamedTemporaryFile(dir=out, delete=False, suffix=".tmp") as tmp:
    staged = Path(tmp.name)
try:
    with ZipFile(staged, "w", ZIP_DEFLATED, compresslevel=8) as archive:
        for path in sorted(files):
            archive.write(path, path.relative_to(root).as_posix())
    with ZipFile(staged) as archive:
        assert archive.testzip() is None and len(archive.namelist()) == len(files)
    staged.replace(target)
finally:
    staged.unlink(missing_ok=True)
print(f"{len(files)} source files: {target.name}")
