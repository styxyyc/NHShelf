"""Run a staged, offline file-provider handoff between disposable iOS installs.

The only shared app data are the encrypted .nhsync files. A one-time setup
code moves separately between private test directories, never to the console.
No real user library, registered device, cloud account or network is involved.
"""
from contextlib import contextmanager, ExitStack, nullcontext
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZipFile
import json
import os
import re
import shutil
import signal
import subprocess
import sys
import uuid

from compare_ui import exclusive
from upgrade_sim import BUNDLE, PRODUCT, ROOT, TARGETS, checked, product, require, stop

GUARD = {signal.SIGINT,signal.SIGTERM,signal.SIGHUP}
METHOD = "-only-testing:NHShelfTests/NHShelfTests/testDeviceExchange"
CHANNEL = "NHshelf-接续"
OWNER = "Channel.nhsync"


@contextmanager
def device(model, runtime, *, purpose="Sync"):
    previous = signal.pthread_sigmask(signal.SIG_BLOCK,GUARD)
    identifier = None
    try:
        created = checked("create",f"NHshelf {purpose} {os.getpid()}",
                          "com.apple.CoreSimulator.SimDeviceType."+model,runtime)
        identifier = str(uuid.UUID(created)).upper()
        require(identifier==created,"unexpected simulator ID")
        print("本次隔离设备",model,identifier,flush=True)
        signal.pthread_sigmask(signal.SIG_SETMASK,previous)
        yield identifier
    finally:
        signal.pthread_sigmask(signal.SIG_BLOCK,GUARD)
        try:
            if identifier:
                try:
                    state = json.loads(checked("list","devices","-j"))["devices"]
                    if any(d["udid"]==identifier and d["state"]!="Shutdown"
                           for devices in state.values() for d in devices):
                        subprocess.run(["xcrun","simctl","shutdown",identifier],timeout=90)
                finally:
                    checked("delete",identifier)
                    require(identifier not in checked("list","devices","-j"),"simulator cleanup")
                    print("PASS  已清理本次隔离设备",identifier,flush=True)
        finally:
            signal.pthread_sigmask(signal.SIG_SETMASK,previous)


def container(udid, run):
    root = Path(checked("get_app_container",udid,BUNDLE,"data")).resolve(strict=True)
    require(udid in root.parts and root.is_dir(),"unexpected data container")
    base = root/"Library/Application Support"/("NHBridge-"+run)
    require(base.resolve().is_relative_to(root),"unexpected fixture path")
    return base


def xcode(args, path, log, stage=None):
    command = ["xcodebuild","-project","NHShelf.xcodeproj","-scheme","NHShelf","-configuration","Debug",
               "-derivedDataPath",str(path),"-jobs","2","-parallel-testing-enabled","NO",*args]
    with log.open("w") as out:
        job = subprocess.run(command,cwd=path.parent/"NHShelf-iOS",stdout=out,stderr=subprocess.STDOUT)
    lines = log.read_text(errors="replace").splitlines()
    if job.returncode:
        errors = [line for line in lines if "error:" in line or "failed (" in line]
        for line in errors[-10:]:
            print(line.replace(str(path.parent),"<隔离>")[:250])
        raise RuntimeError("Xcode " + (stage or "build") + " failed")
    if stage:
        require(any(line.endswith("NH_BRIDGE_PASS "+stage) for line in lines) and
                any("Executed 1 test, with 0 failures" in line for line in lines),"missing test result "+stage)


def load_files(base):
    path = base/"provider"/CHANNEL
    require(path.is_dir() and not path.is_symlink(),"missing provider")
    files = {}
    for f in path.iterdir():
        if not f.name.endswith(".nhsync"):
            continue
        require((f.name==OWNER or re.fullmatch("[A-F0-9-]{36}\\.nhsync",f.name)) and
                f.is_file() and not f.is_symlink() and f.stat().st_size < 1024*1024,"unexpected file")
        data = f.read_bytes()
        require(data.startswith(b"NHsync1") and "风过河岸".encode() not in data and
                b'"bookmarks"' not in data and b'"clock"' not in data,"unencrypted data")
        files[f.name] = data
    require(OWNER in files and len(files) in (2,3),"incomplete channel")
    return files


