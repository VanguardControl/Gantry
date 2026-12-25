#!/usr/bin/env python3
# SPDX-License-Identifier: AGPL-3.0-or-later

"""Stands in for GitHub's program gh in rehearse.py and update_run.py. Releases are folders in FAKE_GH_DIR, drafts at first.

FAKE_GH_FAIL=3:before makes the third change fail, and 3:after lets it happen but reports a failure, like a lost answer."""

import json
import os
import shutil
import sys

ROOT = os.environ["FAKE_GH_DIR"]
STATE = os.path.join(ROOT, "state.json")
COMMIT = "a" * 40
RELEASES = "repos/VanguardControl/Gantry/releases"

state = {"next": 1, "changes": 0, "latest": None, "releases": {}, "assets": {}}


def load():
    if os.path.isfile(STATE):
        with open(STATE, encoding="utf-8") as f:
            state.update(json.load(f))
    for tag in sorted(os.listdir(ROOT)):
        if os.path.isdir(os.path.join(ROOT, tag)):
            state["releases"].setdefault(tag, {"draft": True, "prerelease": True})
    find_files()


def store():
    with open(STATE, "w", encoding="utf-8") as f:
        json.dump(state, f)


def change(action):
    state["changes"] += 1
    number, _, when = os.environ.get("FAKE_GH_FAIL", "0:").partition(":")
    fails = int(number) == state["changes"]
    if not (fails and when == "before"):
        action()
        find_files()
    store()
    if fails:
        sys.exit("HTTP 502: a failure on purpose")


def find_files():
    kept = {k: v for k, v in state["assets"].items() if os.path.isfile(os.path.join(ROOT, v))}
    state["assets"] = kept
    for tag in state["releases"]:
        for name in sorted(os.listdir(os.path.join(ROOT, tag))):
            if f"{tag}/{name}" not in kept.values():
                kept[str(state["next"])] = f"{tag}/{name}"
                state["next"] += 1


def option(args: list[str], name: str) -> str:
    return args[args.index(name) + 1]


def describe(tag: str) -> dict:
    files = [{"id": int(i), "name": path.split("/")[1]} for i, path in state["assets"].items() if path.split("/")[0] == tag]
    return {"tag_name": tag, **state["releases"][tag], "assets": files}


def upload(tag: str, file: str):
    target = os.path.join(ROOT, tag, os.path.basename(file))
    if os.path.exists(target):
        sys.exit("HTTP 422: already_exists")
    change(lambda: shutil.copy(file, target))


def create(args: list[str]):
    tag = args[0]
    if tag in state["releases"]:
        sys.exit("HTTP 422: Release.tag_name already exists")

    def action():
        os.makedirs(os.path.join(ROOT, tag))
        state["releases"][tag] = {"draft": "--draft" in args, "prerelease": "--prerelease" in args}
        if len(args) > 1 and os.path.isfile(args[1]):
            shutil.copy(args[1], os.path.join(ROOT, tag))
    change(action)


def edit(tag: str, args: list[str]):
    release = state["releases"][tag]

    def action():
        if "--draft=false" in args:
            release["draft"] = False
        if "--prerelease" in args:
            release["prerelease"] = True
            if state["latest"] == tag:
                state["latest"] = None
        if "--prerelease=false" in args:
            release["prerelease"] = False
        if "--latest" in args:
            if release["draft"] or release["prerelease"]:
                sys.exit("HTTP 422: a pre-release can't be the latest")
            state["latest"] = tag
    change(action)


def asset(number: str, args: list[str]):
    path = os.path.join(ROOT, state["assets"][number])
    if "PATCH" in args:
        target = os.path.join(os.path.dirname(path), option(args, "-f").removeprefix("name="))
        if os.path.exists(target):
            sys.exit("HTTP 422: already_exists")

        def action():
            os.rename(path, target)
            state["assets"][number] = os.path.relpath(target, ROOT).replace(os.sep, "/")
        change(action)
    elif "DELETE" in args:
        change(lambda: os.remove(path))
    else:
        assert "Accept: application/octet-stream" in args
        with open(path, "rb") as f:
            shutil.copyfileobj(f, sys.stdout.buffer)


def main(args: list[str]):
    load()
    store()
    match args:
        case ["release", "view", tag, *_]:
            release = describe(tag)
            print(json.dumps({"isDraft": release["draft"], "assets": release["assets"]}))
        case ["release", "download", tag, *rest]:
            for i, arg in enumerate(rest):
                if arg == "--pattern":
                    shutil.copy(os.path.join(ROOT, tag, rest[i + 1]), option(rest, "--dir"))
        case ["release", "upload", tag, file, "--repo", _]:
            upload(tag, file)
        case ["release", "create", *rest]:
            create(rest)
        case ["release", "edit", tag, *rest]:
            edit(tag, rest)
        case ["attestation", "verify", file, *_]:
            assert os.path.isfile(file)
            certificate = {"sourceRepositoryDigest": COMMIT}
            print(json.dumps([{"verificationResult": {"signature": {"certificate": certificate}}}]))
        case ["api", path] if "/commits/" in path:
            print(json.dumps({"sha": COMMIT}))
        case ["api", path] if path.endswith(f"/compare/{COMMIT}...master"):
            print(json.dumps({"status": "identical"}))
        case ["api", "--paginate", "--slurp", path] if path.startswith(f"{RELEASES}?"):
            # Two pages, so that forgetting one is noticed.
            all_of_them = [describe(tag) for tag in state["releases"]]
            print(json.dumps([all_of_them[:1], all_of_them[1:]]))
        case ["api", *rest]:
            path = next(a for a in rest if a.startswith(f"{RELEASES}/assets/"))
            asset(path.rpartition("/")[2], rest)
        case _:
            sys.exit(f"The stand-in for gh doesn't know {args}")


main(sys.argv[1:])
