#!/usr/bin/env python3
# SPDX-License-Identifier: AGPL-3.0-or-later
"""Takes connections away from real official clients and watches what they do. See rejoin-proof.yml.

Usage: rejoin.py line|many|refused|giveup"""
import glob
import json
import os
import re
import subprocess
import sys
import threading
import time
import zipfile

import join
from join import ERROR, LOGS, WORK, Auth, Client, Engine, Results, Server, say

PORT = 1212
HERE = os.path.dirname(os.path.abspath(__file__))
REDIALS = os.path.join(WORK, "redials")
NORMAL = ("display.width=1280", "display.height=720", "display.vsync=false", "display.max_fps=10")

# From the README of Wolfgate's Reconnect module: the shortest pause before each try. The longest is twice that.
LINE_PAUSES = (3, 10, 25, 45)
RESTART_PAUSES = (20, 25, 30, 40, 50, 60, 60, 60, 60, 60)
RELAUNCH = (2, 20)

ATTEMPT = re.compile(r"net: Attempting to connect to")
ENDED = re.compile(r'net: .*Status changed to Disconnected, reason: "?(.*?)"?$')


class Follower:
    """Notes when each line of a log arrived."""

    def __init__(self, program):
        self.program = program
        self.lines = []
        threading.Thread(target=self.follow, daemon=True).start()

    def follow(self):
        rest = ""
        with open(self.program.path, encoding="utf-8", errors="replace") as log, \
                open(self.program.path.removesuffix(".log") + ".times.log", "w", encoding="utf-8") as out:
            while True:
                text = log.read()
                if not text:
                    if self.program.file.closed:
                        return
                    time.sleep(0.1)
                    continue
                now = time.time()
                *whole, rest = (rest + text).split("\n")
                for line in whole:
                    line = join.ANSI.sub("", line).rstrip()
                    self.lines.append((now, line))
                    out.write(f"{time.strftime('%H:%M:%S', time.localtime(now))}.{int(now * 1000) % 1000:03} {line}\n")
                out.flush()

    def find(self, pattern, since=0.0):
        pattern = re.compile(pattern) if isinstance(pattern, str) else pattern
        return [(at, match) for at, line in list(self.lines) if at >= since and (match := pattern.search(line))]


def until(condition, seconds, step=0.5):
    end = time.time() + seconds
    while time.time() < end:
        if value := condition():
            return value
        time.sleep(step)
    return condition()


