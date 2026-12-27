#!/usr/bin/env python3
"""Local CPU control for the fixed Japanese labels. Invoked by manga_study.py.
Ground-truth crops give this recognizer an advantage over whole-page Vision.
No detector is evaluated here. Do not display negative-control hallucinations.
"""
import json
from pathlib import Path
import resource
from statistics import median
import sys
import time

BASE = Path(sys.argv[1])
VARIANT = sys.argv[2]
sys.path.insert(0, str(BASE / "python"))
import numpy as np
import onnxruntime as ort

vocab = (BASE / "vocab.txt").read_text().splitlines()
assert vocab[:4] == ["[PAD]", "[UNK]", "[CLS]", "[SEP]"]
rows = json.loads((BASE / "inputs.json").read_text())
settings = ort.SessionOptions()
settings.intra_op_num_threads = 1
settings.inter_op_num_threads = 1
settings.execution_mode = ort.ExecutionMode.ORT_SEQUENTIAL
settings.log_severity_level = 3
start = time.perf_counter()
encoder, decoder = [
    ort.InferenceSession(str(BASE / name), sess_options=settings, providers=["CPUExecutionProvider"])
    for name in ("encoder_" + VARIANT + ".onnx", "decoder_" + VARIANT + ".onnx")
]
print("Manga OCR", VARIANT, "· CPU · 1 thread · ORT", ort.__version__, "numpy", np.__version__,
      "model load ms", round((time.perf_counter() - start) * 1000))
print("input", [[(i.name, i.type, i.shape) for i in session.get_inputs()] for session in (encoder, decoder)])
print("annotated boxes · 224x224 grayscale · 4 beams · length penalty 2 · no-repeat 3 · at most 40 tokens")


def distance(a, b):
    row = list(range(len(b) + 1))
    for i, x in enumerate(a):
        nxt = [i + 1]
        for j, y in enumerate(b):
            nxt.append(min(row[j] + (x != y), row[j + 1] + 1, nxt[-1] + 1))
        row = nxt
    return row[-1]


def decode(features):
    """Small beam search for this exported uncached vision-encoder-decoder.
    Re-run the full prefix on each step. No annotations enter decoding.
    """
    beam_count = 4
    live, done = [(0.0, [2])], []
    for _ in range(40):
        codes = np.array([tokens for _, tokens in live], dtype=np.int64)
        values = {"input_ids": codes, "encoder_hidden_states": np.repeat(features, len(live), axis=0),
                  "attention_mask": np.ones_like(codes),
                  "encoder_attention_mask": np.ones((len(live), features.shape[1]), dtype=np.int64)}
        logits = decoder.run(None, {i.name: values[i.name] for i in decoder.get_inputs()})[0][:, -1, :]
        assert len(vocab) == logits.shape[-1]
        logits = logits.astype(np.float64)
        logits -= np.max(logits, axis=-1, keepdims=True)
        scores = logits - np.log(np.sum(np.exp(logits), axis=-1, keepdims=True))
        for k, (logprob, tokens) in enumerate(live):
            if len(tokens) >= 3:
                for i in range(len(tokens)-2):
                    if tokens[i:i+2] == tokens[-2:]:
                        scores[k, tokens[i+2]] = -np.inf
            scores[k] += logprob
        order = np.argsort(-scores, axis=None, kind="stable")[:2 * beam_count]
        following = []
        for rank, pos in enumerate(order):
            source, token = divmod(int(pos), scores.shape[-1])
            score = float(scores[source, token])
            tokens = live[source][1]
            if token == 3:
                if rank < beam_count:
                    done.append((score / len(tokens)**2, tokens[1:]))
            else:
                following.append((score, tokens + [token]))
                if len(following) == beam_count:
                    break
        live = following
        if not live or len(done) >= beam_count:
            break
    truncated = len(done) < beam_count and bool(live)
    if truncated:
        done.extend((s / max(1, len(t)-1)**2, t[1:]) for s, t in live)
    _, best = max(done, key=lambda pair: pair[0])
    raw = "".join(vocab[t].removeprefix("##") if t != 1 else "�" for t in best if t not in (0, 2, 3, 4))
    # Match Japanese conventions for the exclamation/question marks in our
    # labels. No fuzzy matching, kana folding or reference-guided correction.
    return "".join(raw.split()).replace("?", "？").replace("!", "！"), truncated


for subset in ("开发", "复测"):
    errors = characters = exact = count = empty = negatives = false = capped = 0
    times = []
    for row in rows:
        if row["subset"] != subset:
            continue
        name = row["name"]
        gray = np.fromfile(BASE / (name + ".gray"), dtype=np.uint8).reshape((1, 1, 224, 224))
        begin = time.perf_counter()
        rgb = np.repeat(gray.astype(np.float32) / 127.5 - 1, 3, axis=1)
        features = encoder.run(None, {encoder.get_inputs()[0].name: rgb})[0]
        text, cut = decode(features)
        elapsed = round((time.perf_counter() - begin) * 1000, 1)
        times.append(elapsed)
        capped += cut
        truth = "".join(row["columns"])
        if truth:
            edits = distance(text, truth)
            errors += edits
            characters += len(truth)
            count += 1
            empty += not text
            exact += edits == 0
            print(f"{name} | {truth} | {text} | edits {edits} ms={elapsed} capped={int(cut)}")
        else:
            negatives += 1
            false += bool(text)
            print(f"{name} | no lettering | generated {len(text)} characters | ms={elapsed} capped={int(cut)}")
    print(f"{subset} exact={exact}/{count} empty={empty} edits={errors}/{characters} CER={errors/characters:.2%} "
          f"blankFalse={false}/{negatives} capped={capped} firstMS={times[0]} medianMS={median(times)} "
          f"processPeakBytes={resource.getrusage(resource.RUSAGE_SELF).ru_maxrss}")

