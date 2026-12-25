#!/usr/bin/env python3
# SPDX-License-Identifier: AGPL-3.0-or-later
"""Starts real servers and clients on this machine and checks who can join whom. See join-proof.yml.

A client has joined when the server lists its player as InGame, which is what a player in the lobby or the round is, and
still does 30 seconds later, with the client running and no error about network, sandbox or missing types in its log.

The accounts and the auth server are this script's own. Their tokens are random, made anew for each run, and worth nothing
anywhere else; they are still kept out of the logs."""
import base64
import http.server
import json
import os
import re
import secrets
import shutil
import subprocess
import sys
import threading
import time
import urllib.parse
import urllib.request
import uuid
import zipfile

WORK = os.path.abspath("work")
LOGS = os.path.join(WORK, "logs")
ENGINE_SOURCE = os.path.abspath("wolfgate/RobustToolbox")
RELEASE = os.path.abspath("wolfgate/release")
PROOF = "Content.Client.LupineProof"

ANSI = re.compile(r"\x1b\[[0-9;?]*[A-Za-z]")
# Anything about the network, the sandbox or types and members that aren't there.
BAD = re.compile(
    r"sandbox violation|failed type checks|TypeCheckFailed|TypeLoadException|Missing(Method|Field|Member)Exception"
    r"|Could not load (type|file)|ReflectionTypeLoad|unknown replicated CVar"
    r"|\[(ERRO|FATL)\] (net|szr|cfg|res\.mod|res\.typecheck|transfer|state)", re.IGNORECASE)
ERROR = re.compile(r"\[(ERRO|FATL)\]|Unhandled exception")


def say(text):
    print(f"{time.strftime('%H:%M:%S')} {text}", flush=True)


