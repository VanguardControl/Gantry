#!/usr/bin/env python3
# SPDX-License-Identifier: AGPL-3.0-or-later

"""Changes what players get as updates of Gantry. Only the workflows and their rehearsal run this.

  live.py check TAG             look at a published release as players download it, and change nothing
  live.py publish TAG           make its launcher.json live, and give a new version to staff
  live.py ring VERSION RING     set how far a version goes: stopped, staff, volunteers or everyone

The release "launcher-info" holds two files. The order is always the signed launcher.json, then rings.json, then which release is
"latest". Each step can be repeated, so running the same command again finishes what a failure left."""

import json
import os
import re
import subprocess
import sys
import tempfile
import time
import urllib.request

REPOSITORY = "VanguardControl/Gantry"
API = f"repos/{REPOSITORY}/releases"
DOWNLOADS = f"https://github.com/{REPOSITORY}/releases/download"
LIVE = "launcher-info"
LIST, RINGS = "launcher.json", "rings.json"

GH = os.environ.get("GANTRY_GH", "gh")
# For the rehearsal: where to download from instead, and which keys to use.
BASE = os.environ.get("GANTRY_DOWNLOADS", DOWNLOADS)
KEY = os.environ.get("GANTRY_LAUNCHER_KEY", "SS14.Launcher/launcher_signing_key")
CLIENT_KEY = os.environ.get("GANTRY_CLIENT_KEY", "SS14.Launcher/lupine_signing_key")
TOOL = "Gantry.ReleaseTool/bin/Release/net10.0/Gantry.ReleaseTool.dll"

work = tempfile.mkdtemp(prefix="gantry-live-")


class Problem(Exception):
    pass


def say(text: str):
    print(text, flush=True)
    if summary := os.environ.get("GITHUB_STEP_SUMMARY"):
        with open(summary, "a", encoding="utf-8") as f:
            f.write(text + "\n\n")


def gh(*args: str) -> bytes:
    result = subprocess.run([GH, *args], stdout=subprocess.PIPE, stderr=subprocess.PIPE)
    if result.returncode != 0:
        raise Problem(f"gh {' '.join(args[:4])} failed: {result.stderr.decode(errors='replace').strip()}")
    return result.stdout


def tool(*args: str):
    result = subprocess.run(["dotnet", TOOL, *args, "--public", KEY, "--client-key", CLIENT_KEY],
                            stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True, encoding="utf-8")
    print(result.stdout, flush=True)
    if result.returncode != 0:
        raise Problem(result.stderr.strip())


def save(name: str, data: bytes) -> str:
    path = os.path.join(work, name)
    with open(path, "wb") as f:
        f.write(data)
    return path


def load(path: str) -> bytes:
    with open(path, "rb") as f:
        return f.read()


# ---- Releases ----

def releases() -> dict[str, dict]:
    pages = json.loads(gh("api", "--paginate", "--slurp", f"{API}?per_page=100"))
    return {release["tag_name"]: release for page in pages for release in page}


def assets(tag: str) -> dict[str, int]:
    release = releases().get(tag)
    return {asset["name"]: asset["id"] for asset in release["assets"]} if release else {}


def read(files: dict[str, int], name: str) -> bytes | None:
    """The file that counts. If the last replacement was cut off in the middle, that is the one before."""
    for candidate in (name, f"{name}.old"):
        if candidate in files:
            return gh("api", "-H", "Accept: application/octet-stream", f"{API}/assets/{files[candidate]}")
    return None


def rename(asset: int, name: str):
    gh("api", "-X", "PATCH", f"{API}/assets/{asset}", "-f", f"name={name}")


def delete(asset: int):
    gh("api", "-X", "DELETE", f"{API}/assets/{asset}")


def put(name: str, data: bytes):
    """Replaces a live file. GitHub can't do that in one step, so the new one is uploaded and compared first, under another name.
    Then two quick renames follow, and players only miss the file between them."""
    files = assets(LIVE)
    new, old = f"{name}.new", f"{name}.old"

    if name not in files or read(files, name) != data:
        if new in files:
            delete(files[new])
        gh("release", "upload", LIVE, save(new, data), "--repo", REPOSITORY)
        files = assets(LIVE)
        if read(files, new) != data:
            raise Problem(f"{name} arrived damaged at GitHub. Players still have the old one")

        if name in files:
            if old in files:
                delete(files[old])
            rename(files[name], old)
        try:
            rename(files[new], name)
        except Problem:
            files = assets(LIVE)
            if name not in files:
                if old in files:
                    rename(files[old], name)
                raise
        files = assets(LIVE)

    for leftover in (new, old):
        if leftover in files:
            delete(files[leftover])


# ---- What players see ----

def download(url: str, attempts: int = 5) -> bytes:
    request = urllib.request.Request(url.replace(DOWNLOADS, BASE, 1))
    for attempt in range(attempts):
        try:
            with urllib.request.urlopen(request, timeout=300) as response:
                return response.read()
        except OSError as e:
            if attempt == attempts - 1:
                raise Problem(f"{url} can't be downloaded: {e}") from e
            time.sleep(3 * attempt + 1)
    raise AssertionError


def wait_until_public(name: str, data: bytes):
    for _ in range(20):
        try:
            if download(f"{DOWNLOADS}/{LIVE}/{name}", attempts=1) == data:
                return
        except Problem as e:
            print(e, flush=True)
        time.sleep(6)
    raise Problem(f"The new {name} doesn't show up at its address")


