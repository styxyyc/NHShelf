#!/usr/bin/env python3
"""Offline M2M100 comparison with a fixed Japanese source and Chinese target.
Invoked only by translation_study.py inside an isolated working directory.
"""
import json
from pathlib import Path
import resource
import sys
import time

BASE = Path(sys.argv[1])
sys.path.insert(0,str(BASE/"python"))
import numpy as np
import onnxruntime as ort
import sentencepiece

labels = json.loads((BASE/"inputs.json").read_text())
start = time.perf_counter()
sp = sentencepiece.SentencePieceProcessor(model_file=str(BASE/"sentencepiece.bpe.model"))
vocab = json.loads((BASE/"vocab.json").read_text())
by_id = {n:token for token,n in vocab.items()}
# Language ids in the encoder/decoder export follow the original 100
# M2M languages, immediately after the fixed set of 128004 vocabulary ids.
JA,ZH,EOS = 128046,128102,vocab["</s>"]
if len(by_id)!=128004 or EOS!=2 or vocab["<unk>"]!=3 or len(labels)!=20:
    raise ValueError("unexpected vocabulary or fixed reference set missing")
settings = ort.SessionOptions()
settings.intra_op_num_threads = 1
settings.inter_op_num_threads = 1
settings.execution_mode = ort.ExecutionMode.ORT_SEQUENTIAL
settings.log_severity_level = 3
encoder, decoder = [
    ort.InferenceSession(str(BASE/name),sess_options=settings,providers=["CPUExecutionProvider"])
    for name in ("encoder.onnx","decoder.onnx")
]
print("M2M100 418M · ONNX quantized · CPU · 1 thread · ORT",ort.__version__,"numpy",np.__version__,
      "sentencepiece",sentencepiece.__version__,"load ms",round((time.perf_counter()-start)*1000))
print("ja to zh · five beams · length penalty 1 · up to 48 generated tokens · independent bubbles")
print("Only labels and OCR results feed the model. Chinese references are for review after decoding.")


def run(session, provided):
    feed = {i.name: provided[i.name] for i in session.get_inputs()}
    return session.run([session.get_outputs()[0].name],feed)[0]


def translate(text):
    # Encode by piece text. SentencePiece internal ids differ from M2M's vocabulary.
    raw = [vocab.get(piece,vocab["<unk>"]) for piece in sp.encode(text,out_type=str)]
    if not raw or len(raw)>60 or EOS in raw or any(n>=128004 for n in raw):
        raise ValueError("unexpected tokenized sentence")
    tokens = np.array([[JA,*raw,EOS]],dtype=np.int64)
    mask = np.ones_like(tokens)
    memory = run(encoder,{"input_ids":tokens,"attention_mask":mask})
    candidates = [([EOS,ZH],0.0)]
    complete = []
    for step in range(48):
        count = len(candidates)
        ids = np.asarray([s for s,_ in candidates],dtype=np.int64)
        raw_logits = run(decoder,{"input_ids":ids,"decoder_input_ids":ids,
                                 "decoder_attention_mask":np.ones_like(ids),
                                 "encoder_hidden_states":np.repeat(memory,count,axis=0),
                                 "encoder_attention_mask":np.repeat(mask,count,axis=0)})[:, -1, :].copy()
        raw_logits -= raw_logits.max(axis=1,keepdims=True)
        scores = raw_logits - np.log(np.exp(raw_logits).sum(axis=1,keepdims=True))
        scores += np.array([s for _,s in candidates],dtype=np.float32)[:,None]
        across = scores.reshape(-1)
        best = np.argpartition(across,-10)[-10:]
        active = []
        for rank,flat in enumerate(sorted(best,key=lambda n:(-float(across[n]),n))):
            beam,token = divmod(int(flat),scores.shape[1])
            partial,score = candidates[beam][0],float(across[flat])
            if token==EOS:
                if rank<5:
                    complete.append((score/(step+2),partial[2:],False))
            elif len(active)<5:
                active.append((partial+[token],score))
        if not active:
            break
        candidates = active
        complete.sort(key=lambda row:-row[0])
        complete = complete[:5]
        if len(complete)==5 and complete[-1][0]>=active[0][1]/(step+2):
            break
    else:
        complete.extend((score/(len(seq)-1),seq[2:],True) for seq,score in candidates)
    if not complete:
        raise ValueError("empty decoder output")
    _,ids,limit = max(complete,key=lambda row:row[0])
    pieces = [by_id.get(i,"<unk>") for i in ids if i not in (0,1,2) and not 128004<=i<128104]
    return sp.decode(pieces),limit


cache = {}
for identifier,values in labels.items():
    groups = {}
    for label,text in values.items():
        if label=="meaning":
            continue
        groups.setdefault(text,[]).append("reference" if label=="text" else label)
    for source,sources in groups.items():
        if not source:
            print(identifier,", ".join(sources),"| empty OCR, not translated",flush=True)
            continue
        if source not in cache:
            started = time.perf_counter()
            target,capped = translate(source)
            cache[source] = target,capped,round((time.perf_counter()-started)*1000,1)
        answer,limited,delay = cache[source]
        print(identifier,", ".join(sources),"|",source,"|",answer,"|",values["meaning"],
              f"| ms={delay} capped={int(limited)}",flush=True)
print("distinct inputs",len(cache),"processPeakBytes",resource.getrusage(resource.RUSAGE_SELF).ru_maxrss)

