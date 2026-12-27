"""Match published results to this project's zero-argument XCTest methods."""
from datetime import datetime
import json
from math import isfinite
import re
import subprocess
from pathlib import Path


def declared_cases(project, *, mount_fixture=False):
    identifiers = set()
    for folder in ("Tests","UITests"):
        for source in (project/folder).rglob("*.swift"):
            code = source.read_text()
            # The existing Files picker test has a separate opt-in build.
            # Its fixture lives in an external app on a disposable simulator.
            if not mount_fixture:
                code = re.sub(r"^\s*#if MOUNT_FIXTURE\s*$.*?^\s*#endif\s*$","",code,flags=re.M|re.S)
            scope = None
            for match in re.finditer(r"\b(?:class|extension)\s+(\w+Tests)\b|\bfunc\s+(test\w+)\(\)",code):
                if match[1]:
                    scope = match[1]
                    continue
                if not scope:
                    raise ValueError(f"Missing test suite · {source.name}")
                key = scope + "/" + match[2] + "()"
                if key in identifiers:
                    raise ValueError(f"Duplicate XCTest · {key}")
                identifiers.add(key)
    if not identifiers:
        raise ValueError("No XCTest methods")
    return identifiers


def case_results(bundle, count):
    command = ["xcrun","xcresulttool","get","test-results","tests","--path",str(Path(bundle))]
    tree = json.loads(subprocess.check_output(command))
    result = {}
    pending = list(tree["testNodes"])
    while pending:
        node = pending.pop()
        if node["nodeType"] != "Test Case":
            pending.extend(node.get("children",[]))
            continue
        key = node["nodeIdentifier"]
        if (key in result or not re.fullmatch(r"\w+Tests/test\w+\(\)",key)
                or node["result"] not in ("Passed", "Failed")):
            raise ValueError(f"Unexpected test case · {key}")
        seconds = node.get("durationInSeconds")
        if seconds is None or not 0 <= seconds < 86400:
            raise ValueError(f"Unexpected duration · {key}")
        result[key] = {"result":node["result"],"seconds":round(seconds,6)}
    if len(result) != count:
        raise ValueError("XCTest summary differs from the case inventory")
    return dict(sorted(result.items()))


def verified_cases(report, expected, *, include_retests=False):
    """Keep the first run verbatim. Accept only a complete, later retest of its failures."""
    def check(run, required):
        cases = run["tests"]
        if not required or set(cases) != required or run["totalTestCount"] != len(required):
            raise ValueError("Incomplete or mismatched XCTest method inventory")
        for key, row in cases.items():
            if (row["result"] not in ("Passed", "Failed") or not isfinite(row["seconds"])
                    or not 0 <= row["seconds"] < 86400):
                raise ValueError(f"Invalid test outcome · {key}")
        failed = {key for key, row in cases.items() if row["result"] == "Failed"}
        if (run["skippedTests"] != 0 or run.get("expectedFailures", 0) != 0
                or run["failedTests"] != len(failed) or run["passedTests"] != len(cases)-len(failed)
                or run["result"] != ("Failed" if failed else "Passed")):
            raise ValueError("XCTest totals disagree with individual methods")
        return failed

    failed = check(report, expected)
    if not failed:
        if "retest" in report:
            raise ValueError("Unexpected retest for an already passing report")
        return report["tests"]
    if not include_retests or "retest" not in report:
        raise ValueError("Unresolved XCTest failures · " + ", ".join(sorted(failed)))
    retry = report["retest"]
    if ("retest" in retry or retry["device"] != report["device"]
            or not datetime.fromisoformat(report["started"]) < datetime.fromisoformat(report["finished"])
            <= datetime.fromisoformat(retry["started"]) < datetime.fromisoformat(retry["finished"])):
        raise ValueError("Retest must follow the full run on the same model, OS build and architecture")
    if check(retry, failed):
        raise ValueError("Retest did not pass")
    return {**report["tests"], **retry["tests"]}

