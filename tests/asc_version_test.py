#!/usr/bin/env python3
"""Unit tests for tools/asc/asc_version.py. Mocks App Store Connect HTTP; never calls the live API or uses secrets."""
import os
import sys
import unittest
from unittest.mock import patch

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
sys.path.insert(0, os.path.join(ROOT, "tools/asc"))

import asc_version as av  # noqa: E402


APP = {"id": "app-1"}


def version(vid, string, state, release="MANUAL", copyright=None, state_key="appStoreState"):
    attrs = {"versionString": string, state_key: state, "releaseType": release}
    if copyright:
        attrs["copyright"] = copyright
    return {"id": vid, "type": "appStoreVersions", "attributes": attrs}


def build(bid, number, state):
    return {"id": bid, "type": "builds", "attributes": {"version": number, "processingState": state, "uploadedDate": "2026-12-04T00:00:00Z"}}


class FakeAPI:
    def __init__(self, versions=None, builds=None, groups=None, locs=None, beta_locs=None, details=None):
        self.versions = list(versions or [])
        self.builds = list(builds or [])
        self.groups = list(groups or [])
        self.locs = list(locs or [])
        self.beta_locs = list(beta_locs or [])
        self.details = details or {"internalBuildState": "ACTIVE", "externalBuildState": "READY"}
        self.calls = []

    def all_pages(self, path, **q):
        self.calls.append(("all_pages", path, q))
        if path.endswith("/appStoreVersions"):
            return list(self.versions), []
        if path.startswith("/v1/builds") and "beta" not in path:
            return list(self.builds), []
        if path == "/v1/betaGroups":
            return list(self.groups), []
        raise AssertionError(f"unexpected all_pages {path} {q}")

    def get(self, path, **q):
        self.calls.append(("get", path, q))
        if "/appStoreVersionLocalizations" in path:
            return {"data": list(self.locs)}
        if "/buildBetaDetail" in path:
            return {"data": {"attributes": dict(self.details)}}
        if "/betaBuildLocalizations" in path:
            return {"data": list(self.beta_locs)}
        if "/betaGroups" in path:
            raise AssertionError("GET /v1/builds/{id}/betaGroups is not a supported endpoint")
        raise AssertionError(f"unexpected get {path} {q}")

    def req(self, method, path, body=None, ok_missing=False):
        self.calls.append(("req", method, path, body))
        if method == "GET" and path.endswith("/relationships/build"):
            return {"data": None}
        if method == "POST" and path == "/v1/appStoreVersions":
            created = version("v-new", av.VERSION, "PREPARE_FOR_SUBMISSION", release=body["data"]["attributes"]["releaseType"])
            self.versions.append(created)
            return {"data": created}
        if method == "PATCH" and path.startswith("/v1/appStoreVersions/") and "Localization" not in path:
            vid = path.rsplit("/", 1)[-1]
            for v in self.versions:
                if v["id"] == vid:
                    v["attributes"].update(body["data"]["attributes"])
                    return {"data": v}
        if method in {"PATCH", "POST"} and "Localization" in path:
            return {"data": {"id": "loc-1"}}
        if ok_missing:
            return None
        raise AssertionError(f"unexpected req {method} {path} {body}")


def bind(fake):
    return patch.multiple(av, all_pages=fake.all_pages, get=fake.get, req=fake.req, show=lambda *a, **k: None)


class VersionsTests(unittest.TestCase):
    def test_versions_uses_all_pages(self):
        page1 = version("v1", "1.0.0", "READY_FOR_SALE")
        later = version("v21", av.VERSION, "PREPARE_FOR_SUBMISSION")
        fake = FakeAPI(versions=[page1] + [version(f"v{i}", f"1.0.{i}", "REPLACED") for i in range(2, 21)] + [later])
        with bind(fake):
            vs = av.versions("app-1")
        self.assertEqual(vs[-1]["id"], "v21")
        self.assertTrue(any(c[0] == "all_pages" and c[1].endswith("/appStoreVersions") for c in fake.calls))
        self.assertFalse(any(c[0] == "get" and "appStoreVersions" in str(c[1]) for c in fake.calls))

    def test_v_state_prefers_app_store_state_then_version_state(self):
        self.assertEqual(av.v_state(version("v", "2.1.0", "READY_FOR_SALE")), "READY_FOR_SALE")
        self.assertEqual(av.v_state(version("v", "2.1.0", "PREPARE_FOR_SUBMISSION", state_key="appVersionState")),
                         "PREPARE_FOR_SUBMISSION")


