#!/usr/bin/env python3
"""Optional, isolated Manga OCR experiment. No package, model or cache in the app.
The network stage only fetches fixed, public files. Inference uses the same local
panels as ComicStudy, never a real library. CPython 3.9, macOS arm64.
"""
from argparse import ArgumentParser
from hashlib import sha256
from pathlib import Path
from tempfile import TemporaryDirectory
import os
import platform
import subprocess
import sys
import zipfile

ROOT = Path(__file__).resolve().parents[1]
MODEL = "https://huggingface.co/onnx-community/manga-ocr-base-ONNX/resolve/f9023406bb2f6b17df67bc4a327c56ecd20611f0/onnx/"
VOCAB = "https://huggingface.co/kha-white/manga-ocr-base/resolve/aa6573bd10b0d446cbf622e29c3e084914df9741/vocab.txt"
WHEEL = "https://files.pythonhosted.org/packages/"
FILES = {
    "numpy.whl": (WHEEL + "ae/8c/ab03a7c25741f9ebc92684a20125fbc9fc1b8e1e700beb9197d750fdff88/numpy-1.26.4-cp39-cp39-macosx_11_0_arm64.whl",
                  "52b8b60467cd7dd1e9ed082188b4e6bb35aa5cdd01777621a1658910745b90be"),
    "ort.whl": (WHEEL + "52/33/52f81d9a10a027e77f139bab93213702002785c41d6ca254b90d83d7c525/onnxruntime-1.19.2-cp39-cp39-macosx_11_0_universal2.whl",
                "006c8d326835c017a9e9f74c9c77ebb570a71174a1e89fe078b29a557d9c3848"),
    "vocab.txt": (VOCAB, "344fbb6b8bf18c57839e924e2c9365434697e0227fac00b88bb4899b78aa594d"),
}

PAIRS = {
    "fp32": ("31ca14d6dee6b3966144e128d0481d5a91f5083cbced81fe7a9571713fa50cd4",
             "df35f64c2400ea860c70a2d06f2a1f99892374a78c89fcf35308076557a3863f"),
    "uint8": ("cc7a42534759864c7b6937aaacc4cc91b37c9207eeae05ee359a04e6d4d222a5",
              "a73e7a9959f3412f4d0ab60c8cd0f71c29e7e29a2e52a1e184ad6f2be3b892e3"),
    "int8": ("2e7177d2b0a59f1c612b694ed70c13971bee765cc2b2bc7bc9376e4753652f27",
             "ddd1af56963093795705fa38da6ce7e6567d1658e7c7359db7e13fcd37dbf279"),
    "fp16": ("6e651ed621d29ac18e2c40c503d4e7d4a1782735bea39eb53e16b3e4bac70f49",
             "1a6a57bc3608195c4577b13ac3aadab810dce42fa22c5a3acf0570bffc013b60")
}


def prepare(directory, offline=None, variant="uint8", weights_only=False):
    files = {} if weights_only else FILES.copy()
    for role,digest in zip(("decoder","encoder"),PAIRS[variant]):
        suffix = "" if variant == "fp32" else "_" + variant
        files[role + "_" + variant + ".onnx"] = (MODEL + role + "_model" + suffix + ".onnx",digest)
    materialize(files, directory, offline)


def materialize(files, directory, offline=None):
    """Use verified local artifacts or fetch the explicitly listed public files."""
    for name, (url, digest) in files.items():
        path = (offline or directory) / name
        if offline is None:
            subprocess.run(["/usr/bin/curl", "-q", "--proto", "=https", "--proto-redir", "=https",
                            "--connect-timeout", "30", "--max-time", "3600", "--retry", "2",
                            "--fail", "--silent", "--show-error", "--location", url, "-o", str(path)], check=True)
        check = sha256()
        with path.open("rb") as stream:
            for block in iter(lambda: stream.read(1 << 20), b""):
                check.update(block)
        if check.hexdigest() != digest:
            raise ValueError(f"unexpected SHA-256 for {name}")
        print(f"PASS  {name} {path.stat().st_size} bytes SHA-256 {digest}", flush=True)
        if name.endswith(".whl"):
            with zipfile.ZipFile(path) as whl:
                whl.extractall(directory / "python")
        elif offline:
            import shutil
            shutil.copyfile(path, directory / name)


def run(work, fixtures, variant="uint8"):
    program = work / "tensors"
    subprocess.run(["xcrun", "--sdk", "macosx", "swiftc", "-swift-version", "6", "-O",
                    "-module-cache-path", str(ROOT / ".build/modules"), "-parse-as-library",
                    str(ROOT / "Scripts/MangaTensors.swift"), "-o", str(program)], check=True)
    subprocess.run([str(program), str(fixtures), str(work)], check=True)
    env = dict(PATH="/usr/bin:/bin", HOME=str(work), TMPDIR=str(work), LC_ALL="en_US.UTF-8",
               OPENBLAS_NUM_THREADS="1", OMP_NUM_THREADS="1")
    subprocess.run([sys.executable, "-I", "-B", str(ROOT / "Scripts/manga_inference.py"), str(work), variant],
                   env=env, cwd=work, check=True)
    subprocess.run([str(program), "thermal"], check=True)


if __name__ == "__main__":
    parser = ArgumentParser(description=__doc__)
    parser.add_argument("fixtures", type=Path, help="日文评测的根目录，包含开发和复测两个子目录")
    parser.add_argument("--variant", choices=PAIRS.keys(),default="uint8",help="ONNX 变体，需本机运行时支持对应算子")
    source = parser.add_mutually_exclusive_group(required=True)
    source.add_argument("--fetch", action="store_true", help="下载并核验五个固定公开文件，退出自动删除")
    source.add_argument("--offline", type=Path, help="已备妥的同名二进制文件目录，完全离线")
    args = parser.parse_args()
    if sys.version_info[:2] != (3, 9) or platform.system() != "Darwin" or platform.machine() != "arm64":
        parser.error("pinned wheels require macOS arm64 with CPython 3.9")
    with TemporaryDirectory(prefix="NHManga-") as temp:
        work = Path(temp)
        prepare(work, args.offline, args.variant)
        run(work, args.fixtures.resolve(), args.variant)

