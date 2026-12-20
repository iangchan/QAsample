#!/usr/bin/env python3
"""Checks the load test results against their targets and writes a summary.

  check_results.py --list contract-list.jtl --creates concurrent-creates.jtl [options]

The contract list (NFR-01): p95 under --p95-ms and errors under --max-error-pct, counting only
the "list:" requests after the first --skip-seconds (the ramp-up, while users are still starting).
Every sign-in must also succeed, or the users had no token and the numbers mean nothing.

Simultaneous creates (CT-01): every create got 201, there were --expected-creates of them, and no
two got the same reference number.

The summary goes to stdout and, in GitHub Actions, to the job summary. Exits 1 if a check fails.
"""
import argparse
import csv
import math
import os
import sys
from collections import Counter, defaultdict


def read(path):
    with open(path, newline="", encoding="utf-8") as f:
        return list(csv.DictReader(f))


def p95(values):
    """Nearest-rank 95th percentile."""
    ordered = sorted(values)
    return ordered[max(0, math.ceil(0.95 * len(ordered)) - 1)]


def ok(row):
    return row["success"] == "true"


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--list", help="contract-list results (CSV .jtl); required except with --precheck")
    parser.add_argument("--creates", help="concurrent-creates results (CSV .jtl)")
    parser.add_argument("--skip-seconds", type=float, default=60)
    parser.add_argument("--p95-ms", type=float, default=300)
    parser.add_argument("--max-error-pct", type=float, default=1)
    parser.add_argument("--expected-creates", type=int)
    parser.add_argument("--tested", default="", help="what was tested, for the summary")
    parser.add_argument("--precheck", action="store_true",
                        help="only check the warm-up worked: every sign-in, and most list requests")
    args = parser.parse_args()

    if args.precheck:
        # Before the load: the smoke check (--creates: sign-in and one create) or the warm-up
        # (--list: sign-ins and list requests). Either failing stops the run early.
        problems, notes = [], []
        for path, kind in ((args.creates, "create contract"), (args.list, "list:")):
            if not path:
                continue
            rows = read(path)
            sign_ins = [r for r in rows if r["label"] == "sign in"]
            requests = [r for r in rows if r["label"].startswith(kind)]
            failed = [r for r in requests if not ok(r)]
            if not sign_ins or not all(ok(r) for r in sign_ins):
                codes = Counter(r["responseCode"] for r in sign_ins if not ok(r))
                problems.append(f"{sum(ok(r) for r in sign_ins)} of {len(sign_ins)} sign-ins succeeded"
                                + (f" (codes: {dict(codes)})" if codes else ""))
            # Creates must all succeed and return a number; list requests mostly.
            too_many = failed if kind == "create contract" else (len(failed) > len(requests) / 2)
            unnumbered = [r for r in requests if ok(r) and kind == "create contract" and not r.get("referenceNumber")]
            if not requests or too_many or unnumbered:
                codes = Counter(r["responseCode"] for r in failed)
                problems.append(f"{len(failed)} of {len(requests)} '{kind.rstrip(':')}' requests failed"
                                + (f" (codes: {dict(codes.most_common(5))})" if codes else "")
                                + (f", {len(unnumbered)} without a reference number" if unnumbered else ""))
            notes.append(f"{len(sign_ins)} sign-ins and {len(requests)} '{kind.rstrip(':')}' requests, {len(failed)} failed")
        if problems:
            print("Stopping before the load test: " + "; ".join(problems) + ".")
            return 1
        print("OK: " + "; ".join(notes) + ".")
        return 0

    if not args.list:
        parser.error("--list is required")

    failures = []
    out = ["### Load tests" + (f" on {args.tested}" if args.tested else ""), ""]

    # --- Contract list (NFR-01) ---
    rows = read(args.list)
    sign_ins = [r for r in rows if r["label"] == "sign in"]
    if not sign_ins or not all(ok(r) for r in sign_ins):
        failures.append(f"sign-in: {sum(ok(r) for r in sign_ins)} of {len(sign_ins)} succeeded")

    listed = [r for r in rows if r["label"].startswith("list:")]
    if not listed:
        failures.append("contract list: no list requests were recorded")
    else:
        start = min(int(r["timeStamp"]) for r in listed)
        measured = [r for r in listed if int(r["timeStamp"]) >= start + args.skip_seconds * 1000]
        if not measured:
            failures.append("contract list: nothing was recorded after the ramp-up")
        else:
            elapsed = [int(r["elapsed"]) for r in measured]
            errors = sum(not ok(r) for r in measured)
            error_pct = 100 * errors / len(measured)
            span = (max(int(r["timeStamp"]) for r in measured) - min(int(r["timeStamp"]) for r in measured)) / 1000
            overall_p95 = p95(elapsed)
            p95_ok = overall_p95 < args.p95_ms
            err_ok = error_pct < args.max_error_pct
            if not p95_ok:
                failures.append(f"contract list: p95 {overall_p95} ms, target under {args.p95_ms:g} ms")
            if not err_ok:
                failures.append(f"contract list: {error_pct:.2f}% errors, target under {args.max_error_pct:g}%")

            out += [
                f"**Contract list (NFR-01):** {len(measured)} requests in {span:.0f} s after a "
                f"{args.skip_seconds:g} s ramp-up, about {len(measured) / span if span else 0:.0f} a second.",
                "",
                "| | Result | Target | |",
                "|---|---|---|---|",
                f"| p95 | {overall_p95} ms | under {args.p95_ms:g} ms | {'✅' if p95_ok else '❌'} |",
                f"| Errors | {errors} ({error_pct:.2f}%) | under {args.max_error_pct:g}% | {'✅' if err_ok else '❌'} |",
                "",
                "| Request | Count | Median | p95 | Max | Errors |",
                "|---|---|---|---|---|---|",
            ]
            by_label = defaultdict(list)
            for r in measured:
                by_label[r["label"]].append(r)
            for label in sorted(by_label):
                group = by_label[label]
                times = sorted(int(r["elapsed"]) for r in group)
                out.append(
                    f"| {label.removeprefix('list: ')} | {len(group)} | {times[len(times) // 2]} ms "
                    f"| {p95(times)} ms | {times[-1]} ms | {sum(not ok(r) for r in group)} |"
                )
            # JMeter's assertion messages span several lines: one line each, kept short.
            messages = Counter(
                " ".join(f"{r['responseCode']} {r['failureMessage'] or r['responseMessage']}".split())[:150]
                for r in measured if not ok(r)
            )
            if messages:
                out += ["", "Errors seen:", ""]
                out += [f"- {count} × {message}" for message, count in messages.most_common(10)]
            out.append("")

    # --- Simultaneous creates (CT-01) ---
    if args.creates:
        rows = read(args.creates)
        creates = [r for r in rows if r["label"] == "create contract"]
        created = [r for r in creates if ok(r)]
        numbers = [r.get("referenceNumber", "") for r in created]
        repeated = sorted(n for n, c in Counter(numbers).items() if c > 1)
        missing = sum(1 for n in numbers if not n)
        checks = [
            ("Every create succeeded", len(created) == len(creates) and len(creates) > 0,
             f"{len(created)} of {len(creates)}"),
            ("No reference number repeated", not repeated and not missing,
             f"{len(set(numbers))} different numbers" + (f"; repeated: {', '.join(repeated[:10])}" if repeated else "")
             + (f"; {missing} without a number" if missing else "")),
        ]
        if args.expected_creates is not None:
            checks.insert(0, ("All creates were sent", len(creates) == args.expected_creates,
                              f"{len(creates)} of {args.expected_creates}"))
        out += ["**Simultaneous creates (CT-01):**", "", "| Check | Result | |", "|---|---|---|"]
        for name, passed, detail in checks:
            out.append(f"| {name} | {detail} | {'✅' if passed else '❌'} |")
            if not passed:
                failures.append(f"simultaneous creates: {name.lower()} ({detail})")
        if creates:
            times = sorted(int(r["elapsed"]) for r in creates)
            out += ["", f"Create times: median {times[len(times) // 2]} ms, slowest {times[-1]} ms.", ""]

    out.append("**Result: passed.**" if not failures else "**Result: failed.**\n\n" + "\n".join(f"- {f}" for f in failures))
    text = "\n".join(out) + "\n"
    print(text)
    summary = os.environ.get("GITHUB_STEP_SUMMARY")
    if summary:
        with open(summary, "a", encoding="utf-8") as f:
            f.write(text)
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