class Player:
    """An official client on a screen of its own, started again whenever it asks the launcher to."""

    def __init__(self, test, name, number):
        self.test, self.name = test, name
        self.starts, self.redials = 0, []
        self.logs = []
        self.display = f":{90 + number}"
        self.screen = subprocess.Popen(["Xvfb", self.display, "-screen", "0", "1280x720x24"], stderr=subprocess.DEVNULL)
        time.sleep(1)
        self.start()

    def start(self):
        self.starts += 1
        self.client = Client(
            self.name, self.test.engine, self.test.content, self.test.server, self.test.auth, True,
            log=f"{self.name}-{self.starts}", settings=NORMAL, extra_env={
                "DISPLAY": self.display,
                "SS14_LAUNCHER_PATH": os.path.join(HERE, "launcher_stand_in.py"),
                "JOIN_PROOF_REDIALS": REDIALS,
                "JOIN_PROOF_CLIENT": self.name,
            })
        self.test.programs.append(self.client)
        self.log = Follower(self.client)
        self.logs.append(self.log)

    def check_redial(self):
        """Does what the launcher does when the game calls it."""
        for path in sorted(glob.glob(os.path.join(REDIALS, f"{self.name}-*.json"))):
            with open(path, encoding="utf-8") as file:
                call = json.load(file)
            os.remove(path)
            words = [bytes.fromhex(word[1:]).decode() if word[:1] in "RC" else word for word in call["args"]]
            say(f"{self.name} called the launcher: {words}")
            call["words"] = words
            call["closed"] = until(lambda: not self.client.running, 30) is True
            self.redials.append(call)
            self.client.stop()
            self.start()

    def joined(self):
        self.check_redial()
        return self.test.server.players().get(self.name) == "InGame"

    def wait_joined(self, seconds=300):
        started = time.time()
        found = until(self.joined, seconds, 1)
        say(f"{self.name} {'is InGame' if found else 'is NOT in the game'} after {time.time() - started:.0f} s")
        return bool(found)

    def attempts(self, since):
        return sorted(at for log in self.logs for at, _ in log.find(ATTEMPT, since))

    def ends(self, since):
        return sorted((at, match.group(1)) for log in self.logs for at, match in log.find(ENDED, since))

    def pauses(self, since):
        """The time from each end of a connection or try to the try after it."""
        found, ends = [], self.ends(since)
        for attempt in self.attempts(since):
            before = [at for at, _ in ends if at <= attempt]
            if before:
                found.append(attempt - before[-1])
        return found

    def picture(self, what):
        path = os.path.join(LOGS, f"{self.test.scenario}-{what}.png")
        subprocess.run(["import", "-display", self.display, "-window", "root", path], check=False)
        say(f"picture: {os.path.basename(path)}")

    def click(self, x, y):
        env = {**os.environ, "DISPLAY": self.display}
        subprocess.run(["xdotool", "mousemove", str(x), str(y)], env=env, check=False)
        time.sleep(0.5)
        subprocess.run(["xdotool", "click", "1"], env=env, check=False)

    def key(self, name):
        env = {**os.environ, "DISPLAY": self.display}
        window = subprocess.run(["xdotool", "search", "--name", "."], env=env, capture_output=True, text=True).stdout.split()
        if window:
            subprocess.run(["xdotool", "windowfocus", window[-1]], env=env, check=False)
        time.sleep(0.3)
        subprocess.run(["xdotool", "key", name], env=env, check=False)

    def close_windows(self):
        """A new player gets several windows in the lobby, and they stay open over the connect screen."""
        for _ in range(8):
            self.key("Escape")
            time.sleep(0.7)
        self.picture(f"{self.name.lower()}-lobby")


class Test:
    def __init__(self, scenario, results, auth, programs):
        self.scenario, self.results, self.auth, self.programs = scenario, results, auth, programs
        self.players, self.server_starts = [], 0

        launcher = os.path.join(WORK, "launcher")
        with open(os.path.join(WORK, "official-engine.json"), encoding="utf-8") as file:
            published = json.load(file)
        self.engine = Engine(
            os.path.join(launcher, "bin_x64", "SS14.Loader"), os.path.join(launcher, "dotnet_x64"),
            os.path.join(WORK, "official-engine.zip"), published["sig"], os.path.join(launcher, "bin_x64", "signing_key"))
        self.version = published["version"]
        self.content = os.path.join(join.RELEASE, "SS14.Client.zip")
        self.folder = os.path.join(WORK, "wolfgate-server")
        with zipfile.ZipFile(os.path.join(join.RELEASE, "SS14.Server_linux-x64.zip")) as archive:
            archive.extractall(self.folder)
        os.chmod(os.path.join(self.folder, "Robust.Server"), 0o755)
        self.start_server()

    def start_server(self):
        self.server_starts += 1
        name = "server" if self.server_starts == 1 else f"server-again{self.server_starts}"
        self.server = Server(name, self.folder, PORT, self.auth, {
            "build.engine_version": self.version, "build.fork_id": "wolfgate", "build.version": "rejoin-proof",
            # As on the live server, where files have a channel of their own.
            "transfer.http": "true", "transfer.http_endpoint": f"http://127.0.0.1:{PORT}/",
        })
        self.programs.append(self.server)
        self.server_log = Follower(self.server)
        self.server.wait()
        say(f"{name} is up")

    def stop_server(self):
        """The clean way, which tells the players."""
        self.server.command("shutdown")
        stopped = until(lambda: not self.server.running, 60)
        say(f"{self.server.name} {'has stopped' if stopped else 'did not stop'}")
        self.server.stop()

    def player(self, name):
        player = Player(self, name, len(self.players))
        self.players.append(player)
        return player

    def add(self, what, problems, detail):
        self.results.add(what, not problems, "; ".join(problems) if problems else detail)

    def start_round(self):
        self.server.command("readyall")
        time.sleep(2)
        self.server.command("startround")

        def running():
            try:
                return self.server.get("status")["run_level"] == 1
            except OSError:
                return False
        started = until(running, 420, 3)
        say("the round runs" if started else "the round did NOT start")
        time.sleep(30)
        return started

    def server_errors(self, since=0.0):
        for at, match in self.server_log.find(r"\[(?:ERRO|FATL)\].*|Unhandled exception.*", since)[:20]:
            say(f"    server {time.strftime('%H:%M:%S', time.localtime(at))}: {match.group(0)[:300]}")


