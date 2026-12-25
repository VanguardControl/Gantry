#!/usr/bin/env python3
# SPDX-License-Identifier: AGPL-3.0-or-later

"""Runs the launcher's connection check against a real server on upstream's engine, and breaks the way to it in different ways.

Only for a Linux machine that is thrown away afterwards: it changes the firewall and the network of localhost."""

import hashlib
import json
import os
import signal
import subprocess
import sys
import time
import urllib.request
import zipfile

SERVERS = "https://wizards.cdn.spacestation14.com/fork/wizards/manifest"
PORT = 1212
WORK = os.path.abspath("work")
failed = []


def sudo(*args: str):
    subprocess.run(["sudo", *args], check=True)


def get(url: str) -> bytes:
    with urllib.request.urlopen(urllib.request.Request(url, headers={"User-Agent": "gantry-ci"}), timeout=300) as response:
        return response.read()


def download() -> str:
    newest = max(json.loads(get(SERVERS))["builds"].values(), key=lambda build: build["time"])["server"]["linux-x64"]
    data = get(newest["url"])
    if hashlib.sha256(data).hexdigest() != newest["sha256"].lower():
        sys.exit("The server has another checksum")
    os.makedirs(WORK)
    path = os.path.join(WORK, "server.zip")
    with open(path, "wb") as f:
        f.write(data)
    with zipfile.ZipFile(path) as f:
        f.extractall(os.path.join(WORK, "server"))
    program = os.path.join(WORK, "server", "Robust.Server")
    os.chmod(program, 0o755)
    return program


def start(program: str, **settings) -> subprocess.Popen:
    """With the engine's own limit on tries, which is three."""
    settings = {
        "net.port": PORT, "net.bindto": "127.0.0.1", "status.bind": f"127.0.0.1:{PORT}", "hub.advertise": "false", "auth.mode": 0,
        "game.lobbyenabled": "true", "build.download_url": "http://127.0.0.1/none.zip", **{k.replace("__", "."): v for k, v in settings.items()},
    }
    args = [program, "--data-dir", os.path.join(WORK, "data"), "--config-file", os.path.join(WORK, "none.toml")]
    for key, value in settings.items():
        args += ["--cvar", f"{key}={value}"]
    os.makedirs(os.path.join(WORK, "data"), exist_ok=True)
    log = open(os.path.join(WORK, "server.log"), "ab")
    server = subprocess.Popen(args, cwd=os.path.dirname(program), stdin=subprocess.PIPE, stdout=log, stderr=log)
    for _ in range(150):
        if server.poll() is not None:
            break
        try:
            if "run_level" in json.loads(get(f"http://127.0.0.1:{PORT}/status")):
                return server
        except (OSError, ValueError):
            time.sleep(2)
    with open(os.path.join(WORK, "server.log"), errors="replace") as f:
        print(f.read()[-5000:])
    sys.exit("The server never came up")


def stop(server: subprocess.Popen):
    server.kill()
    server.wait()


def check(what: str, expected: str, address: str = f"ss14://127.0.0.1:{PORT}"):
    result = subprocess.run([
        "dotnet", "test", "SS14.Launcher.Tests", "--no-build", "--configuration", "Release", "--logger", "console;verbosity=detailed",
        "--filter", "FullyQualifiedName~AgainstARealServer",
    ], env={**os.environ, "GANTRY_CHECK_SERVER": address, "GANTRY_CHECK_EXPECTED": expected}, stdout=subprocess.PIPE, text=True)
    good = result.returncode == 0 and f"VERDICT={expected}" in result.stdout
    print(f"--- {'PASS' if good else 'FAIL'} {what}: expected {expected}", flush=True)
    lines = [line.strip() for line in result.stdout.splitlines()]
    print("\n".join(f"    {line}" for line in lines if line.split(":")[0] in (
        "Result", "Network", "Server name", "Account service", "Server list", "Server web port", "Game port", "File channel", "Line")), flush=True)
    if not good:
        failed.append(what)
        print(result.stdout[-4000:], flush=True)


def firewall(*rule: str):
    """Adds a rule, and returns what takes it away again."""
    sudo("iptables", "-I", "INPUT", "-i", "lo", *rule)
    return lambda: sudo("iptables", "-D", "INPUT", "-i", "lo", *rule)


def main():
    program = download()
    server = start(program, net__max_rapid_connections=100)
    check("Nothing is wrong", "AllAnswered")

    for what, rule, expected in (
        ("The game port drops everything", ("-p", "udp", "--dport", str(PORT), "-j", "DROP"), "PortSilent"),
        ("The game port is refused", ("-p", "udp", "--dport", str(PORT), "-j", "REJECT"), "PortRefused"),
        ("The web port drops everything", ("-p", "tcp", "--dport", str(PORT), "-j", "DROP"), "WebSilent"),
        ("The web port is refused", ("-p", "tcp", "--dport", str(PORT), "-j", "REJECT", "--reject-with", "tcp-reset"), "WebSilent"),
    ):
        undo = firewall(*rule)
        check(what, expected)
        undo()

    # A quarter of a second each way, and one packet in ten gets lost. All services of the test are on localhost, so they are slow too.
    sudo("tc", "qdisc", "add", "dev", "lo", "root", "netem", "delay", "450ms", "50ms")
    check("A slow line", "BadLine")
    sudo("tc", "qdisc", "del", "dev", "lo", "root")

    check("A name that doesn't exist", "ServerNameNotFound", "ss14://gantry-check.invalid")

    server.send_signal(signal.SIGSTOP)
    check("The server hangs", "ServerSilent")
    server.send_signal(signal.SIGCONT)

    stop(server)
    check("The server is gone", "ServerSilent")

    # Now with the engine's own limit. A check costs one try, and the fourth in a minute is turned down with a reason.
    server = start(program)
    check("First check with the usual limit", "AllAnswered")
    check("Second", "AllAnswered")
    check("Third", "AllAnswered")
    check("Fourth, over the limit", "TooManyTries")
    stop(server)

    if failed:
        sys.exit(f"::error::Failed: {', '.join(failed)}")


main()