def watch_memory(programs):
    """One line every 20 seconds, so that a runner that gives up shows why."""
    while True:
        with open("/proc/meminfo", encoding="ascii") as file:
            memory = {key: int(value.split()[0]) // 1024 for key, value in (line.split(":") for line in file)}
        sizes = []
        for program in list(programs):
            try:
                with open(f"/proc/{program.process.pid}/status", encoding="ascii") as file:
                    if size := re.search(r"VmRSS:\s+(\d+)", file.read()):
                        sizes.append(f"{program.name} {int(size.group(1)) // 1024}")
            except OSError:
                pass
        say(f"memory in MB: free {memory['MemAvailable']}, swap used {memory['SwapTotal'] - memory['SwapFree']}, "
            + ", ".join(sizes))
        time.sleep(20)


class Auth(http.server.ThreadingHTTPServer):
    """Stands in for the auth server: a client registers a hash with its token, a server asks whose hash it is."""

    def __init__(self):
        super().__init__(("127.0.0.1", 0), AuthHandler)
        self.url = f"http://127.0.0.1:{self.server_port}/"
        self.accounts = {}  # token: (user id, name)
        self.hashes = {}  # hash: (user id, name, hardware ids)
        self.tokens_used = 0
        threading.Thread(target=self.serve_forever, daemon=True).start()

    def account(self, name):
        for token, (user, known) in self.accounts.items():
            if known == name:
                return token, user
        token, user = secrets.token_urlsafe(32), str(uuid.uuid4())
        self.accounts[token] = (user, name)
        return token, user


def plain(hash_text):
    return hash_text.replace("-", "+").replace("_", "/").rstrip("=")


class AuthHandler(http.server.BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def answer(self, code, body=None):
        data = json.dumps(body).encode() if body is not None else b""
        self.send_response(code)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def do_POST(self):
        body = json.loads(self.rfile.read(int(self.headers.get("Content-Length") or 0)) or b"{}") \
            if self.headers.get("Transfer-Encoding") is None else json.loads(self.read_chunked())
        if self.path != "/api/session/join":
            self.answer(404)
            return
        self.server.tokens_used += 1
        account = self.server.accounts.get((self.headers.get("Authorization") or "").removeprefix("SS14Auth "))
        if account is None:
            self.answer(401)
            return
        # The real one passes the hardware id on too, and Wolfgate turns away an account that has none.
        hardware = [body["hwid"]] if body.get("hwid") else []
        self.server.hashes[plain(body["hash"])] = (*account, hardware)
        say(f"auth: {account[1]} registered a hash, with {len(hardware)} hardware id")
        self.answer(200)

    def read_chunked(self):
        data = b""
        while size := int(self.rfile.readline().split(b";")[0], 16):
            data += self.rfile.read(size)
            self.rfile.readline()
        self.rfile.readline()
        return data

    def do_GET(self):
        url = urllib.parse.urlparse(self.path)
        if url.path != "/api/session/hasJoined":
            self.answer(404)
            return
        query = urllib.parse.parse_qs(url.query)
        user, name, hardware = self.server.hashes.get(plain(query["hash"][0]), (None, None, None))
        if user is None or user != query["userId"][0].lower():
            self.answer(200, {"isValid": False})
            return
        say(f"auth: the server asked for {name}")
        self.answer(200, {
            "isValid": True,
            "userData": {"userName": name, "userId": user, "patronTier": None, "createdTime": "2020-01-01T00:00:00Z"},
            "connectionData": {"hwids": hardware, "trust": 0.5},
        })


class Program:
    def __init__(self, name, args, env=None, cwd=None):
        self.name = name
        self.path = os.path.join(LOGS, f"{name}.log")
        self.file = open(self.path, "wb")
        self.process = subprocess.Popen(
            args, cwd=cwd, env={**os.environ, **(env or {})},
            stdin=subprocess.PIPE, stdout=self.file, stderr=subprocess.STDOUT)

    def text(self):
        with open(self.path, encoding="utf-8", errors="replace") as file:
            return ANSI.sub("", file.read())

    @property
    def running(self):
        return self.process.poll() is None

    def stop(self):
        if self.running:
            self.process.terminate()
            try:
                self.process.wait(20)
            except subprocess.TimeoutExpired:
                self.process.kill()
                self.process.wait()
        self.file.close()


class Server(Program):
    def __init__(self, name, folder, port, auth, cvars):
        self.port = port
        # Kept when the server is started again, as on a real one. Only the log gets a name of its own.
        data = os.path.join(WORK, "data", re.sub(r"-again\d*$", "", name))
        os.makedirs(data, exist_ok=True)
        args = [os.path.join(folder, "Robust.Server"), "--data-dir", data, "--config-file", os.path.join(data, "none.toml")]
        cvars = {
            "net.port": port,
            "net.bindto": "127.0.0.1",
            "net.max_rapid_connections": 50,
            "status.bind": f"127.0.0.1:{port}",
            "auth.mode": 0,  # Accounts and guests.
            "auth.server": auth.url,
            "hub.advertise": "false",
            "console.loginlocal": "false",
            "game.lobbyenabled": "true",
            "game.lobbyduration": 3600,
            # Without a download the server would try to make one for /info.
            "build.download_url": "http://127.0.0.1/none.zip",
            **cvars,
        }
        for key, value in cvars.items():
            args += ["--cvar", f"{key}={value}"]
        super().__init__(name, args, cwd=folder)

    def get(self, page):
        with urllib.request.urlopen(f"http://127.0.0.1:{self.port}/{page}", timeout=10) as response:
            return json.load(response)

    def wait(self, seconds=420):
        end = time.time() + seconds
        while time.time() < end:
            if not self.running:
                raise SystemExit(f"{self.name} exited with {self.process.returncode}:\n{self.text()[-6000:]}")
            try:
                status = self.get("status")
                if "run_level" in status:
                    self.players()
                    return status
            except (OSError, ValueError):
                pass
            time.sleep(2)
        raise SystemExit(f"{self.name} never came up:\n{self.text()[-6000:]}")

    def command(self, line):
        self.process.stdin.write(f"{line}\n".encode())
        self.process.stdin.flush()

    def players(self):
        """The server's own list of players: name to status."""
        start = len(self.text())
        for _ in range(30):
            self.command("listplayers")
            time.sleep(1.5)
            new = self.text()[start:]
            if "Player Name" in new:
                time.sleep(0.5)
                new = self.text()[start:]
                return dict(re.findall(r"(\S+) +(Connecting|Connected|InGame|Disconnected|Zombie) +\d\d:\d\d:\d\d", new))
        raise SystemExit(f"{self.name} didn't answer listplayers:\n{self.text()[-6000:]}")


class Engine:
    def __init__(self, loader, dotnet, path, sig, key):
        self.loader, self.dotnet, self.path, self.sig, self.key = loader, dotnet, path, sig, key


class Client(Program):
    """Starts a client with the arguments and environment that Connector.cs in the launcher gives it, plus more logging
    and a small, slow window, because the processor draws it. The content comes from the zip players download, mounted by the loader itself."""

    SMALL = ("display.width=640", "display.height=480", "display.vsync=false", "display.max_fps=10")

    def __init__(self, name, engine, content, server, auth, login, log=None, settings=SMALL, extra_env=None):
        info = server.get("info")
        self.player = name if login else f"localhost@{name}"
        env = {
            "XDG_DATA_HOME": os.path.join(WORK, "data", name),
            "SS14_LOADER_OVERLAY_ZIP": content,
            "DOTNET_TieredPGO": "1",
            "DOTNET_ReadyToRun": "0",
            "DOTNET_MULTILEVEL_LOOKUP": "0",
            "DOTNET_ROOT": engine.dotnet,
            "XMODIFIERS": "@im=none",
        }
        os.makedirs(env["XDG_DATA_HOME"], exist_ok=True)
        if login:
            token, user = auth.account(name)
            env |= {
                "ROBUST_AUTH_TOKEN": token,
                "ROBUST_AUTH_USERID": user,
                "ROBUST_AUTH_PUBKEY": info["auth"]["public_key"],
                "ROBUST_AUTH_SERVER": auth.url,
            }
        args = [
            engine.loader, engine.path, engine.sig, engine.key,
            "--username", name,
            "--cvar", "display.compat=False",
            "--cvar", "launch.launcher=true",
            "--launcher",
            "--connect-address", f"udp://127.0.0.1:{server.port}",
            "--ss14-address", f"ss14://127.0.0.1:{server.port}",
        ]
        for key, value in (info.get("build") or {}).items():
            if value is not None and key != "acz":
                args += ["--cvar", f"build.{key}={value}"]
        for sawmill in ("res.mod", "res.typecheck", "net"):
            args += ["--loglevel", f"{sawmill}=Debug"]
        for setting in settings:
            args += ["--cvar", setting]
        super().__init__(log or name, args, env=env | (extra_env or {}), cwd=os.path.dirname(engine.loader))


class Results:
    def __init__(self):
        self.rows = []
        self.failed = False

    def add(self, what, ok, detail):
        self.rows.append((what, ok, detail))
        self.failed |= not ok
        say(f"{'PASS' if ok else 'FAIL'} {what}: {detail}")

    def write(self):
        lines = ["| Check | Result | Seen |", "|---|---|---|"]
        lines += [f"| {what} | {'Pass' if ok else '**Fail**'} | {detail} |" for what, ok, detail in self.rows]
        text = "\n".join(lines) + "\n"
        with open(os.path.join(LOGS, "summary.md"), "w", encoding="utf-8") as file:
            file.write(text)
        if summary := os.environ.get("GITHUB_STEP_SUMMARY"):
            with open(summary, "a", encoding="utf-8") as file:
                file.write(text)


def check_join(results, server, what, client, extra, stay=False):
    """Waits until the client has joined, and looks again 30 seconds later. `extra` checks its log for more. With `stay`
    the client goes on running."""
    started, joined = time.time(), None
    while time.time() - started < 300 and client.running and joined is None \
            and "Exception during handshake" not in client.text():
        if server.players().get(client.player) == "InGame":
            joined = time.time() - started
            say(f"{client.player} is InGame after {joined:.0f} s")

    if joined is not None:
        time.sleep(30)
    listed = server.players()
    text = client.text()
    problems = []
    if joined is None:
        problems.append("never listed as InGame")
    elif listed.get(client.player) != "InGame":
        problems.append(f"30 s later the server lists it as {listed.get(client.player)}")
    if not client.running:
        problems.append(f"the client exited with {client.process.returncode}")
    problems += [line.strip() for line in text.splitlines() if BAD.search(line)][:5]
    if problem := extra(text):
        problems.append(problem)
    others = [line.strip() for line in text.splitlines() if ERROR.search(line) and not BAD.search(line)]
    say(f"{client.name}: {len(others)} other error lines")
    for line in others[:15]:
        say(f"    {line[:300]}")
    detail = "; ".join(problem.replace("|", "/")[:300] for problem in problems) if problems else \
        f"InGame after {joined:.0f} s and 30 s later, {len(others)} unrelated error lines"
    results.add(what, not problems, detail)
    if problems:
        print(f"--- end of {client.name}.log\n{text[-5000:]}\n---", flush=True)
    if not stay:
        client.stop()


def check_round(results, server, client):
    """Readies everyone up, starts the round and looks again a minute after the server says it is running."""
    server.command("readyall")
    time.sleep(2)
    server.command("startround")
    started, running = time.time(), None
    while time.time() - started < 420 and server.running and running is None:
        time.sleep(3)
        try:
            if server.get("status")["run_level"] == 1:
                running = time.time() - started
        except OSError:
            pass  # Busy loading the map.
    if running is not None:
        say(f"the round runs after {running:.0f} s")
        time.sleep(60)
    listed = server.players() if server.running else {}
    text = client.text()
    problems = []
    if running is None:
        problems.append("the round never started")
    if listed.get(client.player) != "InGame":
        problems.append(f"the server lists the player as {listed.get(client.player)}")
    if not client.running:
        problems.append(f"the client exited with {client.process.returncode}")
    problems += [line.strip() for line in text.splitlines() if BAD.search(line)][:5]
    for line in [line.strip() for line in text.splitlines() if ERROR.search(line)][:15]:
        say(f"    {line[:300]}")
    for line in [line.strip() for line in server.text().splitlines() if client.player in line and "InGame" not in line][-15:]:
        say(f"    server: {line[:300]}")
    results.add("The official client stays while a round starts", not problems,
                "; ".join(problem.replace("|", "/")[:300] for problem in problems)
                or f"the round ran after {running:.0f} s, the player is InGame a minute later")
    if problems:
        print(f"--- end of {client.name}.log\n{text[-5000:]}\n---", flush=True)


def check_server_errors(results, server):
    """Exceptions the engine contained. Each is a fault, even though the game goes on."""
    lines = [line.strip() for line in server.text().splitlines()]
    for line in [line for line in lines if ERROR.search(line)][:30]:
        say(f"    {server.name}: {line[:400]}")
    found = [line for line in lines if "Caught exception" in line or "Exception in " in line or "out of PVS chunk" in line]
    results.add(f"No contained exception in the log of {server.name}", not found,
                "; ".join(line.replace("|", "/")[:300] for line in found[:5]) or "none")


def sandboxed(text):
    if "ENABLING sandboxing" not in text or "Verified assemblies" not in text:
        return "the log doesn't show the sandbox check"
    return None


def without_lupine(text):
    return sandboxed(text) or ("the log mentions Lupine" if re.search("lupine", text, re.IGNORECASE) else None)


def skipped(text):
    if f'Module "{PROOF}" has SkipIfSandboxedAttribute, ignoring.' not in text:
        return "the log doesn't show that the extra assembly was skipped"
    return sandboxed(text) or ("the extra assembly ran" if "lupine.proof: Loaded" in text else None)


def loaded(text):
    if "lupine.proof: Loaded, and knows lupine.client_build" not in text:
        return "the extra assembly didn't run"
    return sandboxed(text)


def sign(path):
    """Our engine zip isn't signed yet. The loader insists on a signature, so it gets one from a key made for this run."""
    key, public, signature = (os.path.join(WORK, name) for name in ("run.key", "run.pub", "run.sig"))
    subprocess.run(["openssl", "genpkey", "-algorithm", "ed25519", "-out", key], check=True)
    subprocess.run(["openssl", "pkey", "-in", key, "-pubout", "-out", public], check=True)
    subprocess.run(["openssl", "pkeyutl", "-sign", "-rawin", "-inkey", key, "-in", path, "-out", signature], check=True)
    os.remove(key)
    with open(signature, "rb") as file:
        return file.read().hex().upper(), public


def with_proof(content, marked):
    target = os.path.join(WORK, f"content-{'marked' if marked else 'unmarked'}.zip")
    shutil.copyfile(content, target)
    with zipfile.ZipFile(target, "a", zipfile.ZIP_DEFLATED) as archive:
        archive.write(os.path.join(WORK, f"proof-{str(marked).lower()}", f"{PROOF}.dll"), f"Assemblies/{PROOF}.dll")
        manifest = archive.read("manifest.yml").decode()
    if marked:
        # The way our client is to be told about such an assembly later. The official client has to ignore the key.
        folder = os.path.join(WORK, "manifest")
        os.makedirs(folder)
        with open(os.path.join(folder, "manifest.yml"), "w", encoding="utf-8") as file:
            file.write(f"{manifest.rstrip()}\nlupineAssemblies:\n- name: {PROOF}\n  protocol: 1\n")
        subprocess.run(["zip", "-q", target, "manifest.yml"], cwd=folder, check=True)
        with zipfile.ZipFile(target) as archive:
            say(f"manifest.yml with the extra assembly:\n{archive.read('manifest.yml').decode()}")
    return target


def constant(path, pattern):
    with open(os.path.join(ENGINE_SOURCE, path), encoding="utf-8") as file:
        return re.search(pattern, file.read()).group(1)


def run(results, auth, programs):
    def keep(program):
        programs.append(program)
        return program

    launcher = os.path.join(WORK, "launcher")
    with open(os.path.join(WORK, "official-engine.json"), encoding="utf-8") as file:
        published = json.load(file)
    official = Engine(
        os.path.join(launcher, "bin_x64", "SS14.Loader"), os.path.join(launcher, "dotnet_x64"),
        os.path.join(WORK, "official-engine.zip"), published["sig"], os.path.join(launcher, "bin_x64", "signing_key"))

    our_zip = os.path.join(ENGINE_SOURCE, "release", "Robust.Client_linux-x64.zip")
    ours = Engine(
        os.path.abspath("gantry/SS14.Loader/bin/Release/net10.0/linux-x64/publish/SS14.Loader"),
        os.environ["DOTNET_ROOT"], our_zip, *sign(our_zip))

    content = os.path.join(RELEASE, "SS14.Client.zip")
    marked, unmarked = with_proof(content, True), with_proof(content, False)
    version = constant("MSBuild/Robust.Engine.Version.props", r"<Version>([^<]+)</Version>")
    number = constant("MSBuild/Lupine.Version.props", r"<LupineBuildNumber>([^<]+)<")
    refusal = constant("Robust.Shared/Network/LupineHandshake.cs", r'NotLupine =\s*"([^"]+)"')

    folder = os.path.join(WORK, "wolfgate-server")
    with zipfile.ZipFile(os.path.join(RELEASE, "SS14.Server_linux-x64.zip")) as archive:
        archive.extractall(folder)
    os.chmod(os.path.join(folder, "Robust.Server"), 0o755)

    build = {"build.engine_version": version, "build.fork_id": "wolfgate", "build.version": "join-proof"}
    server = keep(Server("server-wolfgate", folder, 1212, auth, build))
    status = server.wait()
    info = server.get("info")
    say(f"/info: {json.dumps(info)}")
    say(f"/status: {json.dumps(status)}")
    right = {"build": f"lupine-{version}-{number}"}
    results.add("Our server names its build in /info and /status",
                all(page.get("lupine", {}).get("build") == right["build"] for page in (info, status)),
                f"{info.get('lupine')}, engine_version {info['build']['engine_version']}")
    say(f"The official engine is {published['version']}")

    def join(what, name, engine, zip_path, login, extra):
        check_join(results, server, what, keep(Client(name, engine, zip_path, server, auth, login)), extra)

    join("The official client joins as a guest", "OfficialGuest", official, content, False, without_lupine)
    join("The official client joins with a login", "OfficialLogin", official, content, True, without_lupine)
    if results.failed:
        say("Stopping here: the official client has to join first.")
        return

    join("Our client joins with a login", "OurLogin", ours, content, True, sandboxed)
    join("The official client skips the marked assembly and joins", "OfficialSkips", official, marked, False, skipped)
    join("Our client, for now, skips the marked assembly too and joins", "OurSkips", ours, marked, False, skipped)
    join("Our client loads the same assembly without the mark, sandbox on, and joins",
         "OurLoads", ours, unmarked, False, loaded)

    # The other half of that proof: the member really is missing from the official engine.
    client = keep(Client("OfficialUnmarked", official, unmarked, server, auth, False))
    end = time.time() + 120
    while client.running and time.time() < end and "failed type checks" not in client.text():
        time.sleep(1)
    time.sleep(3)
    found = [line.strip() for line in client.text().splitlines() if "Sandbox violation" in line or "failed type checks" in line]
    results.add("The official client rejects that assembly without the mark",
                bool(found) and client.player not in server.players(), "; ".join(found[:3]).replace("|", "/")[:400])
    client.stop()

    # A round with a player in it, and the server starting again under that player.
    client = keep(Client("OfficialRound", official, content, server, auth, True))
    check_join(results, server, "The official client joins again, for a round", client, without_lupine, stay=True)
    check_round(results, server, client)
    server.stop()
    time.sleep(20)
    results.add("The official client is still running after the server has gone", client.running,
                "running" if client.running else f"exited with {client.process.returncode}")
    client.stop()
    check_server_errors(results, server)

    server = keep(Server("server-wolfgate-again", folder, 1212, auth, build))
    server.wait()
    for engine, name in ((official, "OfficialRound"), (ours, "OurLogin")):
        who = "The official client" if engine is official else "Our client"
        check_join(results, server, f"{who} joins with the same account after the server has started again",
                   keep(Client(name, engine, content, server, auth, True, log=f"{name}-again")), sandboxed)
    server.stop()
    check_server_errors(results, server)

    upstream = keep(Server("server-upstream", os.path.join(WORK, "upstream-server"), 1213, auth, {}))
    upstream.wait()
    info = upstream.get("info")
    say(f"/info: {json.dumps(info)}")
    results.add("The other server runs upstream's engine", "lupine" not in info, f"engine_version {info['build']['engine_version']}")
    used = auth.tokens_used
    client = keep(Client("OurRefuses", ours, content, upstream, auth, True))
    end = time.time() + 240
    while client.running and time.time() < end and refusal not in client.text():
        time.sleep(1)
    time.sleep(5)
    text, listed = client.text(), upstream.players()
    problems = []
    if refusal not in text:
        problems.append("the text isn't in the client's log")
        print(f"--- end of {client.name}.log\n{text[-5000:]}\n---", flush=True)
    if auth.tokens_used != used:
        problems.append("the login token was used")
    if listed:
        problems.append(f"the server lists {listed}")
    if not client.running:
        problems.append(f"the client exited with {client.process.returncode}")
    results.add("Our client refuses the server on upstream's engine, before the token is used",
                not problems, "; ".join(problems) or refusal)


def remove_tokens(results, auth):
    """Nothing should ever write a token to a log. If something does, it doesn't leave this machine."""
    for name in os.listdir(LOGS):
        path = os.path.join(LOGS, name)
        with open(path, "rb") as file:
            data = file.read()
        for token in auth.accounts:
            if token.encode() in data:
                data = data.replace(token.encode(), b"[token]")
                results.add("No login token in the logs", False, name)
        with open(path, "wb") as file:
            file.write(data)


def main():
    os.makedirs(LOGS)
    results, auth, programs = Results(), Auth(), []
    threading.Thread(target=watch_memory, args=(programs,), daemon=True).start()
    try:
        run(results, auth, programs)
    finally:
        for program in programs:
            program.stop()
        remove_tokens(results, auth)
        results.write()
    sys.exit(1 if results.failed else 0)


if __name__ == "__main__":
    main()
