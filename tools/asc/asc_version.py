#!/usr/bin/env python3
"""Read the 2.1.0 App Store version and its TestFlight build, create the version record, or set the TestFlight test notes.

  python3 tools/asc/asc_version.py read        # GET only: iOS versions, their localizations, and builds with TestFlight state
  python3 tools/asc/asc_version.py create      # creates the 2.1.0 iOS version (manual release) if missing and sets its What's New
  python3 tools/asc/asc_version.py testnotes   # sets "What to Test" on the 2.1.0 TestFlight build(s)

Needs ASC_KEY_ID, ASC_ISSUER_ID and ASC_KEY_P8 (base64 .p8) in the environment, as for asc_listing.py. Never prints them.
Never submits for review, never attaches a build to the version, never touches signing, bundle id, entitlements or the live version.
"""
import json, os, re, sys, urllib.parse

sys.path.insert(0, os.path.dirname(__file__))
from asc_listing import CFG, BANNED, EDITABLE, find_app, get, all_pages, req, show  # noqa: E402

VERSION = "2.1.0"
LOCALE = CFG["locale"]
WHATS_NEW = """Kestrel Heavy 2.1 adds more to do on every flight.

\u2022 Bullseye landing: a live coach and a touchdown score for the landing burn
\u2022 Manual landing is throttle-limited, and the \u00d72 bonus now takes a skilled hand-flown landing
\u2022 Flight moments on the webcast banner: Mach 1, max-Q margin and the K\u00e1rm\u00e1n line
\u2022 Build panel polish: friendly rocket names, a clear speed headline and Fix it / Fix all buttons
\u2022 Small panel sounds

Thanks for flying."""
TEST_NOTES = ("Build panel: check the friendly header, the speed headline and Fix it / Fix all. "
              "Fly a landing and watch the live coach and touchdown score. Try the manual landing burn (throttle-limited). "
              "Watch for the Mach 1, max-Q and Karman line banners on a climb.")


def lint():
    for name, text, limit in [("whatsNew", WHATS_NEW, 4000), ("testNotes", TEST_NOTES, 4000)]:
        if len(text) > limit:
            raise SystemExit(f"{name} too long")
        for pat in BANNED:
            if re.search(pat, text, re.I):
                raise SystemExit(f"{name} mentions /{pat}/")


def versions(app_id):
    data, _ = all_pages(f"/v1/apps/{app_id}/appStoreVersions", **{"filter[platform]": "IOS", "limit": 200})
    return data


def v_state(v):
    a = v["attributes"]
    return a.get("appStoreState") or a.get("appVersionState")


def v_row(v):
    a = v["attributes"]
    return {"id": v["id"], "version": a["versionString"], "state": v_state(v), "releaseType": a.get("releaseType"),
            "copyright": a.get("copyright")}


def beta_groups_for(build_id):
    data, _ = all_pages("/v1/betaGroups", **{"filter[builds]": build_id, "limit": 200})
    return data


def builds_for(app_id):
    data, _ = all_pages("/v1/builds", **{"filter[app]": app_id, "filter[preReleaseVersion.version]": VERSION,
                                          "sort": "-uploadedDate", "limit": 20})
    return data


def read(app):
    vs = versions(app["id"])
    show("iOS versions", [v_row(v) for v in vs])
    for v in vs:
        if v["attributes"]["versionString"] == VERSION:
            locs = get(f"/v1/appStoreVersions/{v['id']}/appStoreVersionLocalizations")["data"]
            show(f"{VERSION} localizations", [{"locale": l["attributes"]["locale"], "whatsNew": l["attributes"].get("whatsNew")} for l in locs])
            b = req("GET", f"/v1/appStoreVersions/{v['id']}/relationships/build", ok_missing=True)
            show(f"{VERSION} attached build", b and b.get("data"))
    rows = []
    for b in builds_for(app["id"]):
        a = b["attributes"]
        d = get(f"/v1/builds/{b['id']}/buildBetaDetail")["data"]["attributes"]
        loc = get(f"/v1/builds/{b['id']}/betaBuildLocalizations")["data"]
        groups = beta_groups_for(b["id"])
        rows.append({"build": a["version"], "uploaded": a.get("uploadedDate"), "processing": a["processingState"],
                     "expired": a.get("expired"), "usesNonExemptEncryption": a.get("usesNonExemptEncryption"),
                     "internalState": d.get("internalBuildState"), "externalState": d.get("externalBuildState"),
                     "betaGroups": [g["attributes"]["name"] for g in groups],
                     "whatToTest": [{"locale": l["attributes"]["locale"], "text": l["attributes"].get("whatsNew")} for l in loc]})
    show(f"builds for {VERSION}", rows)


