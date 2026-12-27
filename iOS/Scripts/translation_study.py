#!/usr/bin/env python3
"""Offline reference only. This does not exercise the Apple translation service.
The only network operation is an optional, explicit fetch of pinned public files.
"""
from argparse import ArgumentParser
import json
from pathlib import Path
import platform
import re
import subprocess
import sys
from tempfile import TemporaryDirectory

from manga_study import FILES, WHEEL, materialize

MODEL = "https://huggingface.co/Xenova/m2m100_418M/resolve/9c374f0b7aca709787cea97b047bfbbd1559d177/"
META = "https://huggingface.co/facebook/m2m100_418M/resolve/55c2e61bbf05dfb8d7abccdc3fae6fc8512fd636/"
ARTIFACTS = {
    "numpy.whl": FILES["numpy.whl"],
    "ort.whl": FILES["ort.whl"],
    "sp.whl": (WHEEL+"1a/29/bca460c34ebc79a1f3706d0eebceecd1187b2b9b93bc211f177e3b520eb0/sentencepiece-0.2.1-cp39-cp39-macosx_11_0_arm64.whl",
               "814978ac05130dd5812b4b03215c766bc6abaef13e7bd72bc534e4d1e12e9a4c"),
    "vocab.json": (META+"vocab.json","b6e77e474aeea8f441363aca7614317c06381f3eacfe10fb9856d5081d1074cc"),
    "sentencepiece.bpe.model": (META+"sentencepiece.bpe.model","d8f7c76ed2a5e0822be39f0a4f95a55eb19c78f4593ce609e2edbc2aea4d380a"),
    "encoder.onnx": (MODEL+"onnx/encoder_model_quantized.onnx","13a94e354a9140764eb81102d77d3ec6952d796e6f113c651eeb3c3443da0386"),
    "decoder.onnx": (MODEL+"onnx/decoder_model_quantized.onnx","6015e31c8976659aedb06058c4dadf0f400d087a3f9830f838e68f220d79bcb6"),
}


def inputs(fixtures, mac, ios):
    labels = {}
    for group in ["开发","复测"]:
        for page in json.loads((fixtures/group/"labels.json").read_text()):
            for n,region in enumerate(page["regions"],1):
                labels[f"{page['name']}.{n}"] = {"text":"".join(region["columns"]),"meaning":region["meaning"]}
    if len(labels)!=20:
        raise ValueError("only the fixed 20 hand-annotated bubbles are expected")
    for tag,records in [*mac,*ios]:
        for file in records:
            for line in file.read_text().splitlines():
                if not re.match(r"^[DH]\d+\.\d+ ",line):
                    continue
                if " ／ " in line:
                    words = line.split(" ／ ")
                    key,truth = words[0].split(" ",1)
                    result = words[1]
                elif " | " in line:
                    key,truth,result = line.split(" | ")[:3]
                else:
                    continue
                if labels[key]["text"]!=truth or tag in labels[key]:
                    raise ValueError("different or repeated source label "+key)
                labels[key][tag] = "".join(result.split())
        if any(tag not in v for v in labels.values()):
            raise ValueError("missing OCR inputs for "+tag)
    return labels


def execute(work, labels):
    (work/"inputs.json").write_text(json.dumps(labels,ensure_ascii=False))
    env = dict(PATH="/usr/bin:/bin",HOME=str(work),TMPDIR=str(work),LC_ALL="en_US.UTF-8",
               OMP_NUM_THREADS="1",OPENBLAS_NUM_THREADS="1",TOKENIZERS_PARALLELISM="false")
    script = Path(__file__).resolve().with_name("translation_inference.py")
    subprocess.run([sys.executable,"-I","-B",str(script),str(work)],env=env,cwd=work,check=True)


def main():
    p=ArgumentParser(description=__doc__)
    p.add_argument("fixtures",type=Path,help="ComicStudy labels root")
    p.add_argument("mac",type=Path,help="compare_comics.py output including --diagnose and --holdout")
    p.add_argument("--phone",type=Path,help="synthetic testJapaneseComicLayout report")
    p.add_argument("--tablet",type=Path,help="synthetic testJapaneseComicLayout report")
    group=p.add_mutually_exclusive_group(required=True)
    group.add_argument("--offline",type=Path,help="read only previously verified downloads")
    group.add_argument("--fetch",action="store_true",help="fetch and verify the seven pinned public files temporarily")
    args=p.parse_args()
    if sys.version_info[:2]!=(3,9) or platform.system()!="Darwin" or platform.machine()!="arm64":
        p.error("pinned wheels require CPython 3.9 on macOS arm64")
    mac=[(tag,[args.mac/f"{g}-01-{tag}.txt" for g in ["开发","复测"]]) for tag in ["1.4","1.5-basic","1.5"]]
    ios=[(label,[file]) for label,file in [("iPhone",args.phone),("iPad",args.tablet)] if file]
    labels=inputs(args.fixtures,mac,ios)
    with TemporaryDirectory(prefix="NHTranslation-") as t:
        work=Path(t)
        materialize(ARTIFACTS,work,args.offline)
        execute(work,labels)


if __name__=="__main__":
    main()