def seconds(values):
    return ", ".join(f"{value:.1f}" for value in values) or "none"


def check_pauses(measured, shortest):
    """The client draws ten frames a second and may be busy, so a pause can end a little late."""
    return [f"pause {number} was {pause:.1f} s, not {low} to {2 * low} s"
            for number, (pause, low) in enumerate(zip(measured, shortest), 1)
            if not low - 0.5 <= pause <= 2 * low + 2.5]


def cut(protocols, on):
    for protocol in protocols:
        for side in ("--dport", "--sport"):
            subprocess.run(["sudo", "iptables", "-I" if on else "-D", "INPUT", "-i", "lo", "-p", protocol, side, str(PORT),
                            "-j", "DROP"], check=True)
    say(f"the line is {'cut' if on else 'back'} ({' and '.join(protocols)})")


def user_ids(test, name):
    return {match.group(1) for _, match in test.server_log.find(rf'Approved .* with username "{name}" user ID "([^"]+)"')}


def line_cut(test, player, where, protocols, picture=None):
    since, starts = time.time(), player.starts
    cut(protocols, True)
    lost = until(lambda: player.ends(since), 60, 0.2) if picture else None
    if lost:
        time.sleep(1.5)
        player.picture(picture)
    time.sleep(max(0, since + 40 - time.time()))
    cut(protocols, False)
    back = time.time()
    until(lambda: player.ends(since), 60)
    joined = player.wait_joined(240)
    took = time.time() - back
    time.sleep(20)
    ends, pauses = player.ends(since), player.pauses(since)
    say(f"ends: {[(round(at - since, 1), reason[:80]) for at, reason in ends]}, pauses: {seconds(pauses)}")
    problems = check_pauses(pauses, LINE_PAUSES)
    if not ends:
        problems.append("the client never noticed the cut")
    if not joined or not player.joined():
        problems.append("the client didn't come back")
    if player.starts != starts:
        problems.append("the game was started again")
    if len(user_ids(test, player.name)) != 1:
        problems.append(f"accounts: {user_ids(test, player.name)}")
    test.add(f"Line cut for 40 s {where} ({' and '.join(protocols)})", problems,
             f"lost after {ends[0][0] - since if ends else 0:.0f} s, tries after pauses of {seconds(pauses)} s, "
             f"in the game {took:.0f} s after the line came back, same account")


