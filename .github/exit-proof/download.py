#!/usr/bin/env python3
# SPDX-License-Identifier: AGPL-3.0-or-later
"""Downloads the official engine that players get for the version in work/version.txt, and checks it."""
import hashlib
import json
import os
import urllib.request

ENGINES = "https://robust-builds.cdn.spacestation14.com/manifest.json"


def get(url):
    with urllib.request.urlopen(urllib.request.Request(url, headers={"User-Agent": "gantry-ci"}), timeout=300) as response:
        return response.read()


with open("work/version.txt", encoding="utf-8") as file:
    version = file.read().strip()
engines = json.loads(get(ENGINES))
if engines[version].get("insecure"):
    version = engines[version]["redirect"]
build = engines[version]["platforms"]["win-x64" if os.name == "nt" else "linux-x64"]
data = get(build["url"])
if hashlib.sha256(data).hexdigest() != build["sha256"].lower():
    raise SystemExit("The engine has another checksum")
with open("work/engine.zip", "wb") as file:
    file.write(data)
with open("work/engine.json", "w", encoding="utf-8") as file:
    json.dump({"version": version, "sig": build["sig"]}, file)
print(f"Engine {version}, {len(data)} bytes")
