"""Pack only the files required for this source handoff. Never includes local signing settings."""
from hashlib import sha256
from pathlib import Path
import sys
import zipfile

root = Path(__file__).resolve().parents[1]
destination = Path(sys.argv[1]) if len(sys.argv) > 1 else root / ".build/NHshelf-iOS27-源码.zip"
destination.parent.mkdir(exist_ok=True, parents=True)
relative = [
    ".gitignore", "README.md", "README.en.md", "AGENTS.md",
    "Config/Info.plist", "Config/ExportOptions.plist", "Config/Shared.xcconfig",
    "NHShelf.xcodeproj/project.pbxproj",
    "NHShelf.xcodeproj/xcshareddata/xcschemes/NHShelf.xcscheme",
]
for directory, patterns in [
    ("NHShelf", ("*.swift", "*.png", "Contents.json", "PrivacyInfo.xcprivacy")),
    ("Tests", ("*.swift",)),
    ("UITests", ("*.swift",)),
    ("Scripts", ("*.py", "*.sh", "*.swift")),
    ("Docs", ("*.md", "*.png")),
]:
    for pattern in patterns:
        for item in (root / directory).rglob(pattern):
            path = item.relative_to(root)
            if any(p.startswith(".") or p in {"xcuserdata", "DerivedData"} for p in path.parts):
                continue
            relative.append(str(path))
files = {f"NHShelf-iOS/{p}": root / p for p in sorted(relative)}
for path in files.values():
    if not path.is_file() or path.is_symlink() or not path.resolve().is_relative_to(root):
        raise ValueError(path)
with zipfile.ZipFile(destination, "x", compression=zipfile.ZIP_DEFLATED, compresslevel=6) as archive:
    for name, path in files.items():
        archive.write(path, name)
with zipfile.ZipFile(destination) as archive:
    assert archive.testzip() is None and set(archive.namelist()) == set(files)
    for entry in archive.infolist():
        assert archive.read(entry) == files[entry.filename].read_bytes()
        if entry.filename.endswith(".sh"):
            assert (entry.external_attr >> 16) & 0o111
print(f"{destination} · {len(files)} files · {destination.stat().st_size:,} bytes")
print("SHA-256", sha256(destination.read_bytes()).hexdigest())