def restart(test, players, where, down=20, picture=None):
    since = time.time()
    before = {player.name: (player.starts, len(player.redials)) for player in players}
    test.stop_server()
    until(lambda: all(player.ends(since) for player in players), 40)
    ended = {player.name: player.ends(since) for player in players}
    if picture:
        time.sleep(3)
        players[0].picture(picture)
    time.sleep(down)
    test.start_server()

    missing = set(player.name for player in players)
    end = time.time() + 600
    while missing and time.time() < end:
        for player in players:
            player.check_redial()
        listed = test.server.players()
        missing = {name for name in missing if listed.get(name) != "InGame"}
    time.sleep(20)
    listed = test.server.players()

    firsts, relaunches = [], []
    for player in players:
        starts, redials = before[player.name]
        calls = player.redials[redials:]
        # The new process connects at once, which isn't one of the plan's tries.
        old = player.logs[starts - 1]
        attempts = [at for at, _ in old.find(ATTEMPT, since)]
        ends = [(at, match.group(1)) for at, match in old.find(ENDED, since)]
        pauses = [attempt - max(at for at, _ in ends if at <= attempt) for attempt in attempts if ends and ends[0][0] <= attempt]
        say(f"{player.name}: ends {[(round(at - since, 1), reason[:120]) for at, reason in ends]}, "
            f"pauses {seconds(pauses)}, launcher called {len(calls)} time(s)")
        problems = check_pauses(pauses, RESTART_PAUSES)
        if not ended[player.name] or "Server shutting down" not in ended[player.name][0][1]:
            problems.append(f"the first end was {ended[player.name][:1]}")
        if len(calls) != 1:
            problems.append(f"the launcher was called {len(calls)} times")
        wait = None
        for call in calls:
            wait = call["time"] - ends[-1][0]
            relaunches.append(call["time"] - since)
            if "Token decryption failed" not in ends[-1][1]:
                problems.append(f"the last end before the launcher was {ends[-1][1][:120]}")
            if not RELAUNCH[0] - 0.5 <= wait <= RELAUNCH[1] + 2.5:
                problems.append(f"the launcher was called after {wait:.1f} s, not 2 to 20 s")
            if call["words"][:2] != ["--commands", ":RedialWait"] or call["words"][-1].rstrip("/") != f"ss14://127.0.0.1:{PORT}":
                problems.append(f"the launcher got {call['words']}")
            if not call["closed"]:
                problems.append("the old game kept running")
            if call["leaked"]:
                problems.append(f"the launcher got {call['leaked']}")
        if listed.get(player.name) != "InGame":
            problems.append("the player isn't in the game")
        if attempts:
            firsts.append(attempts[0] - since)
        test.add(f"Server restarted {where}: {player.name}", problems,
                 f"tries after pauses of {seconds(pauses)} s, launcher called {wait or 0:.1f} s after the changed key, in the game again")
    return firsts, relaunches


def check_steps(test, joined_logs):
    """Compares `joinsteps` with what the logs say happened on this server."""
    since = time.time()
    test.server.command("joinsteps")
    time.sleep(4)
    counts = [(int(match.group(1)), int(match.group(2)))
              for _, match in test.server_log.find(r": (\d+) reached, (\d+) stopped here", since)]
    for _, match in test.server_log.find(r".*(?:reached, \d+ stopped here|joining too often).*", since):
        say(f"    {match.group(0)}")
    started = test.server_log.lines[0][0]
    contact = sum(len(log.find(rf'127\.0\.0\.1:{PORT}.*Status changed to Connected', started)) for log in joined_logs)
    denied = sum(len(log.find(r"Status changed to Disconnected.*Connect denied", started)) for log in joined_logs)
    approved = len(test.server_log.find(r"net: Approved "))
    channel = len(test.server_log.find(r'net: "?127\.0\.0\.1:\d+"?: Connected$'))
    wanted = [contact, approved + denied, approved, channel, channel, channel]
    say(f"from the logs: contact {contact}, denied {denied}, approved {approved}, connected {channel}")
    problems = [] if [reached for reached, _ in counts] == wanted else [f"reached {[c[0] for c in counts]}, the logs say {wanted}"]
    if len(counts) == 6 and counts[1][1] != denied:
        problems.append(f"{counts[1][1]} stopped at the login, the logs say {denied}")
    test.add("joinsteps matches the logs", problems, f"reached {[c[0] for c in counts]}, stopped {[c[1] for c in counts]}")


