#!/usr/bin/env python3
# SPDX-License-Identifier: AGPL-3.0-or-later

"""Runs live.py through the life of two versions, with a stand-in for GitHub and keys that are made on the spot.

Every step is also cut off at every change it makes, before and after the change. Each time this looks at what players would get,
runs the step again, and compares the result with the one of a step that went through."""

import hashlib
import http.server
import json
import os
import shutil
import subprocess
import sys
import tempfile
import threading
import zipfile

HERE = os.path.dirname(os.path.abspath(__file__))
WINDOWS = os.name == "nt"
GH = "gh.cmd" if WINDOWS else "gh"
REACH = {"stopped": 0, "staff": 1, "volunteers": 2, "everyone": 3}
PLAYERS = ("staff", "volunteers", "everyone")

work = tempfile.mkdtemp(prefix="gantry-rehearsal-")
root = os.path.join(work, "github")
os.makedirs(root)


def at(name: str) -> str:
    return os.path.join(work, name)


class Downloads(http.server.BaseHTTPRequestHandler):
    def do_GET(self):
        tag, _, _ = self.path[1:].partition("/")
        path = root + self.path
        if not os.path.isfile(path) or read_state()["releases"][tag]["draft"]:
            self.send_error(404)
            return
        with open(path, "rb") as f:
            data = f.read()
        self.send_response(200)
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def log_message(self, format, *args):
        pass


server = http.server.ThreadingHTTPServer(("127.0.0.1", 0), Downloads)
threading.Thread(target=server.serve_forever, daemon=True).start()

env = {k: v for k, v in os.environ.items() if k not in ("CI", "GITHUB_ACTIONS", "GITHUB_STEP_SUMMARY")}
env.update(FAKE_GH_DIR=root, GANTRY_GH=at(GH), GANTRY_DOWNLOADS=f"http://127.0.0.1:{server.server_port}",
           GANTRY_LAUNCHER_KEY=at("launcher.public"), GANTRY_CLIENT_KEY=at("client.public"))


def run(*args: str, typed: str = "", fail: str = "", may_fail: bool = False) -> subprocess.CompletedProcess:
    result = subprocess.run(args, env={**env, "FAKE_GH_FAIL": fail or "0:"}, input=typed, text=True, capture_output=True)
    if result.returncode != 0 and not may_fail:
        print(result.stdout, result.stderr)
        sys.exit(f"::error::Failed: {' '.join(args)}")
    return result


def live(*args: str, **options) -> subprocess.CompletedProcess:
    return run(sys.executable, os.path.join(HERE, "live.py"), *args, **options)


def tool(typed: str, *args: str) -> None:
    run("dotnet", "Gantry.ReleaseTool/bin/Release/net10.0/Gantry.ReleaseTool.dll", *args, "--key", at("launcher.private"),
        "--public", at("launcher.public"), "--client-key", at("client.public"), typed=typed + "\n")


def publish_draft(tag: str):
    run(at(GH), "release", "edit", tag, "--draft=false")


# ---- What there is ----

def read_state() -> dict:
    with open(os.path.join(root, "state.json"), encoding="utf-8") as f:
        return json.load(f)


def write_state(state: dict):
    with open(os.path.join(root, "state.json"), "w", encoding="utf-8") as f:
        json.dump(state, f)


def live_file(name: str) -> str | None:
    path = os.path.join(root, "launcher-info", name)
    if not os.path.isfile(path):
        return None
    with open(path, encoding="utf-8") as f:
        return f.read()


def look() -> dict:
    """What players see, without the numbers GitHub gives to files."""
    state = read_state()
    folder = os.path.join(root, "launcher-info")
    return {
        "files": sorted(os.listdir(folder)) if os.path.isdir(folder) else [],
        "list": live_file("launcher.json"),
        "rings": live_file("rings.json"),
        "latest": state["latest"],
        "releases": state["releases"],
    }


