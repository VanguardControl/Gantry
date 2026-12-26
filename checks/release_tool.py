#!/usr/bin/env python3
# SPDX-License-Identifier: AGPL-3.0-or-later

"""Makes keys as a person would, and releases, withdraws and renews a client build with them. See check.py.

The keys are only for this run and are deleted at the end. Instead of real client builds it signs small files: Client Release looks into the
real ones itself."""

import os
import shutil
import subprocess
import sys
import tempfile

TOOL = "Gantry.ReleaseTool/bin/Release/net10.0/Gantry.ReleaseTool.dll"
BUILD = "lupine-299.2.4-1"
PLATFORMS = ["win-x64", "linux-x64", "linux-arm64", "osx-x64", "osx-arm64"]

work = tempfile.mkdtemp(prefix="gantry-release-tool-")


def at(name: str) -> str:
    return os.path.join(work, name)


def load(path: str) -> str:
    with open(path, encoding="utf-8") as f:
        return f.read()


def tool(*args: str, key: str = "", on_build_server: bool = False) -> subprocess.CompletedProcess:
    env = {k: v for k, v in os.environ.items() if k not in ("CI", "GITHUB_ACTIONS", "LUPINE_SIGNING_KEY")}
    if key:
        env["LUPINE_SIGNING_KEY"] = key
    if on_build_server:
        env["CI"] = "true"
    return subprocess.run(["dotnet", TOOL, *args], env=env, capture_output=True, encoding="utf-8", errors="replace")


def expect(condition: bool, text: str):
    print(f"{'ok  ' if condition else 'FAIL'} {text}", flush=True)
    if not condition:
        raise SystemExit(1)


def works(text: str, *args: str, key: str = ""):
    result = tool(*args, key=key)
    if result.returncode != 0:
        print(result.stderr)
    expect(result.returncode == 0, text)


def main():
    expect(tool("new-key", "client", work, on_build_server=True).returncode != 0 and not os.listdir(work), "A build server gets no key")

    for kind in ("client", "launcher"):
        made = tool("new-key", kind, work)
        expect(made.returncode == 0, f"A person gets a {kind} key")
        secret = "".join(line for line in load(at(f"gantry-{kind}-PRIVATE.pem")).splitlines() if "-----" not in line)
        expect(secret != "" and secret not in made.stdout + made.stderr, "The private key isn't printed")
        public = subprocess.run(["openssl", "pkey", "-in", at(f"gantry-{kind}-PRIVATE.pem"), "-pubout"], capture_output=True, text=True).stdout
        expect(public.split() == load(at(f"gantry-{kind}-public.pem")).split(), "OpenSSL reads the same pair")

    key, public = load(at("gantry-client-PRIVATE.pem")), at("gantry-client-public.pem")
    zips = at("zips")
    os.mkdir(zips)
    for platform in PLATFORMS:
        with open(os.path.join(zips, f"Robust.Client_{platform}.zip"), "wb") as f:
            f.write(f"not a client, {platform}".encode())

    first = ["add-build", "--out", at("1.json"), "--build", BUILD, "--protocol", "1", "--zips", zips, "--first", "yes"]
    expect(tool(*first, "--public", public).returncode != 0, "Nothing is signed without a key")
    expect(tool(*first, "--public", "SS14.Launcher/lupine_signing_key", key=key).returncode != 0, "Nothing is signed with a key the launcher doesn't know")
    expect(not os.path.exists(at("1.json")), "Neither left a file")

    works("The first build", *first, "--public", public, key=key)
    works("Its check", "check", "--public", public, "--list", at("1.json"), "--first", "yes", "--build", BUILD, "--zips", zips)
    works("Renewing", "renew", "--public", public, "--live", at("1.json"), "--out", at("2.json"), key=key)
    works("Withdrawing", "withdraw", "--public", public, "--live", at("2.json"), "--out", at("3.json"), "--build", BUILD, "--replacement", "", key=key)
    works("The last check", "check", "--public", public, "--list", at("3.json"), "--live", at("2.json"), "--min-days", "30")
    expect(tool("check", "--public", public, "--list", at("3.json"), "--live", at("1.json")).returncode != 0, "List 3 can't follow list 1")


try:
    main()
finally:
    shutil.rmtree(work, ignore_errors=True)
