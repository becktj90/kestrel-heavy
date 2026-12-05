#!/usr/bin/env python3
"""Update Cube Squad App Store Connect URL fields only.

Reads ASC_KEY_ID, ASC_ISSUER_ID, ASC_KEY_P8 (base64) from the environment.
Never prints the key, token, or issuer. Never submits for review.
"""
import base64, json, os, sys, time, urllib.error, urllib.parse, urllib.request

from cryptography.hazmat.primitives import hashes, serialization
from cryptography.hazmat.primitives.asymmetric import ec, utils

API = "https://api.appstoreconnect.apple.com"
APP_ID = "6827770984"
BUNDLE = "com.beckify.cubesquad"
PRIVACY = "https://beckify.com/games/cube-squad/privacy/"
SUPPORT = "https://beckify.com/contact"
# Marketing stays unchanged unless it still contains the old path.
OLD_MARKERS = ("number-blocks", "numberblocks", "number_blocks")
EDITABLE = {
    "PREPARE_FOR_SUBMISSION", "DEVELOPER_REJECTED", "REJECTED",
    "METADATA_REJECTED", "INVALID_BINARY", "DEVELOPER_REMOVED_FROM_SALE",
}

_tok = [None, 0]


def token():
    if _tok[0] and time.time() < _tok[1] - 60:
        return _tok[0]
    enc = lambda b: base64.urlsafe_b64encode(b).rstrip(b"=").decode()
    now = int(time.time())
    head = {"alg": "ES256", "kid": os.environ["ASC_KEY_ID"], "typ": "JWT"}
    body = {"iss": os.environ["ASC_ISSUER_ID"], "iat": now, "exp": now + 1000, "aud": "appstoreconnect-v1"}
    msg = enc(json.dumps(head).encode()) + "." + enc(json.dumps(body).encode())
    key = serialization.load_pem_private_key(base64.b64decode(os.environ["ASC_KEY_P8"]), password=None)
    r, s = utils.decode_dss_signature(key.sign(msg.encode(), ec.ECDSA(hashes.SHA256())))
    _tok[0], _tok[1] = msg + "." + enc(r.to_bytes(32, "big") + s.to_bytes(32, "big")), now + 1000
    return _tok[0]


def req(method, path, body=None):
    url = path if path.startswith("http") else API + path
    data = json.dumps(body).encode() if body is not None else None
    r = urllib.request.Request(
        url, data=data, method=method,
        headers={"Authorization": "Bearer " + token(), "Content-Type": "application/json"},
    )
    try:
        with urllib.request.urlopen(r, timeout=120) as resp:
            raw = resp.read()
            return json.loads(raw) if raw else {}
    except urllib.error.HTTPError as e:
        txt = e.read().decode(errors="replace")
        raise RuntimeError(f"{method} {path.split('?')[0]} -> HTTP {e.code}: {txt[:1500]}")


def get(path, **q):
    return req("GET", path + ("?" + urllib.parse.urlencode(q) if q else ""))


def loc_for(items, locale="en-US"):
    return next((x for x in items if x["attributes"]["locale"] == locale), None)


def has_old(url):
    return bool(url) and any(m in url.lower() for m in OLD_MARKERS)


