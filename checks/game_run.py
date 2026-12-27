#!/usr/bin/env python3
# SPDX-License-Identifier: AGPL-3.0-or-later

"""Plays through everything between Gantry and a real game: game_run.py <Gantry_Windows.zip> <server folder> <folder with our client zips>. See check.py.

The launcher is a test build (GantryUpdateTest=true), which takes our client from this script and has a server of this PC on Home. The server is a
packaged one, behind a relay that can slow down, stall or cut the downloads. The account and the account service are this script's own.

Gantry and the game get a user folder of their own, so the settings of the person at this PC stay as they are."""

import ctypes
import http.server
import json
import os
import re
import secrets
import shutil
import socket
import sqlite3
import subprocess
import sys
import tempfile
import threading
import time
import urllib.parse
import urllib.request
import uuid
import zipfile

import own_programs

# The addresses in ConfigConstants of a test build.
RELEASES_PORT, HOME_PORT = 47812, 47813
SERVER_PORT, AUTH_PORT = 47814, 47815
RELEASES = "/releases/download/"
PLAYER = "GantryProof"
ACCESS_VIOLATION = 0xC0000005
MB = 1024 * 1024

work = tempfile.mkdtemp(prefix="gantry-game-")
app, profile = os.path.join(work, "app"), os.path.join(work, "profile")
releases = os.path.join(work, "releases")
DATA = "game-run"
results: list[tuple[str, bool, str]] = []


def say(text: str):
    print(f"--- {time.strftime('%H:%M:%S')} {text}", flush=True)


class Failed(Exception):
    pass


def expect(condition, text: str):
    if not condition:
        raise Failed(text)


def wait_until(condition, seconds: float, text: str):
    end = time.time() + seconds
    while time.time() < end:
        if found := condition():
            return found
        time.sleep(0.5)
    raise Failed(f"Not within {seconds:.0f} s: {text}")


# ---- Stand-ins: our releases, and the account service ----

class Quiet(http.server.BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def answer(self, code: int, body=None):
        data = json.dumps(body).encode() if body is not None else b""
        self.send_response(code)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)


class Releases(Quiet):
    asked: list[str] = []

    def do_GET(self):
        self.asked.append(self.path)
        path = os.path.join(releases, *self.path.removeprefix(RELEASES).split("/"))
        if not self.path.startswith(RELEASES) or ".." in self.path or not os.path.isfile(path):
            self.answer(404)
            return
        self.send_response(200)
        self.send_header("Content-Length", str(os.path.getsize(path)))
        self.end_headers()
        with open(path, "rb") as f:
            shutil.copyfileobj(f, self.wfile, MB)

    do_HEAD = do_GET


class Account(Quiet):
    """The calls of the launcher, the client and the server. There is one account, and its token is made anew for each run."""
    token, user = secrets.token_urlsafe(32), str(uuid.uuid4())
    hashes: dict[str, list[str]] = {}
    unknown_tokens = 0

    def is_ours(self) -> bool:
        good = (self.headers.get("Authorization") or "") == f"SS14Auth {self.token}"
        Account.unknown_tokens += not good
        return good

    def body(self) -> dict:
        if self.headers.get("Transfer-Encoding") is None:
            data = self.rfile.read(int(self.headers.get("Content-Length") or 0))
        else:
            data = b""
            while size := int(self.rfile.readline().split(b";")[0], 16):
                data += self.rfile.read(size)
                self.rfile.readline()
            self.rfile.readline()
        return json.loads(data or b"{}")

    def do_POST(self):
        body = self.body()
        if self.path == "/api/auth/refresh" and body.get("token") == self.token:
            self.answer(200, {"expireTime": "2099-01-01T00:00:00Z", "newToken": self.token})
        elif self.path == "/api/session/join":
            if not self.is_ours():
                self.answer(401)
                return
            self.hashes[plain(body["hash"])] = [body["hwid"]] if body.get("hwid") else []
            self.answer(200)
        else:
            self.answer(404)

    def do_GET(self):
        url = urllib.parse.urlparse(self.path)
        if url.path == "/api/auth/ping":
            self.answer(200 if self.is_ours() else 401)
        elif url.path == "/api/session/hasJoined":
            query = urllib.parse.parse_qs(url.query)
            hardware = self.hashes.get(plain(query["hash"][0]))
            if hardware is None or query["userId"][0].lower() != self.user:
                self.answer(200, {"isValid": False})
                return
            self.answer(200, {
                "isValid": True,
                "userData": {"userName": PLAYER, "userId": self.user, "patronTier": None, "createdTime": "2020-01-01T00:00:00Z"},
                "connectionData": {"hwids": hardware, "trust": 0.5},
            })
        else:
            self.answer(404)