def offered(seen: dict, player: str) -> str | None:
    """The version somebody in this ring would be offered, by the rules in LauncherUpdater."""
    if seen["list"] is None or seen["rings"] is None:
        return None
    listed = json.loads(json.loads(seen["list"])["manifest"])["versions"]
    rings = json.loads(seen["rings"])["versions"]
    allowed = [v for v in listed if REACH[rings.get(v, "stopped")] >= REACH[player]]
    return max(allowed, key=lambda v: [int(n) for n in v.split(".")], default=None)


def is_locked_out(seen: dict) -> bool:
    if seen["list"] is None or seen["rings"] is None:
        return False  # Nobody learns about a new minimum, or it was in force before.
    minimum = json.loads(json.loads(seen["list"])["manifest"])["minimum"]
    best = offered(seen, "everyone") or "0.0.0"
    return [int(n) for n in best.split(".")] < [int(n) for n in minimum.split(".")]


def expect(condition: bool, text: str):
    if not condition:
        print(json.dumps(look(), indent=2)[:3000])
        sys.exit(f"::error::{text}")


# ---- Cutting a step off everywhere ----

def step(*args: str):
    title = " ".join(args)
    snapshot = at("snapshot")
    shutil.rmtree(snapshot, ignore_errors=True)
    state = {**read_state(), "changes": 0}
    write_state(state)
    shutil.copytree(root, snapshot)
    before = look()

    def restore():
        shutil.rmtree(root)
        shutil.copytree(snapshot, root)

    live(*args)
    after = look()
    changes = read_state()["changes"]
    expect(not any(f.endswith((".old", ".new")) for f in after["files"]), f"{title} left something behind")
    expect(not is_locked_out(after), f"{title} locks players out")

    # Doing it once more changes nothing.
    live(*args)
    expect(look() == after, f"{title} isn't the same the second time")

    seen_states = set()
    for number in range(1, changes + 1):
        for when in ("before", "after"):
            restore()
            failed = live(*args, fail=f"{number}:{when}", may_fail=True)
            now = look()
            where = f"{title}, cut off {when} change {number} of {changes}"

            expect(now["list"] in (before["list"], after["list"], None), f"{where}: a third signed list")
            expect(now["rings"] in (before["rings"], after["rings"], None), f"{where}: third rings")
            if args[0] == "publish" and now["rings"] == after["rings"] != before["rings"]:
                expect(now["list"] == after["list"], f"{where}: the rings came before the list")
            for player in PLAYERS:
                expect(offered(now, player) in (offered(before, player), offered(after, player), None), f"{where}: a wrong offer for {player}")
            expect(not is_locked_out(now), f"{where}: players are locked out")
            expect(now["latest"] in (before["latest"], after["latest"]), f"{where}: latest is {now['latest']}")
            seen_states.add((name_of(now["list"], before["list"], after["list"]), name_of(now["rings"], before["rings"], after["rings"])))

            # A failure whose effect was already there may also be made up for on the spot.
            if failed.returncode == 0:
                expect(now == after, f"{where}: green, but not finished")
            live(*args)
            expect(look() == after, f"{where}: running it again didn't finish the job")

    print(f"{title}: {changes} changes, cut off at each. launcher.json / rings.json were: "
          + ", ".join(sorted(" / ".join(s) for s in seen_states)), flush=True)
    restore()
    live(*args)


def name_of(now, before, after) -> str:
    return "missing" if now is None else "same" if before == after else "new" if now == after else "old"


def refused(text: str, *args: str):
    before = look()
    result = live(*args, may_fail=True)
    expect(result.returncode != 0 and text in result.stdout, f"{' '.join(args)} should have been refused with: {text}\n{result.stdout}")
    expect(look() == before, "Something changed although it was refused")
    print("Refused:", next(line for line in result.stdout.splitlines() if line.startswith("::error::"))[9:], flush=True)


# ---- The story ----

