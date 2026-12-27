"""Validate a real build-5 snapshot using private synthetic data and the unchanged archive."""
import argparse
from hashlib import sha256
import os
from pathlib import Path
import subprocess
import tempfile
import zipfile

ROOT = Path(__file__).resolve().parents[1]
BASELINE = ROOT.parent/"Builds/1.4.0-5/NHshelf-iOS27-源码.zip"
BASE_DIGEST = "127bab6ee209bae56b3fa35c6de092be6f74aee4e5f89b2b91d7b764687cb2be"


def unpack(archive, directory):
    if sha256(archive.read_bytes()).hexdigest() != BASE_DIGEST:
        raise ValueError("需要原始 1.4.0 (5) 源码包")
    with zipfile.ZipFile(archive) as build5:
        if build5.testzip() is not None:
            raise ValueError("1.4.0 源码包损坏")
        build5.extractall(directory)
    print("PASS  1.4.0 (5) 源码 SHA-256", BASE_DIGEST, flush=True)
    return directory / "NHShelf-iOS"


def verify_library(old, temp):
    cache = ROOT / ".build/modules"
    cache.mkdir(parents=True, exist_ok=True)
    swift = ["xcrun", "--sdk", "macosx", "swiftc", "-swift-version", "6", "-parse-as-library",
             "-module-cache-path", str(cache), "-strict-concurrency=complete", "-module-name", "NHShelf",
             "-DDEBUG", "-Onone", "-whole-module-optimization"]
    fixture = ROOT / "Scripts/UpgradeFixture.swift"
    data = temp/"data"
    data.mkdir()
    key = os.urandom(32)
    for directory, name, flags in [(old,"write14",["-DLEGACY_14"]), (ROOT,"open15",[])]:
        target = temp/name
        sources = sorted(str(p) for p in (directory/"NHShelf").rglob("*.swift"))
        if len(sources) < 40:
            raise ValueError("缺少应用源文件")
        subprocess.run([*swift, *flags, *sources, str(fixture), "-o", str(target)],cwd=directory,check=True)
        # Keep any off-main-thread staging cleanup inside this one experiment,
        # even if the process exits while its final utility job is pending.
        subprocess.run([str(target), str(data)], cwd=directory, check=True, input=key,
                       env=dict(os.environ, TMPDIR=str(temp)))


def main():
    p = argparse.ArgumentParser()
    p.add_argument("--baseline", type=Path, default=BASELINE)
    args = p.parse_args()
    os.environ.pop("SDKROOT", None)
    with tempfile.TemporaryDirectory(prefix="nhshelf-build5-") as work:
        temp = Path(work)
        old = unpack(args.baseline, temp)
        verify_library(old, temp)


if __name__ == "__main__":
    main()