def plain(text: str) -> str:
    return text.replace("-", "+").replace("_", "/").rstrip("=")


def serve(port: int, handler):
    server = http.server.ThreadingHTTPServer(("127.0.0.1", port), handler)
    threading.Thread(target=server.serve_forever, daemon=True).start()


# ---- The way to the server's web port, which the game files come over ----

class Relay:
    def __init__(self):
        self.stalled = False
        self.speed = 0  # Bytes per second for all together, 0 for no limit.
        self.sent = 0  # To the launcher, since the last reset.
        self.sockets: list[socket.socket] = []
        listener = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
        listener.bind(("127.0.0.1", HOME_PORT))
        listener.listen()
        threading.Thread(target=self.take, args=(listener,), daemon=True).start()

    def take(self, listener):
        while True:
            asker = listener.accept()[0]
            try:
                server = socket.create_connection(("127.0.0.1", SERVER_PORT), 5)
                server.settimeout(None)
            except OSError:
                asker.close()
                continue
            self.sockets += [asker, server]
            threading.Thread(target=self.copy, args=(asker, server, False), daemon=True).start()
            threading.Thread(target=self.copy, args=(server, asker, True), daemon=True).start()

    def copy(self, source, target, is_answer: bool):
        try:
            while data := source.recv(65536):
                while self.stalled:
                    time.sleep(0.05)
                target.sendall(data)
                if is_answer:
                    self.sent += len(data)
                    if self.speed:
                        time.sleep(len(data) / self.speed)
            target.shutdown(socket.SHUT_WR)
        except OSError:
            for one in (source, target):
                one.close()

    def cut(self):
        """Resets every connection, as a router that restarts does."""
        for one in self.sockets:
            try:
                one.setsockopt(socket.SOL_SOCKET, socket.SO_LINGER, b"\1\0\0\0")
                one.close()
            except OSError:
                pass
        self.sockets.clear()


# ---- The game's server ----

class Server:
    ANSI = re.compile(r"\x1b\[[0-9;?]*[A-Za-z]")

    def __init__(self, folder: str):
        self.folder, self.process, self.starts = folder, None, 0
        self.log = os.path.join(work, "server.log")

    def start(self, wait: bool = True):
        data = os.path.join(work, "server-data")
        os.makedirs(data, exist_ok=True)
        settings = {
            "net.port": SERVER_PORT, "net.bindto": "127.0.0.1", "net.max_rapid_connections": 50, "status.bind": f"127.0.0.1:{SERVER_PORT}",
            # The game goes straight to the server. Only the files take the way through the relay.
            "status.connectaddress": f"udp://127.0.0.1:{SERVER_PORT}",
            "auth.mode": 1, "auth.server": f"http://127.0.0.1:{AUTH_PORT}/", "hub.advertise": "false", "console.loginlocal": "false",
            "game.hostname": "Gantry Proof", "game.lobbyenabled": "true", "game.lobbyduration": 7200,
        }
        args = [os.path.join(self.folder, "Robust.Server.exe"), "--data-dir", data, "--config-file", os.path.join(data, "none.toml")]
        for key, value in settings.items():
            args += ["--cvar", f"{key}={value}"]
        with open(self.log, "ab") as log:
            self.process = subprocess.Popen(args, cwd=self.folder, stdin=subprocess.PIPE, stdout=log, stderr=log, creationflags=subprocess.CREATE_NO_WINDOW)
        self.starts += 1
        if wait:
            wait_until(self.answers, 600, "the server answers")

    def answers(self) -> bool:
        expect(self.process.poll() is None, f"The server ended with {self.process.poll()}:\n{self.text()[-4000:]}")
        try:
            with urllib.request.urlopen(f"http://127.0.0.1:{SERVER_PORT}/status", timeout=5) as response:
                return "run_level" in json.load(response)
        except (OSError, ValueError):
            return False

    def info(self) -> dict:
        with urllib.request.urlopen(f"http://127.0.0.1:{SERVER_PORT}/info", timeout=30) as response:
            return json.load(response)

    def text(self) -> str:
        with open(self.log, encoding="utf-8", errors="replace") as f:
            return self.ANSI.sub("", f.read())

    def player(self) -> str | None:
        """What the server's own list says about our player."""
        before = len(self.text())
        self.process.stdin.write(b"listplayers\n")
        self.process.stdin.flush()
        # A server that is busy with a new round takes a while.
        wait_until(lambda: "Player Name" in self.text()[before:], 60, "the server's list of players")
        time.sleep(1)
        states = re.findall(rf"{PLAYER} +(Connecting|Connected|InGame|Disconnected|Zombie)", self.text()[before:])
        return states[-1] if states else None

    def stop(self):
        if self.process and self.process.poll() is None:
            self.process.kill()
            self.process.wait()


