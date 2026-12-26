#!/usr/bin/env python3
# SPDX-License-Identifier: AGPL-3.0-or-later

"""Runs the launcher's connection check against a real server on upstream's engine, through a relay that can break the way to it.

The server only listens on this machine, and nothing of the system is changed. See check.py."""

import hashlib
import json
import os
import socket
import shutil
import subprocess
import sys
import tempfile
import threading
import time
import urllib.request
import zipfile

SERVERS = "https://wizards.cdn.spacestation14.com/fork/wizards/manifest"
# Not the usual 1212, where somebody may have a server of their own.
PORT = 47821
RELAY = 47822
WINDOWS = os.name == "nt"
WORK = tempfile.mkdtemp(prefix="gantry-connection-")
failed = []
servers = []


def get(url: str) -> bytes:
    with urllib.request.urlopen(urllib.request.Request(url, headers={"User-Agent": "gantry-check"}), timeout=300) as response:
        return response.read()


def download() -> str:
    newest = max(json.loads(get(SERVERS))["builds"].values(), key=lambda build: build["time"])["server"]["win-x64" if WINDOWS else "linux-x64"]
    data = get(newest["url"])
    if hashlib.sha256(data).hexdigest() != newest["sha256"].lower():
        sys.exit("The server has another checksum")
    path = os.path.join(WORK, "server.zip")
    with open(path, "wb") as f:
        f.write(data)
    with zipfile.ZipFile(path) as f:
        f.extractall(os.path.join(WORK, "server"))
    program = os.path.join(WORK, "server", "Robust.Server.exe" if WINDOWS else "Robust.Server")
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
    with open(os.path.join(WORK, "server.log"), "ab") as log:
        server = subprocess.Popen(args, cwd=os.path.dirname(program), stdin=subprocess.PIPE, stdout=log, stderr=log)
    servers.append(server)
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


def check(what: str, expected: str, address: str = f"ss14://127.0.0.1:{RELAY}"):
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


class Way:
    """Passes everything on to the server, except for what should be broken: "silent" takes packets and never answers, "closed" isn't there."""

    def __init__(self, web: str = "open", game: str = "open", delay: float = 0):
        self.delay, self.open = delay, True
        self.sockets = []
        if web != "closed":
            listener = self.add(socket.socket(socket.AF_INET, socket.SOCK_STREAM))
            listener.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
            listener.bind(("127.0.0.1", RELAY))
            listener.listen()
            self.run(self.take, listener, web == "open")
        if game != "closed":
            game_socket = self.add(socket.socket(socket.AF_INET, socket.SOCK_DGRAM))
            game_socket.bind(("127.0.0.1", RELAY))
            self.run(self.pass_packets, game_socket, game == "open")

    def __enter__(self):
        return self

    def __exit__(self, *_):
        self.open = False
        for one in self.sockets:
            try:
                one.shutdown(socket.SHUT_RDWR)
            except OSError:
                pass
            one.close()

    def add(self, one: socket.socket) -> socket.socket:
        self.sockets.append(one)
        return one

    def run(self, action, *args):
        def quietly():
            try:
                action(*args)
            except OSError:
                pass  # Closed, by one side or by us.
        threading.Thread(target=quietly, daemon=True).start()

    def take(self, listener: socket.socket, passes: bool):
        while self.open:
            asker = self.add(listener.accept()[0])
            if passes:
                server = self.add(socket.create_connection(("127.0.0.1", PORT)))
                self.run(self.copy, asker, server)
                self.run(self.copy, server, asker)

    def copy(self, source: socket.socket, target: socket.socket):
        while data := source.recv(65536):
            time.sleep(self.delay)
            target.sendall(data)
        target.shutdown(socket.SHUT_WR)

    def pass_packets(self, game: socket.socket, passes: bool):
        while self.open:
            try:
                data, asker = game.recvfrom(2048)
            except ConnectionResetError:
                continue  # So Windows says that somebody we answered is gone.
            if passes and data:
                server = self.add(socket.socket(socket.AF_INET, socket.SOCK_DGRAM))
                server.connect(("127.0.0.1", PORT))
                server.send(data)
                self.run(self.answer, server, game, asker)

    def answer(self, server: socket.socket, game: socket.socket, asker):
        data = server.recv(2048)
        time.sleep(self.delay)
        game.sendto(data, asker)


def main():
    program = download()
    server = start(program, net__max_rapid_connections=100)
    with Way():
        check("Nothing is wrong", "AllAnswered")

    for what, broken, expected in (
        ("The game port is silent", {"game": "silent"}, "PortSilent"),
        ("The game port is closed", {"game": "closed"}, "PortRefused"),
        ("The web port is silent", {"web": "silent"}, "WebSilent"),
        ("The web port is closed", {"web": "closed"}, "WebSilent"),
        # Lost packets can't be seen from outside, because the web port sends them again by itself.
        ("A slow line", {"delay": 0.45}, "BadLine"),
    ):
        with Way(**broken):
            check(what, expected)

    check("A name that doesn't exist", "ServerNameNotFound", "ss14://gantry-check.invalid")

    with Way(web="silent", game="silent"):
        check("The server hangs", "ServerSilent")

    stop(server)
    check("The server is gone", "ServerSilent", f"ss14://127.0.0.1:{PORT}")

    # Now with the engine's own limit. A check costs one try, and the fourth in a minute is turned down with a reason.
    server = start(program)
    for what, expected in (("First", "AllAnswered"), ("Second", "AllAnswered"), ("Third", "AllAnswered"), ("Fourth, over the limit", "TooManyTries")):
        check(f"{what} check with the usual limit", expected, f"ss14://127.0.0.1:{PORT}")
    stop(server)

    if failed:
        sys.exit(f"::error::Failed: {', '.join(failed)}")


try:
    main()
finally:
    for one in servers:
        stop(one)
    shutil.rmtree(WORK, ignore_errors=True)