class CreateTests(unittest.TestCase):
    def test_existing_after_approval_is_patched_to_manual(self):
        existing = version("v210", av.VERSION, "PREPARE_FOR_SUBMISSION", release="AFTER_APPROVAL")
        fake = FakeAPI(versions=[existing], locs=[{"id": "loc-en", "attributes": {"locale": av.LOCALE, "whatsNew": "old"}}])
        with bind(fake), patch.object(av, "read", lambda app: None):
            av.create(APP)
        patches = [c for c in fake.calls if c[0] == "req" and c[1] == "PATCH" and c[2] == "/v1/appStoreVersions/v210"]
        self.assertEqual(len(patches), 1)
        self.assertEqual(patches[0][3]["data"]["attributes"]["releaseType"], "MANUAL")
        self.assertEqual(existing["attributes"]["releaseType"], "MANUAL")

    def test_live_version_is_not_updated(self):
        live = version("v210", av.VERSION, "READY_FOR_SALE", release="MANUAL")
        fake = FakeAPI(versions=[live], locs=[{"id": "loc-en", "attributes": {"locale": av.LOCALE}}])
        with bind(fake), patch.object(av, "read", lambda app: None):
            with self.assertRaises(SystemExit) as ctx:
                av.create(APP)
        self.assertIn("READY_FOR_SALE", str(ctx.exception))
        self.assertFalse(any(c[0] == "req" and c[1] in {"PATCH", "POST"} and "Localization" in str(c[2]) for c in fake.calls))

    def test_create_uses_later_page_version_instead_of_duplicating(self):
        existing = version("v-late", av.VERSION, "PREPARE_FOR_SUBMISSION")
        fake = FakeAPI(versions=[version("v1", "2.0.0", "READY_FOR_SALE")] + [existing],
                       locs=[{"id": "loc-en", "attributes": {"locale": av.LOCALE, "whatsNew": "old"}}])
        with bind(fake), patch.object(av, "read", lambda app: None):
            av.create(APP)
        self.assertFalse(any(c[0] == "req" and c[1] == "POST" and c[2] == "/v1/appStoreVersions" for c in fake.calls))
        self.assertTrue(any(c[0] == "req" and c[1] == "PATCH" and "Localization" in c[2] for c in fake.calls))


class ReadTests(unittest.TestCase):
    def test_read_lists_beta_groups_by_filter_not_build_subresource(self):
        fake = FakeAPI(
            versions=[version("v210", av.VERSION, "PREPARE_FOR_SUBMISSION")],
            builds=[build("b1", "228", "VALID")],
            groups=[{"id": "g1", "attributes": {"name": "Internal"}}],
            locs=[{"id": "loc-en", "attributes": {"locale": av.LOCALE, "whatsNew": "n"}}],
            beta_locs=[],
        )
        with bind(fake):
            av.read(APP)
        self.assertTrue(any(c[0] == "all_pages" and c[1] == "/v1/betaGroups" and c[2].get("filter[builds]") == "b1"
                            for c in fake.calls))
        self.assertFalse(any("/builds/b1/betaGroups" in str(c) for c in fake.calls))
        self.assertTrue(any(g["attributes"]["name"] == "Internal" for g in fake.groups))


class TestNotesTests(unittest.TestCase):
    def test_testnotes_exits_when_every_build_is_not_valid(self):
        fake = FakeAPI(builds=[build("b1", "228", "PROCESSING"), build("b2", "227", "FAILED")])
        with bind(fake), patch.object(av, "read", lambda app: None):
            with self.assertRaises(SystemExit) as ctx:
                av.testnotes(APP)
        self.assertIn("no VALID", str(ctx.exception))
        self.assertIn("PROCESSING", str(ctx.exception))
        self.assertFalse(any(c[0] == "req" and c[1] in {"PATCH", "POST"} for c in fake.calls))

    def test_testnotes_updates_only_valid_builds(self):
        fake = FakeAPI(
            builds=[build("b1", "227", "PROCESSING"), build("b2", "228", "VALID")],
            beta_locs=[{"id": "bl-en", "attributes": {"locale": av.LOCALE, "whatsNew": "old"}}],
        )
        with bind(fake), patch.object(av, "read", lambda app: None):
            av.testnotes(APP)
        patches = [c for c in fake.calls if c[0] == "req" and c[1] == "PATCH" and "betaBuildLocalizations" in c[2]]
        self.assertEqual(len(patches), 1)


class LintTests(unittest.TestCase):
    def test_lint_passes(self):
        av.lint()


if __name__ == "__main__":
    unittest.main()