# ---- Gantry ----

HAND = r"""
param($Ids, $Action, $Name)
[Console]::OutputEncoding = [Text.Encoding]::UTF8
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$AE = [System.Windows.Automation.AutomationElement]
foreach ($process in Get-Process -Id ($Ids -split ',') -ErrorAction SilentlyContinue | Where-Object MainWindowHandle -ne 0) {
    $window = $AE::FromHandle($process.MainWindowHandle)
    if ($Action -eq 'read') {
        foreach ($element in $window.FindAll('Descendants', [System.Windows.Automation.Condition]::TrueCondition)) {
            if (-not $element.Current.IsOffscreen -and $element.Current.Name) { $element.Current.Name }
        }
        continue
    }
    $named = New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, $Name)
    foreach ($element in $window.FindAll('Descendants', $named)) {
        if ($element.Current.IsOffscreen -or -not $element.Current.IsEnabled) { continue }
        foreach ($pattern in [System.Windows.Automation.InvokePattern]::Pattern, [System.Windows.Automation.TogglePattern]::Pattern, [System.Windows.Automation.SelectionItemPattern]::Pattern) {
            $found = $null
            if ($element.TryGetCurrentPattern($pattern, [ref]$found)) {
                if ($found -is [System.Windows.Automation.InvokePattern]) { $found.Invoke() }
                elseif ($found -is [System.Windows.Automation.TogglePattern]) { $found.Toggle() }
                else { $found.Select() }
                exit 0
            }
        }
    }
}
if ($Action -eq 'read') { exit 0 }
exit 1
"""