def main():
    dry = "--dry-run" in sys.argv
    apps = get("/v1/apps", **{"filter[id]": APP_ID})["data"]
    apps = [a for a in apps if a["id"] == APP_ID or a["attributes"]["bundleId"] == BUNDLE]
    if len(apps) != 1:
        raise SystemExit(f"expected one app, got {len(apps)}")
    app = apps[0]
    print("app", {"id": app["id"], "name": app["attributes"].get("name"), "bundleId": app["attributes"]["bundleId"], "sku": app["attributes"].get("sku")})

    infos = get(f"/v1/apps/{app['id']}/appInfos")["data"]
    print("appInfos", [{"id": i["id"], "state": i["attributes"].get("state") or i["attributes"].get("appStoreState")} for i in infos])
    live = {"READY_FOR_DISTRIBUTION", "READY_FOR_SALE", "REPLACED_WITH_NEW_INFO"}
    editable_infos = [i for i in infos if (i["attributes"].get("state") or i["attributes"].get("appStoreState")) not in live]
    target_infos = editable_infos or infos

    changed = []
    for info in target_infos:
        state = info["attributes"].get("state") or info["attributes"].get("appStoreState")
        il = loc_for(get(f"/v1/appInfos/{info['id']}/appInfoLocalizations")["data"])
        if not il:
            print("no en-US appInfoLocalization for", info["id"], state)
            continue
        old = il["attributes"].get("privacyPolicyUrl")
        print("privacyPolicyUrl", {"appInfoId": info["id"], "state": state, "current": old})
        if old == PRIVACY:
            print("privacyPolicyUrl already updated on", state)
            continue
        if dry:
            print("dry-run would PATCH privacyPolicyUrl on", state, "to", PRIVACY)
            continue
        req("PATCH", f"/v1/appInfoLocalizations/{il['id']}", {
            "data": {"type": "appInfoLocalizations", "id": il["id"], "attributes": {"privacyPolicyUrl": PRIVACY}},
        })
        after = loc_for(get(f"/v1/appInfos/{info['id']}/appInfoLocalizations")["data"])["attributes"].get("privacyPolicyUrl")
        print("privacyPolicyUrl after", {"state": state, "url": after})
        changed.append(("privacyPolicyUrl", state, old, after))

    vers = get(f"/v1/apps/{app['id']}/appStoreVersions", **{"filter[platform]": "IOS", "limit": 20})["data"]
    print("iOS versions", [{"id": v["id"], "version": v["attributes"]["versionString"],
                            "state": v["attributes"].get("appStoreState") or v["attributes"].get("appVersionState")} for v in vers])
    editable_vers = [v for v in vers if (v["attributes"].get("appStoreState") or v["attributes"].get("appVersionState")) in EDITABLE]
    target_vers = editable_vers or []
    if not target_vers:
        print("no editable iOS version; supportUrl/marketingUrl not changed (live version is locked)")

    for ver in target_vers:
        state = ver["attributes"].get("appStoreState") or ver["attributes"].get("appVersionState")
        vl = loc_for(get(f"/v1/appStoreVersions/{ver['id']}/appStoreVersionLocalizations")["data"])
        if not vl:
            print("no en-US versionLocalization for", ver["attributes"]["versionString"], state)
            continue
        attrs = vl["attributes"]
        cur = {"supportUrl": attrs.get("supportUrl"), "marketingUrl": attrs.get("marketingUrl")}
        print("versionLocalization", {"version": ver["attributes"]["versionString"], "state": state, **cur})
        patch = {}
        if cur["supportUrl"] != SUPPORT:
            patch["supportUrl"] = SUPPORT
        # Only touch marketing if it still contains the old path; leave a blank or unrelated URL alone.
        if has_old(cur["marketingUrl"]):
            patch["marketingUrl"] = None
        if not patch:
            print("version URL fields already ok on", ver["attributes"]["versionString"], state)
            continue
        if dry:
            print("dry-run would PATCH", ver["attributes"]["versionString"], patch)
            continue
        req("PATCH", f"/v1/appStoreVersionLocalizations/{vl['id']}", {
            "data": {"type": "appStoreVersionLocalizations", "id": vl["id"], "attributes": patch},
        })
        after = loc_for(get(f"/v1/appStoreVersions/{ver['id']}/appStoreVersionLocalizations")["data"])["attributes"]
        print("versionLocalization after", {"version": ver["attributes"]["versionString"], "state": state,
                                           "supportUrl": after.get("supportUrl"), "marketingUrl": after.get("marketingUrl")})
        changed.append(("versionUrls", f"{ver['attributes']['versionString']} {state}", cur, {
            "supportUrl": after.get("supportUrl"), "marketingUrl": after.get("marketingUrl")}))

    print("changed_count", len(changed))
    return 0


if __name__ == "__main__":
    for k in ("ASC_KEY_ID", "ASC_ISSUER_ID", "ASC_KEY_P8"):
        if not os.environ.get(k):
            raise SystemExit(f"missing {k}")
    sys.exit(main())
