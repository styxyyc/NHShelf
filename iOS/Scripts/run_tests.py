"""Run serial XCTest on existing devices and rotate only completed, owned bundles."""
import fcntl
import json
from pathlib import Path
import re
import shutil
import subprocess
import sys
import time

from select_simulators import destinations


def rotate(root, family):
    # A marker is written only after xcodebuild exits. Ignore interrupted runs.
    reports = []
    for marker in root.glob(f"{family}-*.done"):
        if marker.is_symlink() or not re.fullmatch(rf"{family}-[0-9]+\.done", marker.name):
            continue
        bundle = marker.with_suffix(".xcresult")
        if bundle.is_symlink() or not bundle.is_dir() or bundle.with_suffix(".keep").exists():
            continue
        state = marker.read_text()
        if state in ("passed", "other"):
            reports.append((marker, bundle, state))
    reports.sort(reverse=True)
    keep = reports[:3]
    latest_pass = next((r for r in reports if r[2] == "passed"), None)
    if latest_pass and latest_pass not in keep:
        keep[-1] = latest_pass
    for marker, bundle, state in reports:
        if (marker, bundle, state) not in keep:
            shutil.rmtree(bundle)
            marker.unlink()


def passed(bundle):
    try:
        data = json.loads(subprocess.check_output([
            "xcrun", "xcresulttool", "get", "test-results", "summary", "--path", bundle
        ]))
        return (data["result"] == "Passed" and data["passedTests"] > 0
                and not data["failedTests"] and not data["skippedTests"])
    except (subprocess.CalledProcessError, ValueError, KeyError):
        return False


def run(action, common):
    root = Path.cwd() / ".build" / "TestRuns"
    if root.resolve() != root:
        sys.exit("测试目录不能使用符号链接")
    root.mkdir(parents=True, exist_ok=True)
    with (root / ".lock").open("a") as lock:
        try:
            fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
        except BlockingIOError:
            sys.exit("已有 NHshelf 测试正在运行")
        devices = json.loads(subprocess.check_output(
            ["xcrun", "simctl", "list", "devices", "available", "--json"]))
        families = ["iphone", "ipad"] if action == "test" else [action]
        status = 0
        for family, udid in destinations(devices["devices"], families).items():
            bundle = root / f"{family}-{time.time_ns()}.xcresult"
            print(f"正在测试 {family}，结果文件 {bundle}", flush=True)
            result = subprocess.run([
                "xcodebuild", *common, "-configuration", "Debug", "-destination",
                f"platform=iOS Simulator,id={udid}", "-parallel-testing-enabled", "NO",
                "-resultBundlePath", bundle, "test"
            ], stdin=subprocess.DEVNULL)
            if result.returncode:
                status = 1
            if bundle.is_dir():
                full = not any(arg.startswith("-only-testing:") for arg in common)
                valid = full and result.returncode == 0 and passed(bundle)
                bundle.with_suffix(".done").write_text("passed" if valid else "other")
                rotate(root, family)
        return status


if __name__ == "__main__":
    sys.exit(run(sys.argv[1], sys.argv[2:]))
