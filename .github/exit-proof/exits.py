#!/usr/bin/env python3
# SPDX-License-Identifier: AGPL-3.0-or-later
"""Ends real official clients in every way we can think of, and writes down what the launcher gets to see: the exit code, and whether the
game said "Shutting down!" before. See exit-proof.yml. Uses the server, the client and the accounts of join.py as they are."""
import glob
import json
import os
import signal
import subprocess
import sys
import threading
import time
import zipfile

sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "join-proof"))
import join  # noqa: E402
from join import LOGS, WORK, Auth, Client, Engine, Results, Server, say  # noqa: E402

WINDOWS = os.name == "nt"
PORT = 1212
HERE = os.path.dirname(os.path.abspath(__file__))
REDIALS = os.path.join(WORK, "redials")
SETTINGS = ["display.width=1280", "display.height=720", "display.vsync=false", "display.max_fps=10"]
if WINDOWS:
    # Through Direct3D, which Windows can draw without a graphics card.
    SETTINGS += ["display.angle=true", "display.angle_custom_swap_chain=false", "display.egl=true", "display.compat=true"]
LEAVE_BUTTON = (90, 609)
SAID_SO = "Shutting down!"


def until(condition, seconds, step=0.5):
    end = time.time() + seconds
    while time.time() < end:
        if value := condition():
            return value
        time.sleep(step)
    return condition()


# ---- Windows ----

if WINDOWS:
    import ctypes
    from ctypes import wintypes

    user32 = ctypes.windll.user32

    def windows_of(pid):
        found = []

        @ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)
        def visit(window, _):
            owner = wintypes.DWORD()
            user32.GetWindowThreadProcessId(window, ctypes.byref(owner))
            if owner.value == pid and user32.IsWindowVisible(window):
                found.append(window)
            return True
        user32.EnumWindows(visit, 0)
        return found


class Test:
    def __init__(self, results, auth, programs):
        self.results, self.auth, self.programs = results, auth, programs
        self.count, self.rows, self.server_starts = 0, [], 0
        with open(os.path.join(WORK, "engine.json"), encoding="utf-8") as file:
            engine = json.load(file)
        loader = os.path.join(WORK, "loader", "SS14.Loader" + (".exe" if WINDOWS else ""))
        self.engine = Engine(loader, os.environ["DOTNET_ROOT"], os.path.join(WORK, "engine.zip"), engine["sig"],
                             os.path.abspath(os.path.join("gantry", "SS14.Launcher", "signing_key")))
        self.version = engine["version"]
        self.content = os.path.join(join.RELEASE, "SS14.Client.zip")
        self.folder = os.path.join(WORK, "wolfgate-server")
        rid = "win-x64" if WINDOWS else "linux-x64"
        with zipfile.ZipFile(os.path.join(join.RELEASE, f"SS14.Server_{rid}.zip")) as archive:
            archive.extractall(self.folder)
        if not WINDOWS:
            os.chmod(os.path.join(self.folder, "Robust.Server"), 0o755)
        self.stand_in = self.make_stand_in()
        self.start_server()

    @staticmethod
    def make_stand_in():
        script = os.path.join(os.path.dirname(HERE), "join-proof", "launcher_stand_in.py")
        if not WINDOWS:
            os.chmod(script, 0o755)
            return script
        path = os.path.join(WORK, "launcher.cmd")
        with open(path, "w", encoding="utf-8") as file:
            file.write(f'@"{sys.executable}" "{script}" %*\n')
        return path

    def start_server(self):
        self.server_starts += 1
        name = "server" if self.server_starts == 1 else f"server-again{self.server_starts}"
        self.server = Server(name, self.folder, PORT, self.auth,
                             {"build.engine_version": self.version, "build.fork_id": "wolfgate", "build.version": "exit-proof"})
        self.programs.append(self.server)
        self.server.wait()
        say(f"{name} is up")

    def start_client(self, wait=True, display=":90"):
        self.count += 1
        self.trigger = os.path.join(WORK, f"trigger-{self.count}")
        name = f"Client{self.count}"
        client = Client(name, self.engine, self.content, self.server, self.auth, True, settings=SETTINGS, extra_env={
            "DISPLAY": display,
            "DOTNET_STARTUP_HOOKS": os.path.join(WORK, "hook", "ExitProofHook.dll"),
            "EXIT_PROOF_TRIGGER": self.trigger,
            "SS14_LAUNCHER_PATH": self.stand_in,
            "JOIN_PROOF_REDIALS": REDIALS,
            "JOIN_PROOF_CLIENT": name,
        })
        self.programs.append(client)
        if wait:
            joined = until(lambda: not client.running or self.server.players().get(name) == "InGame", 420, 1)
            if not joined or not client.running:
                print(client.text()[-8000:], flush=True)
                raise SystemExit(f"{name} never joined, exit code {client.process.poll()}")
            say(f"{name} is InGame")
            time.sleep(8)
        return client

    def end(self, what, kind, client, action, seconds=120):
        """Does it, and notes what is left. `kind` is quit, crash, or system."""
        since = time.time()
        action()
        ended = until(lambda: not client.running, seconds, 0.2)
        code = client.process.poll()
        time.sleep(1)
        said_so = SAID_SO in client.text()
        client.stop()
        if not ended:
            self.results.add(what, False, f"still running after {seconds} s")
            return
        self.rows.append((what, kind, code, said_so))
        # What Gantry would conclude: a crash ends with an error, and the game didn't say goodbye.
        crash = code != 0 and not said_so
        fits = crash if kind == "crash" else not crash if kind == "quit" else True
        self.results.add(what, fits, f"exit code {code} (0x{code & 0xFFFFFFFF:08X}), "
                                     f"{'said' if said_so else 'did not say'} \"{SAID_SO}\", {time.time() - since - 1:.1f} s")

    def crash(self, how):
        with open(self.trigger + ".part", "w", encoding="utf-8") as file:
            file.write(how)
        os.replace(self.trigger + ".part", self.trigger)


