#!/usr/bin/env python3
"""Remove secrets from test reports before they are uploaded or published (spec CI-13).

The repository is public, so anyone signed in to GitHub can download a run's artifacts, and
the Allure report is published on GitHub Pages. Playwright traces record what a test types
(including a password at sign-in) and every request's headers and bodies, so a report can
carry the seed password, the test-hooks key, sign-in cookies and API tokens.

For every file under the given folders, including the files inside zip archives (Playwright
traces are zips, and the HTML report embeds them), this replaces:

  - each secret named with --secret (an environment variable), as typed and as it appears
    URL-encoded, JSON-escaped or HTML-escaped;
  - the values of Authorization, Cookie, Set-Cookie and X-Test-Key headers, and saved cookies,
    in trace and HAR records;
  - the value typed into any password field in a trace;
  - anything shaped like a JSON Web Token (the API's access tokens).

Then it scans everything again and exits 1 if any of that is left. The workflow uploads and
publishes nothing unless this step passed. Values are never printed, only counts.

Usage: scrub-test-reports.py --secret SEED_PASSWORD --secret TEST_HOOKS_KEY DIR [DIR ...]
       scrub-test-reports.py --check-only ...   (scan only; for testing)
"""
from __future__ import annotations

import argparse
import base64
import binascii
import html
import io
import json
import os
import re
import sys
import urllib.parse
import zipfile
from collections import Counter
from pathlib import Path

REDACTED = "[REDACTED]"
SENSITIVE_HEADERS = {"authorization", "cookie", "set-cookie", "x-test-key", "proxy-authorization"}
EMBEDDED_ZIP = re.compile(rb"(data:application/zip;base64,)([A-Za-z0-9+/=]+)")
JWT = re.compile(rb"eyJ[A-Za-z0-9_-]{8,}\.eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]*")
# Files that are never text: left byte-for-byte alone (a secret can't be read back out of them).
BINARY = {".png", ".jpg", ".jpeg", ".webp", ".gif", ".webm", ".mp4", ".woff", ".woff2", ".ttf", ".ico"}
# Trace and HAR records, one JSON value per line or one per file.
STRUCTURED = {".trace", ".network", ".har", ".stacks"}


def variants(secret: str) -> list[bytes]:
    forms = {
        secret,
        urllib.parse.quote(secret, safe=""),
        urllib.parse.quote_plus(secret),
        json.dumps(secret)[1:-1],
        html.escape(secret),
        html.escape(secret, quote=False),
    }
    return sorted((f.encode() for f in forms if f), key=len, reverse=True)


