"""Local, read-only comparison of NHshelf package payloads, independent of ZIP times.

This does not check the authenticity or trust chain of a signature.
"""
import hashlib
import json
from pathlib import Path
import sys
from zipfile import ZipFile

def fingerprint(path):
    path = Path(path)
    result = {}
    if not path.is_file() or path.stat().st_size > 64 * 1024 * 1024:
        raise ValueError('Expected one NHshelf HAP below 64 MiB.')
    with ZipFile(path) as bundle:
        infos = bundle.infolist()
        if len(infos) > 1024 or sum(i.file_size for i in infos) > 128 * 1024 * 1024:
            raise ValueError('Unexpected package layout.')
        for item in infos:
            name = item.filename
            if name in result or name.startswith('/') or '..' in name.split('/'):
                raise ValueError('Unexpected archive member.')
            if item.is_dir():
                continue
            result[name] = hashlib.sha256(bundle.read(item)).hexdigest()
    for required in ('ets/modules.abc','module.json','resources.index','resources/base/profile/main_pages.json'):
        if required not in result:
            raise ValueError('Incomplete HAP.')
    return result

def compare(first,second):
    a,b = fingerprint(first),fingerprint(second)
    same = {key for key in a if b.get(key) == a[key]}
    # Never print file paths not included in the trusted baseline.
    return dict(reference_entries=len(a), compared_entries=len(b), identical_entries=len(same),
                bytecode_match='ets/modules.abc' in same,
                module_match='module.json' in same,
                pages_match='resources/base/profile/main_pages.json' in same,
                resources_index_match='resources.index' in same,
                package_context_match='pkgContextInfo.json' in same,
                missing=len(a.keys()-b.keys()), additional=len(b.keys()-a.keys()),
                same_payload=a==b, bytecode_sha256=a['ets/modules.abc'])

if __name__ == '__main__':
    if len(sys.argv)!=3:
        raise SystemExit('Use compare_haps.py original.hap other.hap')
    report=compare(*sys.argv[1:])
    print(json.dumps(report,ensure_ascii=False,indent=2))
    raise SystemExit(0 if report['same_payload'] else 1)
