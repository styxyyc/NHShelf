"""Rebuild the local CPU-only ncnn source snapshot from the pinned upstream archive."""
from pathlib import Path
import sys, gzip, hashlib, tarfile, io
commit = '7e36d25cb153092ba87a60530455c7376fedf452'
digest = '5197a2ea772c97e8bc74547fe37f833d494476603a30bd5216371ea0c1751ba1'
source = Path(sys.argv[1])
if hashlib.sha256(source.read_bytes()).hexdigest() != digest:
    raise SystemExit("upstream snapshot mismatch")
root = Path(__file__).resolve().parents[1]
vendor = root/'native/vendor'
vendor.mkdir(exist_ok=True, parents=True)
target = vendor/'ncnn-20261020.tar.gz'
files = {}
with tarfile.open(source, 'r:gz') as archive:
    for entry in archive:
        if not entry.isfile(): continue
        name = entry.name.removeprefix('ncnn-'+commit+'/')
        if name == entry.name or '..' in name or ':' in name or '\\' in name: raise ValueError(name)
        if not (name in ('LICENSE.txt','CMakeLists.txt') or name.startswith(('cmake/','src/'))): continue
        if name.startswith('src/layer/') and name.count('/')>2 and not name.startswith(('src/layer/arm/','src/layer/x86/')): continue
        if not name.endswith(('.txt','.cpp','.c','.cc','.h','.hpp','.inc','.in','.cmake','.S','.s','.inl')): continue
        files[name] = archive.extractfile(entry).read()
(root/'entry/src/main/resources/rawfile/notice/ncnn.txt').write_bytes(files['LICENSE.txt'])
with target.open('wb') as f, gzip.GzipFile(fileobj=f, filename='', mode='wb', mtime=0) as gz, tarfile.open(fileobj=gz, mode='w', format=tarfile.GNU_FORMAT) as output:
    for name, data in sorted(files.items()):
        entry=tarfile.TarInfo(name)
        entry.size=len(data)
        entry.mode=0o644
        output.addfile(entry, io.BytesIO(data))
print(len(files), target.stat().st_size, hashlib.sha256(target.read_bytes()).hexdigest())
