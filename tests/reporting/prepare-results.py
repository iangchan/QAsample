#!/usr/bin/env python3
"""Gather one run's results for the published Allure report (spec CI-13).

Copies Playwright's Allure results into one folder with Bruno's results (converted from its
JUnit file, one test per request: see bruno_results), leaving out trace
archives: traces are for debugging from the run's own artifact, not for a public page, and
they are most of the size. Typed text is hidden in step names (see drop_traces). Screenshots,
error messages and the steps themselves stay. Secrets have already
been scrubbed from both inputs (scripts/ci/scrub-test-reports.py) before this runs.

Usage: prepare-results.py --out DIR [--playwright DIR] [--bruno FILE ...]
"""
import argparse
import hashlib
import json
import re
import shutil
import sys
import uuid
import xml.etree.ElementTree as ET
from datetime import datetime, timezone
from pathlib import Path


def is_trace(attachment: dict) -> bool:
    return (attachment.get("type") == "application/zip"
            or str(attachment.get("source", "")).endswith(".zip")
            or str(attachment.get("name", "")).lower() == "trace")


TYPED = re.compile(r'^(Fill|Type|Press sequentially|Set input files) ".*"', re.DOTALL)


def drop_traces(node: dict, dropped: set) -> None:
    """Leave out trace attachments, and hide typed text in step names.

    Playwright names a step after what it typed ('Fill "..."') without naming the field, so a
    password, the seed one or one a test made up for a new user, would show. Hiding every
    typed value is the only safe rule; the trace in the run's artifact still has the steps.
    """
    name = node.get("name")
    if isinstance(name, str) and TYPED.match(name):
        node["name"] = TYPED.sub(lambda m: f'{m.group(1)} "[typed text hidden]"', name)
        for parameter in node.get("parameters", []) or []:
            parameter["value"] = "[hidden]"
    keep = []
    for attachment in node.get("attachments", []) or []:
        if is_trace(attachment):
            dropped.add(attachment.get("source"))
        else:
            keep.append(attachment)
    if "attachments" in node:
        node["attachments"] = keep
    for step in node.get("steps", []) or []:
        drop_traces(step, dropped)


def bruno_results(junit: Path, out: Path) -> int:
    """Turn Bruno's JUnit file into Allure results: one test per request, one step per check.

    Bruno writes a <testsuite> per request and a <testcase> per assertion or test, so read as
    JUnit every check would count as a test of its own. A request is the unit that passes or
    fails, and its file path is a stable id, so each request keeps its history across runs.
    """
    root = ET.parse(junit).getroot()
    suites = list(root.iter("testsuite"))
    durations = [int(float(s.get("time", "0") or 0) * 1000) for s in suites]
    # Bruno stamps every request with the same time (when the report was written), so the
    # report couldn't show them in order. The file lists them in the order they ran, so lay
    # them end to end, each for its own duration, ending at that timestamp.
    try:
        end = int(datetime.fromisoformat(suites[0].get("timestamp", "")).replace(tzinfo=timezone.utc).timestamp() * 1000)
    except (IndexError, ValueError):
        end = sum(durations)
    clock = end - sum(durations)
    count = 0
    for suite, duration in zip(suites, durations):
        path = suite.get("file") or suite.get("name", "request")
        start, stop = clock, clock + duration
        clock = stop
        steps, failures = [], []
        for case in suite.iter("testcase"):
            problem = case.find("failure")
            if problem is None:
                problem = case.find("error")
            status = "passed"
            details = {}
            if problem is not None:
                status = "failed" if problem.tag == "failure" else "broken"
                details = {"message": problem.get("message") or (problem.text or "").strip()[:2000]}
                failures.append((status, case.get("name", ""), details["message"]))
            elif case.find("skipped") is not None:
                status = "skipped"
            steps.append({"name": case.get("name", ""), "status": status, "stage": "finished",
                          "start": start, "stop": stop, "statusDetails": details, "steps": [],
                          "attachments": [], "parameters": []})
        status = "passed"
        if failures:
            status = "failed" if any(s == "failed" for s, _, _ in failures) else "broken"
        elif steps and all(s["status"] == "skipped" for s in steps):
            status = "skipped"
        folder = str(Path(path).parent) if "/" in path else "(top level)"
        full_name = f"bruno:{path}"
        test_id = hashlib.md5(full_name.encode()).hexdigest()
        result = {
            "uuid": str(uuid.uuid4()),
            "historyId": test_id,
            "testCaseId": test_id,
            "fullName": full_name,
            "name": suite.get("name", path),
            "status": status,
            "statusDetails": {"message": "\n".join(f"{name}: {message}" for _, name, message in failures)} if failures else {},
            "stage": "finished",
            "start": start,
            "stop": stop,
            "labels": [
                {"name": "parentSuite", "value": "API (Bruno)"},
                {"name": "suite", "value": folder},
                {"name": "framework", "value": "bruno"},
                {"name": "language", "value": "javascript"},
            ],
            "links": [], "parameters": [], "attachments": [], "steps": steps,
        }
        (out / f"{result['uuid']}-result.json").write_text(json.dumps(result, ensure_ascii=False), encoding="utf-8")
        count += 1
    return count


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--playwright", type=Path)
    parser.add_argument("--bruno", type=Path, action="append", default=[])
    args = parser.parse_args()

    args.out.mkdir(parents=True, exist_ok=True)
    tests = 0
    dropped: set = set()
    if args.playwright and args.playwright.is_dir():
        files = [p for p in args.playwright.iterdir() if p.is_file()]
        for path in files:
            if path.name.endswith("-result.json") or path.name.endswith("-container.json"):
                data = json.loads(path.read_text(encoding="utf-8"))
                drop_traces(data, dropped)
                for container_step in data.get("befores", []) + data.get("afters", []):
                    drop_traces(container_step, dropped)
                (args.out / path.name).write_text(json.dumps(data, ensure_ascii=False), encoding="utf-8")
                tests += path.name.endswith("-result.json")
        for path in files:
            if not (path.name.endswith("-result.json") or path.name.endswith("-container.json")) \
                    and path.name not in dropped and path.suffix != ".zip":
                shutil.copy2(path, args.out / path.name)
        print(f"Playwright: {tests} test results, {len(dropped)} traces left out.")
    else:
        print("Playwright: no results (the UI tests didn't run).")

    for junit in args.bruno:
        if junit.is_file():
            print(f"Bruno: {bruno_results(junit, args.out)} requests from {junit.name}.")
        else:
            print(f"Bruno: {junit} not there (the API tests didn't run).")

    if not any(args.out.iterdir()):
        print("::warning::No test results to publish.")
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