class Launcher:
    def __init__(self):
        roaming, local = os.path.join(profile, "AppData", "Roaming"), os.path.join(profile, "AppData", "Local")
        self.data, self.local = os.path.join(roaming, "Gantry", DATA), os.path.join(local, "Gantry", DATA)
        self.game_data = os.path.join(roaming, "Space Station 14", "data")
        os.makedirs(self.game_data)
        os.makedirs(local)
        # A small, slow and silent game.
        with open(os.path.join(self.game_data, "client_config.toml"), "w", newline="\n") as f:
            f.write("[display]\nwidth = 800\nheight = 600\nmax_fps = 15\nvsync = false\nwindowmode = 0\n[audio]\nmastervolume = 0.0\n")
        self.env = {k: v for k, v in os.environ.items() if not k.startswith(("GANTRY_", "SS14_", "ROBUST_", "DOTNET_"))}
        self.env.update(USERPROFILE=profile, APPDATA=roaming, LOCALAPPDATA=local, GANTRY_APPDATA_NAME=DATA,
                        GANTRY_OVERRIDE_AUTH_URL=f"http://127.0.0.1:{AUTH_PORT}/")
        self.hand = os.path.join(work, "hand.ps1")
        with open(self.hand, "w", encoding="utf-8-sig") as f:
            f.write(HAND)
        self.seen = 0

    # -- What runs

    def programs(self, name: str) -> list[int]:
        ours = set(own_programs.running(work))
        return [number for number, path in own_programs.every() if number in ours and os.path.basename(path).lower() == name.lower()]

    def windows(self) -> list[int]:
        return self.programs("Gantry.exe")

    def games(self) -> list[int]:
        return self.programs("Gantry.Loader.exe")

    def all_logs(self) -> str:
        folder, text = os.path.join(self.data, "logs"), ""
        for name in sorted(os.listdir(folder)) if os.path.isdir(folder) else []:
            if name.startswith("launcher"):
                with open(os.path.join(folder, name), encoding="utf-8", errors="replace") as f:
                    text += f.read()
        return text

    def log(self) -> str:
        """Since the last mark."""
        return self.all_logs()[self.seen:]

    def mark(self):
        self.seen = len(self.all_logs())

    def game_log(self) -> str:
        path = os.path.join(self.data, "logs", "client.stdout.log")
        if not os.path.isfile(path):
            return ""
        with open(path, encoding="utf-8", errors="replace") as f:
            return Server.ANSI.sub("", f.read())

    # -- Starting and ending

    def start(self):
        expect(not self.windows(), "Gantry still runs")
        self.mark()
        subprocess.Popen([os.path.join(app, "Gantry.exe")], env=self.env, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        wait_until(lambda: "The window is open" in self.log(), 120, "Gantry's window")

    def close(self, seconds: float = 20) -> float:
        """As the X of the window does. Returns how long it took."""
        started = time.time()
        close_window(self.windows())
        wait_until(lambda: not self.windows(), seconds, "Gantry closes")
        return time.time() - started

    # -- The player's hand, only in our own windows

    def ui(self, action: str, name: str = "") -> subprocess.CompletedProcess:
        ids = ",".join(map(str, self.windows()))
        return subprocess.run(["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", self.hand, ids or "0", action, name],
                              capture_output=True, encoding="utf-8", errors="replace")

    def press(self, name: str, seconds: float = 30):
        wait_until(lambda: self.ui("press", name).returncode == 0, seconds, f"a button {name}. There is: {self.screen()[:1500]}")

    def screen(self) -> str:
        return self.ui("read").stdout

    def shows(self, text: str, seconds: float = 30) -> str:
        screens = []

        def look():
            screens.append(self.screen())
            return text in screens[-1]
        try:
            wait_until(look, seconds, text)
        except Failed as e:
            raise Failed(f"{e}. It shows: {screens[-1][:1500]}") from None
        return screens[-1]

    # -- Its data, while it is closed

    def database(self, path: str, query: str, *values) -> list:
        connection = sqlite3.connect(path, timeout=30)
        try:
            with connection:
                return connection.execute(query, values).fetchall()
        finally:
            connection.close()

    def settings(self, query: str, *values) -> list:
        return self.database(os.path.join(self.data, "settings.db"), query, *values)

    def content(self, query: str, *values) -> list:
        return self.database(os.path.join(self.local, "content.db"), query, *values)


def close_window(numbers: list[int]):
    if numbers:
        subprocess.run(["powershell", "-NoProfile", "-Command",
                        f"Get-Process -Id {','.join(map(str, numbers))} -ErrorAction SilentlyContinue | ForEach-Object {{ $null = $_.CloseMainWindow() }}"], check=False)


def crash(number: int):
    """Ends a game with the code of a crash."""
    kernel = ctypes.windll.kernel32
    kernel.OpenProcess.restype = ctypes.c_void_p
    handle = ctypes.c_void_p(kernel.OpenProcess(1, False, number))
    expect(kernel.TerminateProcess(handle, ACCESS_VIOLATION), f"The game {number} can't be ended")
    kernel.CloseHandle(handle)


# ---- Our client, signed with a key that is gone afterwards ----

class Client:
    def __init__(self, zips: str, build: str, protocol: int):
        self.zips, self.build = zips, build
        self.key, self.public = os.path.join(work, "client.private"), os.path.join(work, "client.public")
        subprocess.run(["openssl", "genpkey", "-algorithm", "ed25519", "-out", self.key], check=True)
        subprocess.run(["openssl", "pkey", "-in", self.key, "-pubout", "-out", self.public], check=True)
        self.list = os.path.join(releases, "client-list", "manifest.json")
        os.makedirs(os.path.dirname(self.list))
        os.makedirs(os.path.join(releases, build))
        for name in os.listdir(zips):
            shutil.copyfile(os.path.join(zips, name), os.path.join(releases, build, name))
        self.tool("add-build", "--build", build, "--protocol", str(protocol), "--zips", zips, "--first", "yes")

    def tool(self, command: str, *args: str):
        out = self.list + ".new"
        with open(self.key, encoding="ascii") as f:
            env = {**{k: v for k, v in os.environ.items() if k not in ("CI", "GITHUB_ACTIONS")}, "LUPINE_SIGNING_KEY": f.read()}
        result = subprocess.run(["dotnet", "Gantry.ReleaseTool/bin/Release/net10.0/Gantry.ReleaseTool.dll", command, "--public", self.public, "--out", out, *args],
                                env=env, capture_output=True, encoding="utf-8", errors="replace")
        expect(result.returncode == 0, f"{command}: {result.stdout}{result.stderr}")
        os.replace(out, self.list)

    def withdraw(self):
        self.tool("withdraw", "--live", self.list, "--build", self.build, "--replacement", "")


# ---- The steps ----

launcher, relay = Launcher(), Relay()
server: Server
client: Client


def step(name: str):
    def decorate(action):
        def run():
            say(name)
            try:
                detail = action() or ""
                results.append((name, True, detail))
                say(f"PASS {name}. {detail}")
            except Failed as e:
                results.append((name, False, str(e)))
                say(f"FAIL {name}: {e}")
                print(launcher.log()[-6000:], "\n--- end of the game's log\n", launcher.game_log()[-4000:], flush=True)
                return False
            return True
        return run
    return decorate


def is_in_game(seconds: float = 420) -> str:
    started = time.time()
    wait_until(lambda: server.player() == "InGame", seconds, f"the server lists the player. Gantry shows: {launcher.screen()[:1200]}")
    took = time.time() - started
    time.sleep(10)
    expect(server.player() == "InGame", "The player was gone again after 10 s")
    return f"in the game after {took:.0f} s"


def accept_privacy_policy():
    if "Accept (Continue)" in launcher.screen():
        launcher.press("Accept (Continue)")


@step("A login from before the encryption moves over and works")
def login():
    launcher.start()
    launcher.close()
    launcher.settings("INSERT INTO Login (UserId, UserName, Token, Expires) VALUES (?, ?, ?, ?)", Account.user.upper(), PLAYER, Account.token, "2099-01-01 00:00:00+00:00")
    launcher.settings("INSERT OR REPLACE INTO Config (Key, Value) VALUES ('SelectedLogin', ?)", Account.user)
    launcher.settings("DELETE FROM Config WHERE Key = 'OldLoginsErased'")
    launcher.start()
    launcher.shows(PLAYER)
    launcher.shows("Online", 90)
    with open(os.path.join(launcher.data, "settings.db"), "rb") as f:
        expect(Account.token.encode() not in f.read(), "The token is readable in the settings file")
    expect(Account.unknown_tokens == 0, "Something else than the token was sent")
    expect(PLAYER not in launcher.log(), "The name is in the log")


@step("A first join, with a download that stalls and one that is cut")
def first_join():
    relay.sent, relay.speed = 0, 8 * MB
    launcher.mark()
    launcher.press("Play")
    time.sleep(5)
    accept_privacy_policy()
    wait_until(lambda: relay.sent > 20 * MB, 180, "20 MB of the game")
    relay.stalled = True
    stalled = time.time()
    wait_until(lambda: "trying again" in launcher.log(), 100, "Gantry notices that nothing comes any more")
    noticed = time.time() - stalled
    relay.stalled = False
    launcher.shows("This is try 2 of 4", 20)
    before = relay.sent
    wait_until(lambda: relay.sent > before + 20 * MB, 180, "the rest begins")
    relay.cut()
    wait_until(lambda: launcher.log().count("trying again") >= 2, 30, "the second try after a reset connection")
    relay.speed = 0
    detail = is_in_game(900)
    total = launcher.content("SELECT SUM(LENGTH(Data)) FROM Content")[0][0]
    expect(relay.sent < total * 1.6 + 60 * MB, f"{relay.sent / MB:.0f} MB came for {total / MB:.0f} MB of files, so what had arrived wasn't kept")
    return f"{detail}. The stall was noticed after {noticed:.0f} s, and {relay.sent / MB:.0f} MB came for {total / MB:.0f} MB of files"


@step("The game runs on our engine, from the bytes that were checked")
def engine():
    expect(f"Installing {client.build}" in launcher.log(), "Our build wasn't installed")
    path = os.path.join(launcher.data, "engines", f"{client.build}.zip")
    expect(os.path.isfile(path), "Our build isn't there")
    # Before, the game kept the file open and read from it all the time.
    os.rename(path, path + ".away")
    try:
        time.sleep(5)
        expect(server.player() == "InGame", "The game needed the file")
    finally:
        os.rename(path + ".away", path)
    problems = [line for line in launcher.game_log().splitlines() if re.search(r"sandbox violation|TypeLoadException|Missing(Method|Field)Exception", line, re.I)]
    expect(not problems, f"In the game's log: {problems[:3]}")


@step("The guidebook has the pages of this server")
def guidebook():
    launcher.press("Guidebook")
    screen = launcher.shows("Rules", 90)
    expect("aren't from the server" not in screen and "can't tell which files" not in screen, f"It says that the pages are from elsewhere: {screen[:800]}")
    launcher.press("Rules")
    time.sleep(2)
    entries = [line.strip() for line in launcher.screen().splitlines()]
    page = next((line for line in entries if "Rules" in line and line not in ("Rules", "Rules, open")), None)
    expect(page, f"There is no page with rules: {entries[:60]}")
    launcher.press(page)
    launcher.shows("Back")
    time.sleep(2)
    text = launcher.screen()
    expect(len(text) > 300, f"The page {page} is almost empty: {text}")
    launcher.press("Back")
    launcher.press("What's New in the Game")
    launcher.shows("Back")
    launcher.press("Back")
    launcher.press("Home")
    return f"opened {page}"


@step("A second game only starts after a question")
def second_game():
    launcher.press("Play")
    launcher.shows("A Game Is Already Running")
    launcher.press("Cancel")
    time.sleep(3)
    expect(len(launcher.games()) == 1, "There is another game")


@step("After a crash the player is back by itself")
def rejoin():
    first = launcher.games()
    launcher.mark()
    crash(first[0])
    launcher.shows("Game Crashed", 30)
    launcher.shows("Joining again in", 10)
    wait_until(lambda: [g for g in launcher.games() if g not in first], 60, "the next game")
    wait_until(lambda: server.player() != "InGame", 120, "the server notices that the old connection is gone")
    return is_in_game()


@step("A normal quit is no crash")
def quit_game():
    launcher.mark()
    close_window(launcher.games())
    wait_until(lambda: not launcher.games(), 60, "the game closes")
    time.sleep(5)
    expect("Game Crashed" not in launcher.screen(), "Gantry took it for a crash")


@step("Join When the Server Is Back")
def back():
    launcher.press("Home")
    server.stop()
    launcher.shows("Join When the Server Is Back", 180)
    launcher.press("Join When the Server Is Back")
    launcher.mark()
    server.start()
    detail = is_in_game(600)
    expect("Asking before downloading" not in launcher.log(), "It asked for a download, although nothing was missing")
    return detail


@step("The game comes back after a restart of the server")
def restart():
    first = launcher.games()
    launcher.mark()
    server.stop()
    server.start()
    detail = is_in_game(600)
    return f"{detail}, {'in the same game' if launcher.games() == first else 'in a new game'}"


@step("Closing Gantry during a download ends it, and what arrived is kept")
def close_while_downloading():
    close_window(launcher.games())
    wait_until(lambda: not launcher.games(), 60, "the game closes")
    launcher.close()
    launcher.content("PRAGMA foreign_keys = ON")
    for name in os.listdir(launcher.local):
        if name.startswith("content.db"):
            os.remove(os.path.join(launcher.local, name))
    launcher.start()
    launcher.shows("Online", 90)
    relay.sent, relay.speed = 0, 8 * MB
    launcher.press("Play")
    wait_until(lambda: relay.sent > 60 * MB, 180, "60 MB of the game")
    took = launcher.close(30)
    expect(not launcher.windows(), "Gantry still runs")
    kept = launcher.content("SELECT COUNT(*) FROM Content")[0][0]
    expect(kept > 0, "Everything that had arrived is lost")
    launcher.start()
    launcher.shows("Online", 90)
    relay.speed = 0
    launcher.press("Play")
    detail = is_in_game(900)
    return f"closed in {took:.0f} s with {kept} files kept, then {detail}"


@step("Without our build the official client starts")
def fallback():
    close_window(launcher.games())
    wait_until(lambda: not launcher.games(), 60, "the game closes")
    launcher.close()
    client.withdraw()
    launcher.start()
    launcher.shows("Online", 90)
    launcher.press("Play")
    detail = is_in_game(600)
    expect("Starting the official client" in launcher.log(), "The log doesn't say that the official client starts")
    expect("upine" not in launcher.game_log().split("Verified assemblies")[0], "The game's log names Lupine")
    return detail


def main(package: str, server_folder: str, zips: str):
    global server, client
    os.makedirs(releases)
    server = Server(server_folder)
    server.start()
    info = server.info()
    lupine = info["lupine"]
    say(f"The server runs {lupine} on {info['build']['engine_version']}")
    client = Client(zips, lupine["build"], lupine["protocol"])
    with zipfile.ZipFile(package) as f:
        f.extractall(app)
    shutil.copyfile(client.public, os.path.join(app, "bin_x64", "lupine_signing_key"))
    serve(RELEASES_PORT, Releases)
    serve(AUTH_PORT, Account)

    # The later ones need a player in the game.
    if login() and first_join():
        for action in (engine, guidebook, second_game, rejoin, quit_game, back, restart, close_while_downloading, fallback):
            action()
            if other := [path for _, path in own_programs.every() if not path.lower().startswith(os.path.realpath(work).lower())]:
                raise SystemExit(f"Somebody started a game: {other}. Stopped to leave the PC to them")

    launcher.settings("SELECT 1")
    expect(Account.unknown_tokens == 0, "Something else than the token was sent to the account service")


code = 1
try:
    main(*map(os.path.abspath, sys.argv[1:4]))
    code = 0 if results and all(good for _, good, _ in results) else 1
except Failed as failure:
    say(f"FAIL: {failure}")
finally:
    own_programs.stop(work)
    if "server" in globals():
        server.stop()
    time.sleep(2)
    keep = os.path.join(tempfile.gettempdir(), "gantry-game-logs")
    shutil.rmtree(keep, ignore_errors=True)
    os.makedirs(keep)
    if os.path.isdir(os.path.join(launcher.data, "logs")):
        shutil.copytree(os.path.join(launcher.data, "logs"), os.path.join(keep, "gantry"))
    if os.path.isfile(os.path.join(work, "server.log")):
        shutil.copyfile(os.path.join(work, "server.log"), os.path.join(keep, "server.log"))
    # The key and the token are in there too.
    shutil.rmtree(work, ignore_errors=True)
    print("\n".join(f"{'PASS' if good else 'FAIL'}  {name}. {detail[:300]}" for name, good, detail in results))
    print(f"The logs are in {keep}")
sys.exit(code)
