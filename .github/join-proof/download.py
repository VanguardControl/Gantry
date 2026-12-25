#!/usr/bin/env python3
# SPDX-License-Identifier: AGPL-3.0-or-later
"""Downloads what join.py needs from upstream and checks each file: the engine the official launcher would install, the
official launcher for its loader, and a server on upstream's own engine."""
import hashlib
import json
import os
import re
import urllib.request
import zipfile

ENGINES = "https://robust-builds.cdn.spacestation14.com/manifest.json"
SERVERS = "https://wizards.cdn.spacestation14.com/fork/wizards/manifest"
LAUNCHER = "https://github.com/space-wizards/SS14.Launcher/releases/download/v0.41.1/SS14.Launcher_Linux.zip"
LAUNCHER_SHA256 = "d82d93957fe610a6a85cc492949c6463025fd0c61aacb6efe3b37e65d903d468"
PLATFORM = "linux-x64"
WORK = "work"


def get(url):
    request = urllib.request.Request(url, headers={"User-Agent": "join-proof"})
    with urllib.request.urlopen(request, timeout=300) as response:
        return response.read()


def download(url, sha256, name):
    data = get(url)
    actual = hashlib.sha256(data).hexdigest()
    if actual != sha256.lower():
        raise SystemExit(f"{url}: sha256 is {actual}, expected {sha256}")
    path = os.path.join(WORK, name)
    with open(path, "wb") as file:
        file.write(data)
    print(f"{name}: {url} ({len(data)} bytes, sha256 {actual})")
    return path


def unpack(path, name):
    target = os.path.join(WORK, name)
    with zipfile.ZipFile(path) as archive:
        archive.extractall(target)
    os.remove(path)
    return target


def main():
    os.makedirs(WORK, exist_ok=True)
    with open("wolfgate/RobustToolbox/MSBuild/Robust.Engine.Version.props", encoding="utf-8") as file:
        version = re.search(r"<Version>([^<]+)</Version>", file.read()).group(1)

    entry = json.loads(get(ENGINES))[version]
    if entry.get("insecure"):
        print(f"Upstream marks {version} as insecure, so official players get {entry.get('redirect')}")
        version = entry["redirect"]
        entry = json.loads(get(ENGINES))[version]
    build = entry["platforms"][PLATFORM]
    download(build["url"], build["sha256"], "official-engine.zip")
    with open(os.path.join(WORK, "official-engine.json"), "w", encoding="utf-8") as file:
        json.dump({"version": version, "sig": build["sig"]}, file)

    launcher = unpack(download(LAUNCHER, LAUNCHER_SHA256, "launcher.zip"), "launcher")
    for name in ("bin_x64/SS14.Loader", "dotnet_x64/dotnet"):
        os.chmod(os.path.join(launcher, name), 0o755)

    builds = json.loads(get(SERVERS))["builds"]
    name, newest = max(builds.items(), key=lambda item: item[1]["time"])
    print(f"Upstream server {name} of {newest['time']}")
    server = newest["server"][PLATFORM]
    server = unpack(download(server["url"], server["sha256"], "upstream-server.zip"), "upstream-server")
    os.chmod(os.path.join(server, "Robust.Server"), 0o755)


main()