def exchange(temp, derived, run, phone, pad):
    # Boot one device at a time. Each stage runs a new XCTest process and
    # recovers the previous installation's library, bookmark and Keychain.
    installed = set()
    app = derived/PRODUCT
    expected = product(app,"1.5.0","6")
    log = temp/"test.log"
    setup = None
    active = None
    def visit(udid, stage, info, incoming=None):
        nonlocal setup, active
        if active!=udid:
            if active:
                checked("shutdown",active)
            checked("bootstatus",udid,"-b")
            active = udid
        if udid not in installed:
            checked("install",udid,str(app))
            require(product(Path(checked("get_app_container",udid,BUNDLE,"app")),"1.5.0","6")==expected,
                    "incorrect installed binary")
            base = container(udid,run)
            require(not base.exists(),"preexisting fixture")
            (base/"provider").mkdir(parents=True)
            installed.add(udid)
        base = container(udid,run)
        require(base.is_dir(),"lost sandbox on reinstall")
        if incoming:
            channel = base/"provider"/CHANNEL
            channel.mkdir(exist_ok=True)
            require(not channel.is_symlink(),"invalid path")
            for name,data in incoming.items():
                target = channel/name
                require(not target.is_symlink() and target.parent==channel,"invalid payload path")
                if name==OWNER and target.exists():
                    require(data==target.read_bytes(),"changed channel")
                else:
                    target.write_bytes(data)
        if stage=="join":
            require(setup is not None,"no pairing transfer")
            with (base/"join.once").open("xb") as f:
                f.write(setup)
            setup = None
        (base/"stage").write_text(stage)
        print("准备",stage,flush=True)
        xcode(["-destination","platform=iOS Simulator,id="+udid,"test-without-building",METHOD],
              derived,log,stage)
        base = container(udid,run)
        if stage=="create":
            once = base/"join.once"
            require(once.is_file() and not once.is_symlink() and once.stat().st_size==44,"pairing")
            setup = once.read_bytes()
            once.unlink()
        require(not (base/"join.once").exists(),"pairing file still present")
        files = load_files(base)
        print("PASS ",("iPhone" if udid==phone else "iPad"),info,flush=True)
        return files

    first = visit(phone,"create","创建通道，第 38 页、条漫偏移 0.375、书签 4、待读和自定义书单")
    joined = visit(pad,"join","加入后从 38 接续，私密第 88 页和预览第 100 页未写入。独立读至 57 并加书签 57，未带入官网收藏",first)
    left, = set(first)-{OWNER}
    right, = set(joined)-set(first)
    require(joined[left]==first[left],"changed another writer")
    local = visit(phone,"offline","未接到平板更新时改读第 6 页、增加书签 8 并删除 4")
    require(set(local)==set(first),"unexpected sync before reconnection")
    merged = visit(pad,"merge","收到手机新文件，保留第 6 页及可恢复的第 57 页。书签合并为 8 和 57，再删除 57、移出待读、重命名书单",
                   {left:local[left]})
    require(merged[left]==local[left],"rewrote incoming file")
    received = visit(phone,"receive","重开后接收平板变更，只剩书签 8、保留第 6 页与新书单名",{right:merged[right]})
    require(received[right]==merged[right],"rewrote tablet file")
    late = visit(phone,"stale","模拟平板旧文件迟到，位置和删除均未倒退。再删除书签 8",{right:joined[right]})
    require(late[right]==joined[right],"rewrote stale packet")
    recovered = visit(pad,"restore","重开后从冲突中主动恢复第 57 页，书签已清空，停止同步后清理钥匙串记录",{left:late[left]})
    final = visit(phone,"finish","跟随主动恢复至 57，书签仍为空，本站收藏仍只在原端。停止同步后清理钥匙串记录",
                  {right:recovered[right]})
    require(final[right]==recovered[right],"rewrote final packet")
    print("PASS  两个独立安装，8 次进程启动，模拟本地文件提供器传输。未连接网络或真实云盘。")


def main():
    require(shutil.disk_usage(ROOT).free>6*1024**3,"temporary space")
    options = json.loads(checked("list","runtimes","-j"))["runtimes"]
    runtime = max((r for r in options if r["isAvailable"] and r["identifier"].split(".")[-1].startswith("iOS-")
                   and int(r["version"].split(".")[0])>=27),key=lambda r:tuple(map(int,r["version"].split("."))))
    build_only = sys.argv[1:]==["--build-only"]
    require(build_only or len(sys.argv)==1,"usage: python3 -B Scripts/bridge_sync.py [--build-only]")
    access = nullcontext() if build_only else exclusive()
    with access,TemporaryDirectory(prefix="NHshelf-Sync-") as work, ExitStack() as stack:
        temp = Path(work)
        path = temp/"handoff.zip"
        subprocess.run([sys.executable,"-B",str(ROOT/"Scripts/package.py"),str(path)],
                       cwd=ROOT,check=True,stdout=subprocess.DEVNULL)
        with ZipFile(path) as source:
            source.extractall(temp)
        project = temp/"NHShelf-iOS"
        run = uuid.uuid4().hex
        with (project/"Tests/XcodeTests.swift").open("a") as stream:
            stream.write("\n"+(project/"Scripts/ProbeSync.swift").read_text().replace("PROBE_RUN_ID",run))
        print("构建隔离测试，iOS "+runtime["version"],flush=True)
        derived = temp/"build"
        xcode(["-destination","generic/platform=iOS Simulator","OTHER_SWIFT_FLAGS=$(inherited) -j2",
               "build-for-testing"],derived,temp/"build.log")
        if build_only:
            print("PASS  临时测试插件编译")
            return
        ids = [stack.enter_context(device(model,runtime["identifier"])) for model in TARGETS]
        exchange(temp,derived,run,*ids)


if __name__=="__main__":
    for item in GUARD:
        signal.signal(item,stop)
    main()