class Scrubber:
    def __init__(self, secrets: dict[str, str]):
        self.secrets = {name: variants(value) for name, value in secrets.items()}
        self.changed = Counter()
        self.left = Counter()

    # ---- structured records -------------------------------------------------------------
    def _redact_obj(self, obj):
        """Walk a trace/HAR record, blanking header, cookie and password-field values."""
        if isinstance(obj, dict):
            name = obj.get("name")
            if isinstance(name, str) and name.lower() in SENSITIVE_HEADERS and isinstance(obj.get("value"), str):
                if obj["value"] not in ("", REDACTED):
                    obj["value"] = REDACTED
                    self.changed["header values"] += 1
            if isinstance(obj.get("cookies"), list):
                for cookie in obj["cookies"]:
                    if isinstance(cookie, dict) and cookie.get("value") not in (None, "", REDACTED):
                        cookie["value"] = REDACTED
                        self.changed["saved cookies"] += 1
            if obj.get("method") in ("fill", "type", "pressSequentially") and isinstance(obj.get("params"), dict):
                params = obj["params"]
                target = json.dumps(params.get("selector", "")) + json.dumps(params.get("locator", ""))
                if re.search(r"(?i)password", target):
                    for key in ("value", "text"):
                        if params.get(key) not in (None, "", REDACTED):
                            params[key] = REDACTED
                            self.changed["password fields"] += 1
            for value in obj.values():
                self._redact_obj(value)
        elif isinstance(obj, list):
            for item in obj:
                self._redact_obj(item)

    def _check_obj(self, obj):
        if isinstance(obj, dict):
            name = obj.get("name")
            if isinstance(name, str) and name.lower() in SENSITIVE_HEADERS and obj.get("value") not in (None, "", REDACTED):
                self.left["header values"] += 1
            if isinstance(obj.get("cookies"), list):
                self.left["saved cookies"] += sum(
                    1 for c in obj["cookies"] if isinstance(c, dict) and c.get("value") not in (None, "", REDACTED))
            if obj.get("method") in ("fill", "type", "pressSequentially") and isinstance(obj.get("params"), dict):
                params = obj["params"]
                target = json.dumps(params.get("selector", "")) + json.dumps(params.get("locator", ""))
                if re.search(r"(?i)password", target):
                    self.left["password fields"] += sum(
                        1 for k in ("value", "text") if params.get(k) not in (None, "", REDACTED))
            for value in obj.values():
                self._check_obj(value)
        elif isinstance(obj, list):
            for item in obj:
                self._check_obj(item)

    def _structured(self, data: bytes, fix: bool) -> bytes:
        text = data.decode("utf-8", "surrogateescape")
        lines = text.split("\n")
        whole = None
        try:
            whole = json.loads(text) if len(lines) <= 2 else None
        except json.JSONDecodeError:
            whole = None
        if whole is not None:
            if fix:
                self._redact_obj(whole)
                return json.dumps(whole, ensure_ascii=False).encode("utf-8", "surrogateescape")
            self._check_obj(whole)
            return data
        out = []
        for line in lines:
            try:
                record = json.loads(line)
            except json.JSONDecodeError:
                out.append(line)
                continue
            if fix:
                self._redact_obj(record)
                out.append(json.dumps(record, ensure_ascii=False))
            else:
                self._check_obj(record)
                out.append(line)
        return "\n".join(out).encode("utf-8", "surrogateescape") if fix else data

    # ---- any file -----------------------------------------------------------------------
    def content(self, name: str, data: bytes, fix: bool) -> bytes:
        suffix = Path(name).suffix.lower()
        if suffix == ".zip" or data[:4] == b"PK\x03\x04":
            return self.archive(data, fix)
        if suffix in BINARY:
            return data
        if suffix in STRUCTURED:
            data = self._structured(data, fix)
        if EMBEDDED_ZIP.search(data):
            data = EMBEDDED_ZIP.sub(lambda m: self._embedded(m, fix), data)
        for secret, forms in self.secrets.items():
            for form in forms:
                count = data.count(form)
                if count:
                    if fix:
                        data = data.replace(form, REDACTED.encode())
                        self.changed[secret] += count
                    else:
                        self.left[secret] += count
        tokens = len(JWT.findall(data))
        if tokens:
            if fix:
                data = JWT.sub(REDACTED.encode(), data)
                self.changed["access tokens"] += tokens
            else:
                self.left["access tokens"] += tokens
        return data

    def _embedded(self, match: re.Match, fix: bool) -> bytes:
        """A zip inlined as a base64 data URL (Playwright's HTML report keeps its data that way)."""
        try:
            inner = base64.b64decode(match.group(2), validate=True)
        except (binascii.Error, ValueError):
            return match.group(0)
        new = self.archive(inner, fix)
        return match.group(1) + base64.b64encode(new) if fix else match.group(0)

    def archive(self, data: bytes, fix: bool) -> bytes:
        try:
            source = zipfile.ZipFile(io.BytesIO(data))
        except zipfile.BadZipFile:
            return data
        if not fix:
            for info in source.infolist():
                self.content(info.filename, source.read(info), fix=False)
            return data
        buffer = io.BytesIO()
        with zipfile.ZipFile(buffer, "w") as target:
            for info in source.infolist():
                target.writestr(info, self.content(info.filename, source.read(info), fix=True))
        return buffer.getvalue()

    def walk(self, root: Path, fix: bool) -> int:
        files = 0
        for path in sorted(p for p in root.rglob("*") if p.is_file() and not p.is_symlink()):
            files += 1
            data = path.read_bytes()
            new = self.content(path.name, data, fix)
            if fix and new != data:
                path.write_bytes(new)
        return files


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--secret", action="append", default=[], metavar="ENV_VAR",
                        help="an environment variable holding a secret to remove (repeatable)")
    parser.add_argument("--check-only", action="store_true", help="scan without changing anything")
    parser.add_argument("dirs", nargs="+", type=Path)
    args = parser.parse_args()

    secrets = {}
    for name in args.secret:
        value = os.environ.get(name, "")
        if not value:
            print(f"::error::{name} is empty, so it can't be removed from the reports.")
            return 2
        if len(value) < 6:
            print(f"::error::{name} is shorter than 6 characters; replacing it would mangle the reports.")
            return 2
        secrets[name] = value

    scrubber = Scrubber(secrets)
    roots = [d for d in args.dirs if d.is_dir()]
    for missing in sorted(set(args.dirs) - set(roots)):
        print(f"Skipped {missing}: not there.")

    files = 0
    if not args.check_only:
        for root in roots:
            files += scrubber.walk(root, fix=True)
        removed = ", ".join(f"{n} {k}" for k, n in sorted(scrubber.changed.items())) or "nothing"
        print(f"Scrubbed {files} files in {len(roots)} folders. Removed: {removed}.")

    for root in roots:
        scrubber.walk(root, fix=False)
    left = +scrubber.left  # drops zero counts
    if left:
        left = ", ".join(f"{n} {k}" for k, n in sorted(left.items()))
        print(f"::error::Secrets are still in the reports after scrubbing: {left}. Nothing may be uploaded.")
        return 1
    print("Checked: no secrets, sign-in cookies, auth headers or access tokens left.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