# ---- The commands ----

def signed_list(tag: str) -> bytes:
    if not re.fullmatch(r"v\d+\.\d+\.\d+|launcher-info-\d+", tag):
        raise Problem(f"{tag} is neither a version of the launcher nor a launcher list")

    release = releases().get(tag)
    if release is None or release["draft"]:
        raise Problem(f"{tag} is not published")

    files = {asset["name"]: asset["id"] for asset in release["assets"]}
    if LIST not in files:
        raise Problem(f"{tag} isn't signed. Turn it back into a draft with \"gh release edit {tag} --draft\", run sign-launcher and publish it again")
    return gh("api", "-H", "Accept: application/octet-stream", f"{API}/assets/{files[LIST]}")


def rings_file(files: dict[str, int]) -> str:
    return save("rings.json", read(files, RINGS) or b'{ "versions": {} }')


def check(tag: str):
    new = signed_list(tag)
    live = assets(LIVE)
    current = read(live, LIST)
    args = ["check-launcher", "--list", save("new.json", new), "--rings", rings_file(live)]
    if current is None:
        args += ["--first", "yes"]
    elif current != new:
        args += ["--live", save("live.json", current)]

    if tag.startswith("v"):
        version = tag[1:]
        packages = os.path.join(work, "packages")
        os.makedirs(packages)
        listed = json.loads(json.loads(new)["manifest"])["versions"].get(version)
        if listed is None:
            raise Problem(f"The list in {tag} doesn't contain {version}")
        for url in {package["url"] for package in listed["packages"].values()}:
            save(os.path.join("packages", os.path.basename(url)), download(url))
        args += ["--version", version, "--packages", packages]

        # Not in the list, because nothing installs it by itself. People download it, so see at least who built it.
        mac = save("Gantry_macOS.zip", download(f"{DOWNLOADS}/{tag}/Gantry_macOS.zip"))
        gh("attestation", "verify", mac, "--repo", REPOSITORY, "--signer-workflow", f"{REPOSITORY}/.github/workflows/publish-release.yml",
           "--source-ref", f"refs/tags/{tag}", "--deny-self-hosted-runners")

    tool(*args)
    say(f"{tag} is fine. Nothing has changed for players yet.")


def publish(tag: str):
    new = signed_list(tag)
    if LIVE not in releases():
        head = subprocess.run(["git", "rev-parse", "HEAD"], stdout=subprocess.PIPE, text=True, check=True).stdout.strip()
        gh("release", "create", LIVE, "--repo", REPOSITORY, "--prerelease", "--target", head, "--title", "Launcher Versions", "--notes",
           "The current list of launcher versions, which Gantry reads by itself. Don't delete or edit this release. See RELEASING.md.")

    files = assets(LIVE)
    current = read(files, LIST)
    if current != new:
        # Again, because another release may have come in since the check.
        follows = ["--live", save("live.json", current)] if current else ["--first", "yes"]
        tool("check-launcher", "--list", save("new.json", new), "--rings", rings_file(files), *follows)
    put(LIST, new)

    if tag.startswith("v"):
        # A version that is already in there stays as it is, or running this again would open a stopped one.
        set_ring(tag[1:], "staff", "--only-new", "yes")
    else:
        set_latest()

    wait_until_public(LIST, new)
    say(f"The list of {tag} is live." + (" Staff get the version now." if tag.startswith("v") else ""))


def set_ring(version: str, ring: str, *more: str):
    files = assets(LIVE)
    current = read(files, LIST)
    if current is None:
        raise Problem("No version has been published yet")

    out = os.path.join(work, "rings-new.json")
    tool("set-ring", "--list", save("live.json", current), "--rings", rings_file(files), "--version", version, "--to", ring, "--out", out, *more)
    data = load(out)
    put(RINGS, data)
    wait_until_public(RINGS, data)
    set_latest()


def set_latest():
    """ "latest" is where people download Gantry. It is the highest version that is open to everyone. All others are pre-releases."""
    rings = json.loads(read(assets(LIVE), RINGS) or b'{ "versions": {} }')["versions"]
    published = {tag: release for tag, release in releases().items() if tag[1:] in rings and tag[0] == "v" and not release["draft"]}
    is_open = sorted((tag for tag in published if rings[tag[1:]] == "everyone"), key=lambda tag: [int(n) for n in tag[1:].split(".")])

    # The new one first, so there is never a moment without.
    if is_open:
        gh("release", "edit", is_open[-1], "--repo", REPOSITORY, "--prerelease=false", "--latest")
    for tag, release in published.items():
        if tag not in is_open and not release["prerelease"]:
            gh("release", "edit", tag, "--repo", REPOSITORY, "--prerelease")
        elif tag in is_open[:-1] and release["prerelease"]:
            gh("release", "edit", tag, "--repo", REPOSITORY, "--prerelease=false", "--latest=false")

    say(f"People who download Gantry get {is_open[-1]}." if is_open else "No version is open to everyone, so the download page has none.")


def main(args: list[str]):
    match args:
        case ["check", tag]:
            check(tag)
        case ["publish", tag]:
            publish(tag)
        case ["ring", version, ring]:
            set_ring(version, ring)
            say(f"{version} is now set to: {ring}")
        case _:
            raise Problem(str(__doc__))


try:
    main(sys.argv[1:])
except Problem as problem:
    say(f"Stopped: {problem}")
    print("::error::" + str(problem).replace("\n", "%0A"), flush=True)
    sys.exit(1)
