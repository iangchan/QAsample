#!/usr/bin/env python3
"""Unit-test coverage summary and floors (spec CI-11, NFR-07).

Usage: coverage.py <cobertura.xml> <Assembly>=<line%>/<branch%> [...]

Reads the Cobertura report the unit tests write, prints line and branch coverage for every
assembly (as a Markdown table, also appended to the GitHub job summary when there is one),
and exits 1 if an assembly given a floor is below it or missing from the report. Assemblies
without a floor are shown but never fail: Web and Infrastructure are mostly covered by the
API and UI suites, which this report doesn't measure.

Example: coverage.py coverage.cobertura.xml ContractDemo.Domain=95/88 ContractDemo.Application=80/72
"""

import os
import sys
import xml.etree.ElementTree as ET


def parse_floor(arg):
    try:
        name, rates = arg.split("=", 1)
        line, branch = rates.split("/", 1)
        return name, float(line), float(branch)
    except ValueError:
        sys.exit(f"coverage.py: can't read floor {arg!r}; expected <Assembly>=<line%>/<branch%>")


def percent(element, counted):
    """The report's root carries counts: lines-covered/lines-valid, branches-covered/branches-valid."""
    covered = int(element.get(f"{counted}-covered", 0))
    valid = int(element.get(f"{counted}-valid", 0))
    if valid == 0:
        return None
    return 100.0 * covered / valid


def rate(element, kind):
    """Package elements carry only a rate attribute, not counts."""
    value = element.get(f"{kind}-rate")
    return None if value is None else 100.0 * float(value)


def fmt(value):
    return "n/a" if value is None else f"{value:.1f}%"


def main():
    if len(sys.argv) < 2:
        sys.exit(__doc__)
    report = sys.argv[1]
    floors = {name: (line, branch) for name, line, branch in map(parse_floor, sys.argv[2:])}

    root = ET.parse(report).getroot()
    packages = {p.get("name"): (rate(p, "line"), rate(p, "branch")) for p in root.iter("package")}

    rows = []
    failures = []
    for name in sorted(packages.keys() | floors.keys()):
        line, branch = packages.get(name, (None, None))
        if name not in floors:
            rows.append(f"| {name} | {fmt(line)} | {fmt(branch)} | none | |")
            continue
        min_line, min_branch = floors[name]
        problems = []
        if name not in packages:
            problems.append("missing from the report")
        else:
            if line is None or line < min_line:
                problems.append(f"lines {fmt(line)} < {min_line:g}%")
            if branch is None or branch < min_branch:
                problems.append(f"branches {fmt(branch)} < {min_branch:g}%")
        result = "❌ " + "; ".join(problems) if problems else "✅"
        failures += [f"{name}: {p}" for p in problems]
        rows.append(f"| {name} | {fmt(line)} | {fmt(branch)} | {min_line:g}% / {min_branch:g}% | {result} |")

    total = f"| **All assemblies** | {fmt(percent(root, 'lines'))} | {fmt(percent(root, 'branches'))} | | |"
    table = "\n".join([
        "### Unit test coverage",
        "",
        "| Assembly | Lines | Branches | Floor (lines / branches) | |",
        "|---|---|---|---|---|",
        *rows,
        total,
        "",
        "Web and Infrastructure have no floor: the API and UI suites cover them, and this report "
        "only measures the unit tests.",
        "",
    ])
    print(table)

    summary = os.environ.get("GITHUB_STEP_SUMMARY")
    if summary:
        with open(summary, "a", encoding="utf-8") as f:
            f.write(table + "\n")

    for failure in failures:
        print(f"::error title=Coverage below its floor::{failure}")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