def make_draft(version: str):
    folder = os.path.join(root, f"v{version}")
    os.makedirs(folder)
    programs = {"Gantry_Windows.zip": ["bin_x64/Gantry.exe"], "Gantry_Linux.zip": ["bin_x64/Gantry", "bin_arm64/Gantry"]}
    for name, inside in programs.items():
        with zipfile.ZipFile(os.path.join(folder, name), "w") as package:
            package.writestr("version", version)
            for program in inside:
                package.writestr(program, "program")
                for kind, key in (("launcher", "launcher_signing_key"), ("client", "lupine_signing_key")):
                    with open(at(f"{kind}.public"), encoding="utf-8") as f:
                        package.writestr(f"{program.split('/')[0]}/{key}", f.read())
    with open(os.path.join(folder, "Gantry_macOS.zip"), "wb") as f:
        f.write(b"for people with a Mac")

    with open(os.path.join(folder, "SHA256SUMS"), "w", encoding="utf-8") as sums:
        for name in [*programs, "Gantry_macOS.zip"]:
            with open(os.path.join(folder, name), "rb") as f:
                sums.write(f"{hashlib.file_digest(f, 'sha256').hexdigest()}  {name}\n")


def main():
    for name in ("launcher", "client"):
        run("openssl", "genpkey", "-algorithm", "ed25519", "-out", at(f"{name}.private"))
        run("openssl", "pkey", "-in", at(f"{name}.private"), "-pubout", "-out", at(f"{name}.public"))
    with open(at(GH), "w", encoding="utf-8") as f:
        f.write(f'@"{sys.executable}" "{os.path.join(HERE, "fake_gh.py")}" %*\n' if WINDOWS else f'#!/bin/sh\nexec "{sys.executable}" "{os.path.join(HERE, "fake_gh.py")}" "$@"\n')
    os.chmod(at(GH), 0o755)

    print("--- The first version", flush=True)
    make_draft("0.42.0")
    tool("0.42.0", "sign-launcher", "--release", "v0.42.0", "--first", "yes")
    refused("is not published", "publish", "v0.42.0")
    publish_draft("v0.42.0")
    refused("No version has been published yet", "ring", "0.42.0", "everyone")
    live("check", "v0.42.0")
    step("publish", "v0.42.0")
    expect(offered(look(), "staff") == "0.42.0" and offered(look(), "volunteers") is None, "Not only staff got it")
    step("ring", "0.42.0", "volunteers")
    step("ring", "0.42.0", "everyone")
    expect(look()["latest"] == "v0.42.0", "It is not the latest")

    print("--- A minimum version", flush=True)
    tool("list 2", "renew-launcher", "--minimum", "0.42.0")
    publish_draft("launcher-info-2")
    live("check", "launcher-info-2")
    step("publish", "launcher-info-2")
    refused("release a fixed, higher version", "ring", "0.42.0", "stopped")

    print("--- A second version, which turns out to be bad", flush=True)
    make_draft("0.43.0")
    tool("0.43.0", "sign-launcher", "--release", "v0.43.0")
    publish_draft("v0.43.0")
    live("check", "v0.43.0")
    step("publish", "v0.43.0")
    expect(look()["latest"] == "v0.42.0", "A version for staff became the latest")
    refused("set 0.43.0 to everyone", "ring", "0.42.0", "stopped")
    step("ring", "0.43.0", "everyone")
    expect(look()["latest"] == "v0.43.0", "The new version is not the latest")

    step("ring", "0.43.0", "stopped")
    expect(look()["latest"] == "v0.42.0", "Latest did not go back")
    expect(look()["releases"]["v0.43.0"]["prerelease"], "The stopped version still looks like a normal release")
    live("publish", "v0.43.0")
    expect(offered(look(), "staff") == "0.42.0", "Publishing again opened the stopped version")

    print("--- What must not work", flush=True)
    refused("0.44.0 is not published", "ring", "0.44.0", "staff")
    refused("another release came in between", "publish", "launcher-info-2")
    make_draft("0.44.0")
    publish_draft("v0.44.0")
    refused("isn't signed", "check", "v0.44.0")

    make_draft("0.45.0")
    tool("0.45.0", "sign-launcher", "--release", "v0.45.0")
    publish_draft("v0.45.0")
    with zipfile.ZipFile(os.path.join(root, "v0.45.0", "Gantry_Windows.zip"), "a") as package:
        package.writestr("bin_x64/more", "somebody added this")
    refused("are not the ones in the list", "check", "v0.45.0")

    print("Everything went as it should", flush=True)


try:
    main()
finally:
    shutil.rmtree(work, ignore_errors=True)
