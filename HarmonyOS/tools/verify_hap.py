"""Standard-library release audit. Does not sign, install or publish the app."""
import hashlib
import json
import re
import sys
import struct
from pathlib import Path
from zipfile import ZipFile

def require(value, why):
    if not value:
        raise ValueError(why)

def check_engines(z):
    pkgs = json.loads(z.read('pkgContextInfo.json'))
    engines = ['libnhcbz_ohos.so','libnhocr.so','libnhshelf.so']
    expected = ['libs/arm64-v8a/'+lib for lib in engines]
    require(sorted(s for s in z.namelist() if s.endswith('.so')) == expected, 'Unexpected library or ABI')
    report = {}
    for lib,member in zip(engines,expected):
        require(pkgs[lib]['isSO'] and pkgs[lib]['packageName']==lib, lib+' registration')
        b = z.read(member)
        require(b[:6] == b'\x7fELF\x02\x01' and struct.unpack_from('<HH',b,16) == (3,183), lib+' AArch64')
        phoff = struct.unpack_from('<Q',b,32)[0]
        stride,count = struct.unpack_from('<HH',b,54)
        ph = [struct.unpack_from('<IIQQQQQQ',b,phoff+i*stride) for i in range(count)]
        loads = [p for p in ph if p[0]==1]
        require(loads and all(p[-1]>=16384 and (p[2]-p[3])%16384==0 and p[1]&3!=3 for p in loads), lib+' load segments')
        require(any(p[0]==0x6474e551 and not(p[1]&1) for p in ph),lib+' stack')
        require(all(s in b for s in [b'libace_napi.z.so',b'napi_module_register',b'libc.so']),lib+' NAPI')
        require(not any(s in b for s in [b'libc++_shared.so', b'Codex_Project', b'/Users/', b'\\Users\\']),lib+' host path')
        report[lib] = dict(abi='arm64-v8a',bytes=len(b),sha256=hashlib.sha256(b).hexdigest())
    sources = Path(__file__).resolve().parents[1] / 'entry/src/main/resources/rawfile'
    packed = sorted(name[len('resources/rawfile/'):] for name in z.namelist() if name.startswith('resources/rawfile/'))
    require(packed == sorted(f.relative_to(sources).as_posix() for f in sources.rglob('*') if f.is_file()), 'missing asset')
    require({i.split('/')[-1] for i in packed if i.startswith('ocr/')} ==
            {k+'.'+ext for k in ['det','rec','ko'] for ext in ['param','bin']},'OCR assets')
    for file in packed:
        require(z.read('resources/rawfile/'+file)==(sources / file).read_bytes(),file)
    return report

def audit(path):
    data = path.read_bytes()
    with ZipFile(path) as z:
        names = z.namelist()
        require(len(names) == len(set(names)) and z.testzip() is None, 'bad ZIP')
        manifest = json.loads(z.read('module.json'))
        app, module = manifest['app'], manifest['module']
        require(app['buildMode'] == 'release' and app['debug'] is False, 'debug build')
        require(app['bundleName'] == 'com.nhshelf.reader' and app['versionCode'] == 11 and
                app['versionName'] == '1.5.0' and app['compileSdkType'] == 'HarmonyOS', 'identity')
        require(app['minAPIVersion'] == app['targetAPIVersion'] == 260000026, 'unexpected SDK')
        require(module['type'] == 'entry' and module['mainElement'] == 'EntryAbility', 'entry')
        require(set(module['deviceTypes']) == {'phone','tablet'}, 'deviceTypes')
        require(set(x['name'] for x in module['requestPermissions']) == {'ohos.permission.'+x for x in
                ('INTERNET','KEEP_BACKGROUND_RUNNING','FILE_ACCESS_PERSIST','VIBRATE')}, 'permissions')
        require({(ext['name'],ext['type'],ext['exported']) for ext in module['extensionAbilities']} ==
                {('ReadingCard','liveViewCard',False),('ReadingLock','liveViewLockScreen',False)}, 'extensions')
        require(json.loads(z.read('resources/base/profile/main_pages.json'))['src'] ==
                ['pages/Launch','pages/Index','pages/Recovery','pages/ProgressCard','pages/ProgressLock'], 'pages')
        require(module['abilities'][0]['srcEntry']=='./ets/entryability/EntryAbility.ets' and
                module['abilities'][0]['startWindowIcon']=='$media:launch_logo','startup wiring')
        require(all('resources/'+mode+'/media/launch_logo.png' in names for mode in ('base','dark')), 'start logo')
        require(len(app['alternateIcons']) == 4 and 'resources/base/media/nav_shelf.svg' in names, 'icon set')
        for item in names:
            require('..' not in item and not re.search(r'(^/|^META-INF|fixture|demo|tide|atlas|preview|plate\d|\.gguf|\.node|\.onnx|\.dll|\.cbz|\.nhbackup|\.p12|\.cer|\.pem|\.key|\.p7b|\.pfx|\.jks|\.keystore|\.ets$|\.map$)', item, re.I),item)
        code = z.read('ets/modules.abc')
        require(code.startswith(b'PANDA') and all(x in code for x in
                (b'nhentai.net',b'/api/v2/',b'reading.log',b'BackupPage',b'ProgressCard',b'ProgressLock',
                 b'pages/Launch',b'pages/Recovery',b'pages/Index',b'NHBoot',b'nhshelf-boot-10.step',b'CrashEvent',
                 b'libnhocr.so',b'libnhshelf.so',b'NativeRuntime',b'CoreOCR',b'LocalOCR',b'LetteringView',
                 b'Index-Translate-2B',b'044b313d29342bd3b2c77cbb64023ca0d209bd9b3247763f9d162767ef2d746a')), 'bytecode')
        for marker in ['潮汐来信','Tide-demo','local-demo-','Pages-100','loadSample','shelf_atlas',
                       'test-output','FixtureVision','qa-letters','Lettering-4','entryFailed','PRIVATE KEY','C:/Users/','/Users/','C:\\Users\\']:
            require(marker.encode() not in code,marker)
        return dict(bundle=app['bundleName'],version=app['versionName'],code=app['versionCode'],mode=app['buildMode'],
                    debug=app['debug'],sdk=app['compileSdkVersion'],devices=module['deviceTypes'],
                    members=len(names),bytecode_bytes=len(code),bytecode_sha256=hashlib.sha256(code).hexdigest(),bytes=len(data),crc='OK',
                    sha256=hashlib.sha256(data).hexdigest(),engines=check_engines(z),entries=names)

if __name__ == '__main__':
    print(json.dumps(audit(Path(sys.argv[1])), ensure_ascii=False, indent=2))