def scenario_line(test):
    player = test.player("Alpha")
    if not player.wait_joined():
        test.add("The client joins", ["it didn't"], "")
        return
    time.sleep(10)
    player.close_windows()
    line_cut(test, player, "in the lobby", ("udp",), "countdown-line")
    restart(test, [player], "in the lobby", picture="countdown-restart")
    if not test.start_round():
        test.add("A round starts", ["it didn't"], "")
        return
    line_cut(test, player, "in a round", ("udp", "tcp"))
    test.server_errors()
    check_steps(test, player.logs)
    restart(test, [player], "in a round")
    test.server_errors()


def scenario_many(test):
    players = []
    for name in ("Alpha", "Bravo", "Charlie"):
        with open("/proc/meminfo", encoding="ascii") as file:
            memory = {line.split(":")[0]: int(line.split()[1]) // 1024 for line in file}
        if memory["MemAvailable"] + memory["SwapFree"] < 12000:
            say(f"no room for {name}")
            break
        player = test.player(name)
        if not player.wait_joined(420):
            test.add(f"{name} joins", ["it didn't"], "")
            return
        players.append(player)
    time.sleep(15)
    firsts, relaunches = restart(test, players, f"with {len(players)} clients")
    gaps = sorted(relaunches)
    closest = min((b - a for a, b in zip(gaps, gaps[1:])), default=0)
    test.add(f"{len(players)} clients don't come back at the same moment", [] if closest > 0.5 else [f"{closest:.1f} s apart"],
             f"first tries {seconds(sorted(firsts))} s after the stop, launcher called at {seconds(gaps)} s")


def no_tries(test, player, what, since, wait, wanted):
    ends = player.ends(since)
    tries = [at for at in player.attempts(since) if ends and at > ends[0][0]]
    problems = []
    if not ends or wanted not in ends[0][1]:
        problems.append(f"the connection ended with {ends[:1]}, expected {wanted!r}")
    if tries:
        problems.append(f"it tried again {seconds(at - ends[0][0] for at in tries)} s later")
    if player.redials:
        problems.append("it called the launcher")
    if not player.client.running:
        problems.append(f"the client exited with {player.client.process.returncode}")
    test.add(what, problems, f"no try in {wait:.0f} s, the client runs on. Reason: {ends[0][1][:150] if ends else ''}")


def scenario_refused(test):
    # The clean leave first, while only one client needs the processor.
    leaver = test.player("Leaver")
    leaver.wait_joined()
    time.sleep(10)
    leaver.close_windows()
    since = time.time()
    if where := os.environ.get("LEAVE_BUTTON"):
        leaver.click(*where.split(","))
        until(lambda: leaver.ends(since), 10)
        time.sleep(5)
        leaver.picture("after-leaving")
        reasons = [match.group(1) for _, match in test.server_log.find(r'net: .*: Disconnected \("(.*)"\)', since)]
        errors = [match.group(0) for _, match in test.server_log.find(r".*(?:\[ERRO\]|transfer socket).*", since)]
        wait = 120
        time.sleep(wait)
        problems = [] if reasons == ["Disconnect command used."] else [f"the server log says {reasons}"]
        problems += [f"the server log has {line[:200]}" for line in errors[:3]]
        if leaver.attempts(since):
            problems.append("it tried again")
        test.add("The Leave button leaves cleanly, and the client stays out", problems, f"server log: {reasons}, no try in {wait} s")
    else:
        test.add("The Leave button", ["LEAVE_BUTTON isn't set; see refused-leaver-lobby.png"], "")
    leaver.client.stop()

    kicked = test.player("Kicked")
    kicked.wait_joined()
    banned = test.player("Banned")
    banned.wait_joined()
    time.sleep(10)
    kicked.close_windows()
    # The other one keeps them, to show what is left of the connect screen then.
    since = time.time()
    test.server.command("kick Kicked \"Enough for today\"")
    test.server.command("ban Banned \"Broke the rules\" 60")
    time.sleep(15)
    kicked.picture("kicked")
    banned.picture("banned")
    wait = 200
    time.sleep(max(0, since + wait - time.time()))
    no_tries(test, kicked, "After a kick", since, wait, "Enough for today")
    no_tries(test, banned, "After a ban", since, wait, "are banned from playing here")
    kicked.client.stop()
    banned.client.stop()

    since = time.time()
    banned.start()
    until(lambda: banned.ends(since), 180)
    time.sleep(5)
    banned.picture("failed-join")
    time.sleep(90)
    no_tries(test, banned, "A banned player who joins again is refused once", since, 90, "Connect denied")
    banned.client.stop()

    first = test.player("Twice")
    first.wait_joined()
    time.sleep(10)
    first.close_windows()
    since = time.time()
    second = Player.__new__(Player)
    second.test, second.name, second.starts, second.redials, second.logs = test, "Twice", 10, [], []
    second.display = ":99"
    second.screen = subprocess.Popen(["Xvfb", ":99", "-screen", "0", "1280x720x24"], stderr=subprocess.DEVNULL)
    time.sleep(1)
    second.start()
    until(lambda: first.ends(since), 300)
    lost = time.time()
    time.sleep(8)
    first.picture("second-login")
    time.sleep(wait)
    no_tries(test, first, "After a second login with the same account", since, time.time() - lost, "Another connection")
    test.add("The second login stays", [] if second.joined() and not second.ends(since) else [f"it ended: {second.ends(since)}"],
             "InGame all the time")
    test.server_errors()
    check_steps(test, [log for player in (*test.players, second) for log in player.logs])


def gives_up(test, player, what, since, shortest, limit, picture):
    def done():
        player.check_redial()
        attempts = len(player.attempts(since))
        return attempts >= len(shortest) and len(player.ends(since)) > attempts
    until(done, limit, 2)
    time.sleep(3)
    player.picture(picture)
    quiet = 2 * shortest[-1] + 30
    time.sleep(quiet)
    attempts, pauses = player.attempts(since), player.pauses(since)
    problems = check_pauses(pauses, shortest)
    if len(attempts) != len(shortest):
        problems.append(f"{len(attempts)} tries, not {len(shortest)}")
    if not player.client.running:
        problems.append(f"the client exited with {player.client.process.returncode}")
    if player.redials:
        problems.append("it called the launcher")
    test.add(what, problems, f"{len(attempts)} tries in {(attempts[-1] - since) / 60 if attempts else 0:.1f} min after pauses of "
                             f"{seconds(pauses)} s, then nothing for {quiet} s, and the client runs on")


def scenario_giveup(test):
    player = test.player("Alpha")
    if not player.wait_joined():
        test.add("The client joins", ["it didn't"], "")
        return
    time.sleep(10)
    player.close_windows()
    since = time.time()
    cut(("udp", "tcp"), True)
    gives_up(test, player, "The line stays cut", since, LINE_PAUSES, 420, "gave-up-line")
    cut(("udp", "tcp"), False)
    player.client.stop()
    test.server_errors()

    player.start()
    if not player.wait_joined():
        test.add("The client joins again", ["it didn't"], "")
        return
    time.sleep(10)
    player.close_windows()
    since = time.time()
    test.stop_server()
    gives_up(test, player, "The server stays down", since, RESTART_PAUSES, 1500, "gave-up-restart")


def main():
    scenario = sys.argv[1]
    os.makedirs(LOGS)
    os.makedirs(REDIALS)
    os.chmod(os.path.join(HERE, "launcher_stand_in.py"), 0o755)
    results, auth, programs = Results(), Auth(), []
    threading.Thread(target=join.watch_memory, args=(programs,), daemon=True).start()
    try:
        test = Test(scenario, results, auth, programs)
        globals()[f"scenario_{scenario}"](test)
    finally:
        for program in programs:
            program.stop()
        time.sleep(1)
        join.remove_tokens(results, auth)
        results.write()
    sys.exit(1 if results.failed else 0)


main()
