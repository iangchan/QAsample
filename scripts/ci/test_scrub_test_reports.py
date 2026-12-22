#!/usr/bin/env python3
"""Tests for scrub-test-reports.py: a made-up report holding every kind of secret it must remove.

Run: python3 -I scripts/ci/test_scrub_test_reports.py   (CI runs it in the build job)
"""
import base64
import io
import json
import os
import subprocess
import sys
import tempfile
import unittest
import urllib.parse
import zipfile
from pathlib import Path

SCRIPT = Path(__file__).with_name("scrub-test-reports.py")
# Made-up values, built at run time so the secret scan (gitleaks, CI-10) doesn't take them for
# real ones in the source.
PASSWORD = "-".join(["Fake", "Pass word&1<2>\"q\""])  # needs URL, JSON and HTML escaping
HOOKS_KEY = "-".join(["fake", "hooks", "key", "0123456789"])
TOKEN = ".".join(base64.urlsafe_b64encode(part).decode().rstrip("=")
                 for part in (b'{"alg":"HS256"}', b'{"sub":"author1"}', b"made-up-signature"))
COOKIE = ".AspNetCore.Identity.Application=" + "CfDJ8" + "fakecookievalue"


def trace_zip() -> bytes:
    """A trace in Playwright's format: action records, network records and a resource body."""
    actions = [
        {"type": "context-options", "options": {"storageState": {"cookies": [{"name": "auth", "value": COOKIE}]}}},
        {"type": "before", "method": "fill", "params": {"selector": "internal:label=\"Password\"i", "value": "typed-value-xyz"}},
        {"type": "before", "method": "fill", "params": {"selector": "internal:label=\"User name\"i", "value": "author1"}},
    ]
    network = [
        {"type": "resource-snapshot", "snapshot": {"request": {"url": "https://qa/api/v1/test/reset", "headers": [
            {"name": "X-Test-Key", "value": HOOKS_KEY},
            {"name": "Authorization", "value": "Bearer " + TOKEN},
            {"name": "Cookie", "value": COOKIE},
            {"name": "Accept", "value": "application/json"},
        ]}, "response": {"headers": [{"name": "Set-Cookie", "value": COOKIE + "; path=/"}]}}},
    ]
    buffer = io.BytesIO()
    with zipfile.ZipFile(buffer, "w") as z:
        z.writestr("trace.trace", "\n".join(json.dumps(a) for a in actions))
        z.writestr("trace.network", "\n".join(json.dumps(n) for n in network))
        z.writestr("resources/form-body.dat", "UserName=author1&Password=" + urllib.parse.quote_plus(PASSWORD))
        z.writestr("resources/token.json", json.dumps({"accessToken": TOKEN}))
        z.writestr("resources/shot.png", b"\x89PNG\r\n\x1a\n" + b"\x00" * 32)
    return buffer.getvalue()


def build_report(root: Path) -> None:
    (root / "test-results" / "a-test-retry1").mkdir(parents=True)
    (root / "test-results" / "a-test-retry1" / "trace.zip").write_bytes(trace_zip())
    (root / "playwright-report" / "data").mkdir(parents=True)
    (root / "playwright-report" / "data" / "abc.zip").write_bytes(trace_zip())
    embedded = base64.b64encode(trace_zip()).decode()
    (root / "playwright-report" / "index.html").write_text(
        f"<script>window.playwrightReportBase64 = \"data:application/zip;base64,{embedded}\";</script>")
    (root / "allure-results").mkdir()
    (root / "allure-results" / "x-result.json").write_text(json.dumps({
        "name": "signs in", "steps": [{"name": f"Fill \"{PASSWORD}\" getByLabel('Password')"}]}))
    (root / "zap.html").write_text("<td>" + PASSWORD.replace("&", "&amp;").replace("<", "&lt;").replace(">", "&gt;").replace('"', "&quot;") + "</td>")


def run(root: Path, *extra: str) -> subprocess.CompletedProcess:
    env = dict(os.environ, SEED_PASSWORD=PASSWORD, TEST_HOOKS_KEY=HOOKS_KEY)
    return subprocess.run([sys.executable, "-I", str(SCRIPT), "--secret", "SEED_PASSWORD", "--secret", "TEST_HOOKS_KEY",
                           *extra, str(root)], env=env, capture_output=True, text=True)


def every_byte(root: Path) -> bytes:
    """All content, with zips (and base64-embedded zips) opened, for searching."""
    def expand(data: bytes) -> bytes:
        out = data
        if data[:4] == b"PK\x03\x04":
            z = zipfile.ZipFile(io.BytesIO(data))
            out += b"".join(expand(z.read(n)) for n in z.namelist())
        marker = b"data:application/zip;base64,"
        if marker in data:
            encoded = data.split(marker, 1)[1].split(b'"', 1)[0]
            out += expand(base64.b64decode(encoded))
        return out
    return b"".join(expand(p.read_bytes()) for p in root.rglob("*") if p.is_file())


class ScrubTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.root = Path(self.tmp.name)
        build_report(self.root)

    def tearDown(self):
        self.tmp.cleanup()

    def test_check_only_finds_every_kind(self):
        result = run(self.root, "--check-only")
        self.assertEqual(result.returncode, 1, result.stdout)
        for kind in ("SEED_PASSWORD", "TEST_HOOKS_KEY", "access tokens", "header values", "saved cookies", "password fields"):
            self.assertIn(kind, result.stdout)
        self.assertNotIn(PASSWORD, result.stdout + result.stderr)
        self.assertNotIn(HOOKS_KEY, result.stdout + result.stderr)

    def test_scrub_removes_everything(self):
        result = run(self.root)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        content = every_byte(self.root)
        for secret in (PASSWORD, urllib.parse.quote_plus(PASSWORD), json.dumps(PASSWORD)[1:-1], HOOKS_KEY, TOKEN,
                       "CfDJ8fakecookievalue", "typed-value-xyz"):
            self.assertNotIn(secret.encode(), content, f"left: {secret[:6]}...")
        self.assertNotIn(b"&lt;2&gt;", content)  # the HTML-escaped password
        # What isn't secret stays, and the archives still open.
        self.assertIn(b"author1", content)
        self.assertIn(b"application/json", content)
        self.assertIn(b"\x89PNG", content)
        self.assertEqual(run(self.root, "--check-only").returncode, 0)

    def test_refuses_an_empty_secret(self):
        env = dict(os.environ, SEED_PASSWORD="")
        result = subprocess.run([sys.executable, "-I", str(SCRIPT), "--secret", "SEED_PASSWORD", str(self.root)],
                                env=env, capture_output=True, text=True)
        self.assertEqual(result.returncode, 2)


if __name__ == "__main__":
    unittest.main(verbosity=2)
