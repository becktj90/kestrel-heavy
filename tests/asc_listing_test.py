#!/usr/bin/env python3
"""Unit tests for tools/asc/asc_listing.py. Mocks App Store Connect HTTP; never calls the live API or uses secrets."""
import contextlib
import io
import os
import sys
import unittest
from unittest.mock import patch

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
sys.path.insert(0, os.path.join(ROOT, "tools/asc"))

import asc_listing as al  # noqa: E402
import asc_version as av  # noqa: E402


class FakeAPI:
    def __init__(self):
        self.calls = []

    def req(self, method, path, body=None, ok_missing=False):
        self.calls.append((method, path, body))
        if method == "GET" and path.endswith("/appStoreReviewDetail"):
            return {"data": {"id": "review-1"}}
        if method == "GET" and ok_missing:
            return None
        return {"data": {}}

    def get(self, path, **q):
        self.calls.append(("GET", path, None))
        if path.endswith("/ageRatingDeclaration"):
            return {"data": {"id": "age-1", "attributes": {}}}
        if path.endswith("/appStoreVersionLocalizations"):
            return {"data": [{"id": "loc-1", "attributes": {"locale": al.CFG["locale"]}}]}
        return {"data": {"id": "x-1"}}

    def all_pages(self, path, **q):
        self.calls.append(("GET", path, None))
        if path.endswith("/appPricePoints"):
            return [{"id": "pp-1", "attributes": {"customerPrice": al.CFG["price"]["customerPrice"]}}], []
        return [], []


def run_apply(version_string):
    fake, uploads, out = FakeAPI(), [], io.StringIO()
    app = {"id": "app-1", "attributes": {"contentRightsDeclaration": "set"}}
    ver = {"id": "ver-1", "attributes": {"versionString": version_string}}
    with patch.multiple(al, req=fake.req, get=fake.get, all_pages=fake.all_pages,
                        read_all=lambda a: ({"id": "info-1"}, {"id": "il-1"}, ver),
                        upload_set=lambda *a: uploads.append(a)), contextlib.redirect_stdout(out):
        code = 0
        try:
            al.apply(app)
        except SystemExit as e:
            code = e.code
    writes = [(m, p) for m, p, _ in fake.calls if m != "GET"]
    return code, writes, uploads, out.getvalue()


class VersionGuardTests(unittest.TestCase):
    def test_listing_version_matches_managed_version(self):
        self.assertEqual(al.CFG["version"]["versionString"], av.VERSION)

    def test_mismatched_editable_version_is_not_written(self):
        code, writes, uploads, out = run_apply("9.9.9")
        self.assertEqual(code, 1)
        self.assertIn("9.9.9", out)
        self.assertIn(al.CFG["version"]["versionString"], out)
        self.assertEqual([p for _, p in writes if "appStoreVersion" in p or "appStoreReviewDetails" in p], [])
        self.assertEqual(uploads, [])
        # steps outside the version block still run
        self.assertIn(("PATCH", "/v1/appInfoLocalizations/il-1"), writes)
        self.assertIn(("POST", "/v1/appPriceSchedules"), writes)

    def test_matching_editable_version_is_written(self):
        code, writes, uploads, _ = run_apply(al.CFG["version"]["versionString"])
        self.assertEqual(code, 0)
        self.assertIn(("PATCH", "/v1/appStoreVersions/ver-1"), writes)
        self.assertIn(("PATCH", "/v1/appStoreVersionLocalizations/loc-1"), writes)
        self.assertIn(("PATCH", "/v1/appStoreReviewDetails/review-1"), writes)
        self.assertEqual(len(uploads), len(al.CFG["screenshots"]))


if __name__ == "__main__":
    unittest.main()
