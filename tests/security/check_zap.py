"""Checks the ZAP baseline scan's results (spec NFR-03) and summarizes them.

1. Removes every copy of the seed password and the sign-in cookie from the results folder, so no
   report or log that's kept holds a secret. They come from the SEED_PASSWORD and ZAP_COOKIE
   environment variables, never the command line.
2. Reads ZAP's JSON report and lists each finding with its risk, how many places it was seen,
   and an example address. Rules set to IGNORE in zap-rules.tsv are left out (each has a reason
   there).
3. Fails (exit 1) if any finding is high risk, comes from a rule set to FAIL in zap-rules.tsv
   (a fixed finding that must not come back), or if ZAP didn't finish. Other medium and low
   findings are warnings: they're listed, but don't fail the run.

The summary goes to standard output and, in GitHub Actions, to the job summary.
"""

import argparse
import json
import os
import sys

RISKS = {"3": "High", "2": "Medium", "1": "Low", "0": "Informational"}


def scrub(results, secrets):
    """Replaces each secret in every file under results. Returns how many copies were removed."""
    removed = 0
    for folder, _, names in os.walk(results):
        for name in names:
            path = os.path.join(folder, name)
            try:
                with open(path, "rb") as f:
                    data = f.read()
            except OSError:
                continue
            new = data
            for secret in secrets:
                needle = secret.encode("utf-8")
                count = new.count(needle)
                if count:
                    removed += count
                    new = new.replace(needle, b"[removed]")
            if new != data:
                with open(path, "wb") as f:
                    f.write(new)
    return removed


def rules_with(path, action):
    """The rule ids zap-rules.tsv sets to action (IGNORE, WARN or FAIL)."""
    ids = set()
    with open(path, encoding="utf-8") as f:
        for line in f:
            if not line.strip() or line.lstrip().startswith("#"):
                continue
            parts = line.rstrip("\n").split("\t")
            if len(parts) >= 2 and parts[1].strip().upper() == action:
                ids.add(parts[0].strip())
    return ids


def short(text, limit=110):
    text = " ".join(str(text).split())
    return text if len(text) <= limit else text[: limit - 1] + "…"


def main():
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--results", required=True)
    parser.add_argument("--rules", required=True)
    parser.add_argument("--tested", default="")
    parser.add_argument("--zap-status", type=int, default=0)
    args = parser.parse_args()

    secrets = [s for s in (os.environ.get("SEED_PASSWORD", ""), os.environ.get("ZAP_COOKIE", "")) if s]
    # The cookie header holds name=value pairs; remove each value on its own too.
    cookie = os.environ.get("ZAP_COOKIE", "")
    for part in cookie.split(";"):
        if "=" in part:
            value = part.split("=", 1)[1].strip()
            if len(value) >= 16:
                secrets.append(value)
    removed = scrub(args.results, secrets)

    lines = [f"### ZAP baseline scan{': ' + args.tested if args.tested else ''}", ""]
    problems = []

    report = os.path.join(args.results, "zap-report.json")
    alerts = []
    if not os.path.exists(report):
        problems.append(f"ZAP wrote no report (exit code {args.zap_status}). See zap-baseline.log.")
    else:
        with open(report, encoding="utf-8") as f:
            data = json.load(f)
        skip = rules_with(args.rules, "IGNORE")
        for site in data.get("site", []):
            for alert in site.get("alerts", []):
                if str(alert.get("pluginid")) in skip:
                    continue
                instances = alert.get("instances", [])
                example = instances[0].get("uri", "") if instances else ""
                alerts.append((str(alert.get("riskcode", "0")), alert.get("pluginid", ""),
                               alert.get("name") or alert.get("alert", ""),
                               int(alert.get("count", len(instances)) or 0), example))
        # ZAP's exit codes: 0 no findings, 1 a rule set to FAIL, 2 warnings only, 3 an error.
        if args.zap_status == 3:
            problems.append("ZAP reported an error during the scan. See zap-baseline.log.")

    alerts.sort(key=lambda a: (-int(a[0]), a[2]))
    must_pass = rules_with(args.rules, "FAIL")
    for a in alerts:
        if a[0] == "3":
            problems.append(f"high risk: {a[2]} (rule {a[1]}), {a[3]} place(s), e.g. {a[4]}")
        elif str(a[1]) in must_pass:
            problems.append(f"{a[2]} (rule {a[1]}, set to FAIL in zap-rules.tsv), {a[3]} place(s), e.g. {a[4]}")

    counts = {name: sum(1 for a in alerts if RISKS.get(a[0]) == name) for name in RISKS.values()}
    lines.append("| High | Medium | Low | Informational |")
    lines.append("|---|---|---|---|")
    lines.append(f"| {counts['High']} | {counts['Medium']} | {counts['Low']} | {counts['Informational']} |")
    lines.append("")
    if alerts:
        lines.append("| Risk | Finding | Rule | Places | Example |")
        lines.append("|---|---|---|---|---|")
        for risk, rule, name, count, example in alerts:
            lines.append(f"| {RISKS.get(risk, risk)} | {short(name, 70)} | {rule} | {count} | {short(example)} |")
        lines.append("")
    lines.append("High-risk findings fail the run (NFR-03), and so do rules set to FAIL in `zap-rules.tsv`. "
                 "Other medium and low ones are warnings: fix them, "
                 "or ignore the rule in `tests/security/zap-rules.tsv` with a reason. "
                 "The HTML and JSON reports are in the run's artifacts.")
    lines.append("")
    if removed:
        lines.append(f"Removed {removed} copies of the password or sign-in cookie from the results before saving them.")
        lines.append("")
    if problems:
        lines.append("**Result: failed.**")
        lines.append("")
        lines.extend(f"- {p}" for p in problems)
    else:
        lines.append("**Result: passed.**")
    text = "\n".join(lines) + "\n"

    print(text)
    summary = os.environ.get("GITHUB_STEP_SUMMARY")
    if summary:
        with open(summary, "a", encoding="utf-8") as f:
            f.write(text)
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