def close_window(client):
    """What the X of the window does."""
    if WINDOWS:
        for window in windows_of(client.process.pid):
            user32.PostMessageW(window, 0x0010, 0, 0)  # WM_CLOSE
        return
    # There is no window manager here, so this sends what one would.
    from Xlib import X, display, error, protocol
    screen = display.Display()
    protocols, delete = screen.intern_atom("WM_PROTOCOLS"), screen.intern_atom("WM_DELETE_WINDOW")
    windows, asked = [screen.screen().root], 0
    while windows:
        window = windows.pop()
        try:
            windows += window.query_tree().children
            wanted = window.get_full_property(protocols, X.AnyPropertyType)
        except error.XError:
            continue
        if wanted is not None and delete in wanted.value:
            window.send_event(protocol.event.ClientMessage(window=window, client_type=protocols, data=(32, [delete, X.CurrentTime, 0, 0, 0])))
            asked += 1
    screen.flush()
    screen.close()
    say(f"asked {asked} window(s) to close")


def end_session(client):
    """What Windows sends to every window at a log off."""
    for window in windows_of(client.process.pid):
        answer = user32.SendMessageTimeoutW(window, 0x0011, 0, 0x80000000, 2, 5000, None)  # WM_QUERYENDSESSION, log off
        user32.SendMessageTimeoutW(window, 0x0016, 1, 0x80000000, 2, 5000, None)  # WM_ENDSESSION
        say(f"asked window {window}: {answer}")


def click(x, y):
    subprocess.run(["xdotool", "mousemove", str(x), str(y)], check=False)
    time.sleep(0.5)
    subprocess.run(["xdotool", "click", "1"], check=False)


def run(test):
    for number in (1, 2, 3):
        client = test.start_client()
        test.end(f"Window closed in the lobby, {number}", "quit", client, lambda c=client: close_window(c))

    client = test.start_client()
    if WINDOWS:
        test.server.command(f'kick {client.player} "Enough for today"')
    else:
        for _ in range(8):
            subprocess.run(["xdotool", "key", "Escape"], check=False)
            time.sleep(0.7)
        click(*LEAVE_BUTTON)
    gone = until(lambda: test.server.players().get(client.player) != "InGame", 30, 1)
    say(f"{client.player} {'has left the server' if gone else 'is STILL in the game'}")
    time.sleep(5)
    subprocess.run(["import", "-window", "root", os.path.join(LOGS, "left.png")], check=False) if not WINDOWS else None
    test.end("Out of the server first, then the window closed", "quit", client, lambda: close_window(client))
    if not gone:
        test.results.add("The player left the server", False, "it didn't")

    client = test.start_client()
    test.server.command("readyall")
    time.sleep(2)
    test.server.command("startround")
    until(lambda: test.server.get("status")["run_level"] == 1, 420, 3)
    time.sleep(40)
    test.end("Window closed in a round", "quit", client, lambda: close_window(client))

    # Rejoining after a restart: the game calls the launcher and closes itself.
    client = test.start_client()
    test.server.command("shutdown")
    until(lambda: not test.server.running, 60)
    test.server.stop()
    time.sleep(5)
    test.start_server()
    test.end("Handed over to the launcher after a server restart", "quit", client,
             lambda: until(lambda: glob.glob(os.path.join(REDIALS, f"{client.name}-*.json")), 900, 1))
    test.results.add("It really called the launcher", bool(glob.glob(os.path.join(REDIALS, f"{client.name}-*.json"))),
                     "Redial" if "Reason: Redial" in client.text() else "no Redial in the log")

    for how, what in (("managed", "Unhandled exception"), ("native", "Access violation"), ("failfast", "The runtime gives up"), ("stack", "Stack overflow")):
        client = test.start_client()
        test.end(what, "crash", client, lambda h=how: test.crash(h))

    client = test.start_client(wait=False)
    test.end("Unhandled exception right at the start", "crash", client, lambda: test.crash("managed"))

    client = test.start_client()
    test.end("Killed (Task Manager, kill -9)", "crash", client, client.process.kill)

    client = test.start_client()
    if WINDOWS:
        test.end("Windows logs off", "system", client, lambda: end_session(client), 30)
    else:
        test.end("Asked to end (kill, as at a shutdown)", "system", client, lambda: client.process.send_signal(signal.SIGTERM), 30)
        screen = subprocess.Popen(["Xvfb", ":95", "-screen", "0", "1280x720x24"], stderr=subprocess.DEVNULL)
        time.sleep(1)
        client = test.start_client(display=":95")
        test.end("The screen is gone, as at a log off", "system", client, screen.kill, 60)


def main():
    os.makedirs(LOGS)
    os.makedirs(REDIALS)
    if not WINDOWS:
        os.environ["DISPLAY"] = ":90"
        subprocess.Popen(["Xvfb", ":90", "-screen", "0", "1280x720x24"], stderr=subprocess.DEVNULL)
        time.sleep(1)
    results, auth, programs = Results(), Auth(), []
    try:
        run(Test(results, auth, programs))
    finally:
        for program in programs:
            program.stop()
        time.sleep(1)
        join.remove_tokens(results, auth)
        results.write()
    sys.exit(1 if results.failed else 0)


main()