def create(app):
    vs = versions(app["id"])
    existing = next((v for v in vs if v["attributes"]["versionString"] == VERSION), None)
    if existing is None:
        other = [v for v in vs if v_state(v) in {"PREPARE_FOR_SUBMISSION", "DEVELOPER_REJECTED", "REJECTED",
                                                  "METADATA_REJECTED", "WAITING_FOR_REVIEW", "IN_REVIEW"}]
        if other:
            raise SystemExit("another version is already open; not creating a second: " + json.dumps([v_row(v) for v in other]))
        live = next((v for v in vs if v_state(v) == "READY_FOR_SALE"), None)
        attrs = {"platform": "IOS", "versionString": VERSION, "releaseType": "MANUAL"}
        if live and live["attributes"].get("copyright"):
            attrs["copyright"] = live["attributes"]["copyright"]
        existing = req("POST", "/v1/appStoreVersions", {"data": {"type": "appStoreVersions", "attributes": attrs,
                       "relationships": {"app": {"data": {"type": "apps", "id": app["id"]}}}}})["data"]
        print("created", json.dumps(v_row(existing)), flush=True)
    else:
        print("version already exists", json.dumps(v_row(existing)), flush=True)
    state = v_state(existing)
    if state not in EDITABLE:
        raise SystemExit(f"{VERSION} is {state}; not updating a non-editable version: " + json.dumps(v_row(existing)))
    if existing["attributes"].get("releaseType") != "MANUAL":
        req("PATCH", f"/v1/appStoreVersions/{existing['id']}",
            {"data": {"type": "appStoreVersions", "id": existing["id"], "attributes": {"releaseType": "MANUAL"}}})
        existing["attributes"]["releaseType"] = "MANUAL"
        print("releaseType set to MANUAL", json.dumps(v_row(existing)), flush=True)
    locs = get(f"/v1/appStoreVersions/{existing['id']}/appStoreVersionLocalizations")["data"]
    loc = next((l for l in locs if l["attributes"]["locale"] == LOCALE), None)
    if loc:
        req("PATCH", f"/v1/appStoreVersionLocalizations/{loc['id']}", {"data": {"type": "appStoreVersionLocalizations", "id": loc["id"],
            "attributes": {"whatsNew": WHATS_NEW}}})
    else:
        req("POST", "/v1/appStoreVersionLocalizations", {"data": {"type": "appStoreVersionLocalizations",
            "attributes": {"locale": LOCALE, "whatsNew": WHATS_NEW},
            "relationships": {"appStoreVersion": {"data": {"type": "appStoreVersions", "id": existing["id"]}}}}})
    print("What's New set for", LOCALE, flush=True)
    read(app)


def testnotes(app):
    bs = builds_for(app["id"])
    if not bs:
        raise SystemExit(f"no {VERSION} build visible in App Store Connect yet")
    valid = [b for b in bs if b["attributes"]["processingState"] == "VALID"]
    if not valid:
        states = [f"{b['attributes'].get('version')}:{b['attributes']['processingState']}" for b in bs]
        raise SystemExit(f"no VALID {VERSION} build yet ({', '.join(states)}); retry after processing finishes")
    for b in valid:
        locs = get(f"/v1/builds/{b['id']}/betaBuildLocalizations")["data"]
        loc = next((l for l in locs if l["attributes"]["locale"] == LOCALE), None)
        if loc:
            req("PATCH", f"/v1/betaBuildLocalizations/{loc['id']}", {"data": {"type": "betaBuildLocalizations", "id": loc["id"],
                "attributes": {"whatsNew": TEST_NOTES}}})
        else:
            req("POST", "/v1/betaBuildLocalizations", {"data": {"type": "betaBuildLocalizations",
                "attributes": {"locale": LOCALE, "whatsNew": TEST_NOTES},
                "relationships": {"build": {"data": {"type": "builds", "id": b["id"]}}}}})
        print("test notes set on build", b["attributes"]["version"], flush=True)
    read(app)


def main():
    mode = (sys.argv[1:] or ["read"])[0]
    lint()
    app = find_app()
    {"read": read, "create": create, "testnotes": testnotes}[mode](app)


if __name__ == "__main__":
    main()
