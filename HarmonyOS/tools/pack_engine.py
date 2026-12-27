"""Optional. Recreate the small offline dependency archive from the exact upstream snapshot."""
from pathlib import Path
import sys, gzip, hashlib, tarfile, io
commit = 'b94959a64d011915d77a5381c7d4846dcda99530'
digest = '95236643ee80c2e3a9bcad89ba91b4c1701a153fe0311e8d9913936f14882586'
source = Path(sys.argv[1])
if hashlib.sha256(source.read_bytes()).hexdigest() != digest:
    raise SystemExit("upstream snapshot mismatch")
vendor = Path(__file__).resolve().parents[1]/'native/vendor'
vendor.mkdir(exist_ok=True, parents=True)
target = vendor/'llama-b94959a6.tar.gz'
files = {}
with tarfile.open(source, 'r:gz') as archive:
    for entry in archive:
        if not entry.isfile(): continue
        name = entry.name.removeprefix('llama.cpp-'+commit+'/')
        if name == entry.name or '..' in name or ':' in name or '\\' in name: raise ValueError(name)
        if not (name in ('LICENSE','CMakeLists.txt','ggml/CMakeLists.txt') or
                name.startswith(('cmake/','include/','src/','licenses/','ggml/include/','ggml/cmake/','ggml/src/ggml-cpu/')) or
                (name.startswith('ggml/src/') and name.count('/') == 2)): continue
        if not (name.startswith('licenses/') or name == 'LICENSE' or
                name.endswith(('.txt','.cpp','.c','.cc','.h','.hpp','.inc','.in','.cmake','.S','.s','.h.in','.inl'))): continue
        files[name] = archive.extractfile(entry).read()
# Upstream includes UI/audio/image helper libraries unconditionally, even
# with LLAMA_BUILD_COMMON/TOOLS=OFF. Our CPU text engine needs none of those.
assert files['CMakeLists.txt'].count(b'add_subdirectory(vendor)') == 1
files['CMakeLists.txt'] = files['CMakeLists.txt'].replace(b'add_subdirectory(vendor)', b'# NHshelf: omit unused vendor targets for text-only CPU build')
if 'LICENSE' not in files or 'ggml/src/ggml-cpu/ggml-cpu.c' not in files: raise ValueError("missing required files")
with target.open('wb') as f, gzip.GzipFile(fileobj=f, filename='', mode='wb', mtime=0) as gz, tarfile.open(fileobj=gz, mode='w', format=tarfile.GNU_FORMAT) as output:
    for name, data in sorted(files.items()):
        entry=tarfile.TarInfo(name)
        entry.size=len(data)
        entry.mode=0o644
        output.addfile(entry, io.BytesIO(data))
print(len(files), target.stat().st_size, hashlib.sha256(target.read_bytes()).hexdigest())
