#!/usr/bin/env python3
# SPDX-License-Identifier: AGPL-3.0-or-later

"""Updates the real launcher, unchanged except for its public key: update_run.py <folder with the old zips> <folder with the new zips>

Only for a machine that is thrown away afterwards: github.com leads to this script while it runs, with a certificate that the
machine trusts. The keys are made here, and the signing is done with Gantry.ReleaseTool as a person would do it."""

import copy
import hashlib
import json
import http.server
import os
import shutil
import sqlite3
import ssl
import subprocess
import sys
import tempfile
import threading
import time
import zipfile

WINDOWS = os.name == "nt"
SCRIPTS = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "launcher-release")
REPOSITORY = "/VanguardControl/Gantry/releases/download/"
FILES_HOST = "release-assets.githubusercontent.com"
PACKAGES = ["Gantry_Windows.zip", "Gantry_Linux.zip"]
OLD, NEW, BROKEN = "0.41.1", "99.0.0", "99.0.1"

work = tempfile.mkdtemp(prefix="gantry-update-")
github = os.path.join(work, "github")
app = os.path.join(work, "app")
requests: list[tuple[str, str, bool]] = []


def say(text: str):
    print(f"--- {text}", flush=True)


def fail(text: str):
    print(launcher.log(), flush=True)
    print(f"::error::{text}", flush=True)
    raise SystemExit(1)


def expect(condition: bool, text: str):
    if not condition:
        fail(text)


def is_public(path: str) -> bool:
    if not os.path.isfile(os.path.join(github, path)):
        return False
    with open(os.path.join(github, "state.json"), encoding="utf-8") as f:
        return not json.load(f)["releases"][path.split("/")[0]]["draft"]


def wait_until(condition, seconds: int = 120) -> bool:
    for _ in range(seconds * 2):
        if condition():
            return True
        time.sleep(0.5)
    return False


# ---- The stand-in for GitHub ----

class GitHub(http.server.BaseHTTPRequestHandler):
    def do_GET(self):
        host = self.headers["Host"]
        if not self.headers.get("User-Agent", "").startswith("Python"):  # That is live.py.
            requests.append((host, self.path, "SS14-Launcher-Fingerprint" in self.headers))

        # Like GitHub, answer with another host that has the file.
        if host == "github.com" and self.path.startswith(REPOSITORY):
            name = self.path.removeprefix(REPOSITORY)
            if is_public(name):
                self.send_response(302)
                self.send_header("Location", f"https://{FILES_HOST}/{name}")
                self.send_header("Content-Length", "0")
                self.end_headers()
                return
        elif host == FILES_HOST and is_public(self.path[1:]):
            with open(github + self.path, "rb") as f:
                data = f.read()
            self.send_response(200)
            self.send_header("Content-Length", str(len(data)))
            self.end_headers()
            self.wfile.write(data)
            return

        self.send_error(404)

    def log_message(self, format, *args):
        pass


def serve():
    certificate, key = os.path.join(work, "github.crt"), os.path.join(work, "github.key")
    subprocess.run([
        "openssl", "req", "-x509", "-newkey", "rsa:2048", "-nodes", "-days", "1", "-subj", "/CN=github.com",
        "-addext", f"subjectAltName=DNS:github.com,DNS:{FILES_HOST}", "-keyout", key, "-out", certificate,
    ], check=True, capture_output=True)

    line = f"\n127.0.0.1 github.com {FILES_HOST}\n"
    if WINDOWS:
        subprocess.run(["certutil", "-addstore", "-f", "Root", certificate], check=True)
        with open(os.path.join(os.environ["SystemRoot"], "System32", "drivers", "etc", "hosts"), "a") as f:
            f.write(line)
        subprocess.run(["ipconfig", "/flushdns"], check=True, capture_output=True)
    else:
        subprocess.run(["sudo", "cp", certificate, "/usr/local/share/ca-certificates/gantry-test.crt"], check=True)
        subprocess.run(["sudo", "update-ca-certificates"], check=True, capture_output=True)
        subprocess.run(["sudo", "tee", "-a", "/etc/hosts"], input=line, text=True, check=True, capture_output=True)
        subprocess.run(["sudo", "sysctl", "-q", "-w", "net.ipv4.ip_unprivileged_port_start=443"], check=True)

    context = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
    context.load_cert_chain(certificate, key)
    server = http.server.ThreadingHTTPServer(("127.0.0.1", 443), GitHub)
    server.socket = context.wrap_socket(server.socket, server_side=True)
    threading.Thread(target=server.serve_forever, daemon=True).start()


# ---- Releases ----

def make_keys():
    for name in ("launcher", "client"):
        private, public_key = os.path.join(work, f"{name}.private"), os.path.join(work, f"{name}.public")
        subprocess.run(["openssl", "genpkey", "-algorithm", "ed25519", "-out", private], check=True)
        subprocess.run(["openssl", "pkey", "-in", private, "-pubout", "-out", public_key], check=True)


def change_package(source: str, target: str, version: str | None = None, broken: bool = False):
    """Puts the test's public key into a package, and if wanted another version and a program that never opens a window."""
    with open(os.path.join(work, "launcher.public"), "rb") as f:
        key = f.read()

    with zipfile.ZipFile(source) as old, zipfile.ZipFile(target, "w", zipfile.ZIP_DEFLATED) as new:
        for item in old.infolist():
            data = old.read(item)
            folder, _, name = item.filename.rpartition("/")
            if name == "launcher_signing_key":
                data = key
            elif item.filename == "version" and version:
                data = f"{version}\n".encode()
            elif broken and folder.startswith("bin_") and name in ("Gantry", "Gantry.exe"):
                # The game's loader. Without arguments it prints a line and ends.
                data = old.read(f"{folder}/{name.replace('Gantry', 'Gantry.Loader')}")
            # A copy, because writestr changes where the entry is, and the old zip still needs that.
            new.writestr(copy.copy(item), data)


def make_draft(version: str, source: str, broken: bool = False):
    draft = os.path.join(github, f"v{version}")
    os.makedirs(draft)
    for name in PACKAGES:
        change_package(os.path.join(source, name), os.path.join(draft, name), version, broken)
    with open(os.path.join(draft, "Gantry_macOS.zip"), "wb") as f:
        f.write(b"only its checksum matters here")

    with open(os.path.join(draft, "SHA256SUMS"), "w", newline="\n") as sums:
        for name in [*PACKAGES, "Gantry_macOS.zip"]:
            with open(os.path.join(draft, name), "rb") as f:
                sums.write(f"{hashlib.file_digest(f, 'sha256').hexdigest()}  {name}\n")


def run(*args: str, typed: str = "") -> int:
    env = {k: v for k, v in os.environ.items() if k not in ("CI", "GITHUB_ACTIONS", "GITHUB_STEP_SUMMARY")}
    env.update(
        FAKE_GH_DIR=github, GANTRY_GH=os.path.join(work, "gh.cmd" if WINDOWS else "gh"),
        GANTRY_LAUNCHER_KEY=os.path.join(work, "launcher.public"), GANTRY_CLIENT_KEY=os.path.join(work, "client.public"))
    result = subprocess.run(args, env=env, input=typed + "\n", text=True, capture_output=True)
    print(result.stdout, result.stderr, flush=True)
    return result.returncode


def tool(*args: str, typed: str = "") -> int:
    return run("dotnet", "Gantry.ReleaseTool/bin/Release/net10.0/Gantry.ReleaseTool.dll", *args,
               "--public", os.path.join(work, "launcher.public"), "--client-key", os.path.join(work, "client.public"), typed=typed)


def live(*args: str):
    """The script behind the workflows Launcher Publish and Launcher Rings."""
    expect(run(sys.executable, os.path.join(SCRIPTS, "live.py"), *args) == 0, f"live.py {args} failed")


def sign(command: str, typed: str, *args: str):
    expect(tool(command, "--key", os.path.join(work, "launcher.private"), *args, typed=typed) == 0, f"{command} failed")


def publish(tag: str):
    """A person publishes the draft, and Launcher Publish does the rest."""
    expect(run(sys.executable, os.path.join(SCRIPTS, "fake_gh.py"), "release", "edit", tag, "--draft=false") == 0, f"{tag} is not published")
    live("check", tag)
    live("publish", tag)


# ---- The launcher ----

class Launcher:
    def __init__(self):
        name = "update-run"
        data = os.path.join(work, "data")
        self.env = {k: v for k, v in os.environ.items() if not k.startswith("GANTRY_")}
        self.env.update(GANTRY_APPDATA_NAME=name)
        if WINDOWS:
            self.logs = os.path.join(os.environ["APPDATA"], "Gantry", name, "logs")
            self.versions = os.path.join(os.environ["LOCALAPPDATA"], "Gantry", name, "versions")
            self.starter = os.path.join(app, "Gantry.exe")
        else:
            self.env.update(XDG_DATA_HOME=data, DISPLAY=":99")
            self.logs = os.path.join(data, "Gantry", name, "logs")
            self.versions = os.path.join(data, "Gantry", name, "versions")
            self.starter = os.path.join(app, "Gantry")
        self.seen = 0

    def log(self) -> str:
        """What was logged since the last start."""
        text = ""
        if os.path.isdir(self.logs):
            for name in sorted(os.listdir(self.logs)):
                if name.startswith("launcher"):
                    with open(os.path.join(self.logs, name), encoding="utf-8", errors="replace") as f:
                        text += f.read()
        return text[self.seen:]

    def set(self, **values):
        """Changes settings, as the player would in Settings. Gantry has to be closed."""
        with sqlite3.connect(os.path.join(os.path.dirname(self.logs), "settings.db")) as settings:
            for name, value in values.items():
                settings.execute("INSERT OR REPLACE INTO Config (Key, Value) VALUES (?, ?)", (name, value))
        settings.close()

    def forget_versions(self):
        """As if Gantry had never updated itself."""
        shutil.rmtree(self.versions)

    def start(self):
        self.seen += len(self.log())
        subprocess.Popen([self.starter], env=self.env, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)

    def which(self) -> str:
        return subprocess.run([self.starter, "--which"], env=self.env, capture_output=True, text=True, check=True).stdout.strip()

    def running(self) -> list[str]:
        if WINDOWS:
            listed = subprocess.run(["tasklist", "/FO", "CSV", "/NH", "/FI", "IMAGENAME eq Gantry.exe"], capture_output=True, text=True).stdout
            return [line for line in listed.splitlines() if "Gantry.exe" in line]

        found = []
        for process in os.listdir("/proc"):
            try:
                program = os.readlink(f"/proc/{process}/exe")
            except OSError:
                continue
            if program.startswith(work) and process.isdigit():
                found.append(process)
        return found

    def close(self):
        if WINDOWS:
            subprocess.run(["taskkill", "/F", "/IM", "Gantry.exe"], check=False)
        else:
            for process in self.running():
                subprocess.run(["kill", "-KILL", process], check=False)
        expect(wait_until(lambda: not self.running(), 30), "The launcher is still running")
        time.sleep(2)

    def path_of(self, version: str) -> str:
        return os.path.join(self.versions, version, "bin_x64")

    def expect_window(self, version: str, folder: str):
        wanted = f"Running version {version} from {folder}"
        expect(wait_until(lambda: "The window is open" in self.log().partition(wanted)[2]), f"No window, or not: {wanted}")

    def tries(self, version: str) -> int:
        return len([f for f in os.listdir(self.versions) if f.startswith(f"try-{version}-")])


launcher = Launcher()


# ---- The player's hand ----

GREEN = (0x4C, 0x66, 0x23)  # GantryGoButtonBrush. The other green button, Log In, is grey as long as nothing is typed.

INVOKE = """
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$name = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, '%s')
$kind = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)
$both = New-Object System.Windows.Automation.AndCondition($name, $kind)
foreach ($window in Get-Process Gantry | Where-Object MainWindowHandle -ne 0) {
    $button = [System.Windows.Automation.AutomationElement]::FromHandle($window.MainWindowHandle).FindFirst('Descendants', $both)
    if ($button) { $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); exit 0 }
}
exit 1
"""


def find_green() -> tuple[int, int] | None:
    from PIL import ImageGrab  # Only there on the machine that needs it.

    screen = ImageGrab.grab(xdisplay=":99").convert("RGB")
    screen.save(os.path.join(work, "screen.png"))
    spots = [(i % screen.width, i // screen.width) for i, color in enumerate(screen.getdata()) if color == GREEN]
    if len(spots) < 500:
        return None
    return (min(x for x, _ in spots) + max(x for x, _ in spots)) // 2, (min(y for _, y in spots) + max(y for _, y in spots)) // 2


def press(name: str):
    """Presses the green button of the notice: on Windows by its name, like a screen reader, and on Linux with the mouse."""
    def try_it() -> bool:
        if WINDOWS:
            return subprocess.run(["powershell", "-NoProfile", "-Command", INVOKE % name], capture_output=True).returncode == 0
        spot = find_green()
        if spot is None:
            return False
        subprocess.run(["xdotool", "mousemove", str(spot[0]), str(spot[1]), "sleep", "0.3", "click", "1"], env=launcher.env, check=True)
        return True

    expect(wait_until(try_it, 60), f"There is no button {name}")


def main(old: str, new: str):
    make_keys()
    serve()
    os.makedirs(github)
    if WINDOWS:
        with open(os.path.join(work, "gh.cmd"), "w") as f:
            f.write(f'@"{sys.executable}" "{os.path.join(SCRIPTS, "fake_gh.py")}" %*\n')
    else:
        with open(os.path.join(work, "gh"), "w") as f:
            f.write(f'#!/bin/sh\nexec "{sys.executable}" "{os.path.join(SCRIPTS, "fake_gh.py")}" "$@"\n')
        os.chmod(os.path.join(work, "gh"), 0o755)
        subprocess.Popen(["Xvfb", ":99", "-screen", "0", "1280x800x24"], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)

    say(f"A player has {OLD}")
    package = os.path.join(work, "old.zip")
    change_package(os.path.join(old, "Gantry_Windows.zip" if WINDOWS else "Gantry_Linux.zip"), package)
    if WINDOWS:
        with zipfile.ZipFile(package) as f:
            f.extractall(app)
    else:
        subprocess.run(["unzip", "-q", package, "-d", app], check=True)

    say(f"{NEW} is signed and published for staff")
    make_draft(NEW, new)
    sign("sign-launcher", NEW, "--release", f"v{NEW}", "--first", "yes")
    publish(f"v{NEW}")
    launcher.start()
    launcher.expect_window(OLD, os.path.join(app, "bin_x64"))
    expect(wait_until(lambda: "newest version for us is the same" in launcher.log()), "Somebody who isn't staff was offered the version")
    launcher.close()

    say("The minimum can't go up before everybody can get the version")
    expect(tool("renew-launcher", "--key", os.path.join(work, "launcher.private"), "--minimum", NEW, typed="list 2") != 0,
           "The tool signed a minimum that locks players out")
    live("ring", NEW, "everyone")

    say(f"{NEW} is out. Without the setting, nothing happens until the player presses Update Now")
    launcher.set(InstallUpdatesAutomatically=0, DismissedWarnings="EarlyAccess,Epilepsy,IntelDegradation,BackgroundFetch")
    launcher.start()
    launcher.expect_window(OLD, os.path.join(app, "bin_x64"))
    expect(wait_until(lambda: f"newest version for us is {NEW}" in launcher.log()), "The version was not offered")
    time.sleep(10)
    expect("Downloading" not in launcher.log(), "It was downloaded without asking")
    press("Update Now")
    launcher.expect_window(NEW, launcher.path_of(NEW))
    launcher.close()

    say(f"{NEW} is stopped, so whoever has it is offered the way back")
    live("ring", NEW, "stopped")
    launcher.start()
    launcher.expect_window(NEW, launcher.path_of(NEW))
    press(f"Go Back to {OLD}")
    launcher.expect_window(OLD, os.path.join(app, "bin_x64"))
    print(launcher.log())
    launcher.close()

    say(f"{NEW} is open again, but it doesn't come back by itself, also with the setting")
    live("ring", NEW, "everyone")
    launcher.set(InstallUpdatesAutomatically=1)
    launcher.start()
    launcher.expect_window(OLD, os.path.join(app, "bin_x64"))
    expect(wait_until(lambda: f"newest version for us is {NEW}, which we went back from" in launcher.log()), "It wasn't noticed that we went back")
    time.sleep(10)
    expect("Downloading" not in launcher.log(), "It came back by itself")
    launcher.close()

    say("Somebody else has the setting on. It downloads in the background, and nothing restarts")
    launcher.forget_versions()
    launcher.start()
    launcher.expect_window(OLD, os.path.join(app, "bin_x64"))
    expect(wait_until(lambda: f"Version {NEW} is ready for the next start" in launcher.log()), "It was not installed")
    time.sleep(10)
    expect(len(launcher.running()) > 0 and f"Running version {NEW}" not in launcher.log(), "Gantry restarted or closed")
    launcher.close()
    launcher.start()
    launcher.expect_window(NEW, launcher.path_of(NEW))
    launcher.close()

    launcher.set(InstallUpdatesAutomatically=0)
    launcher.forget_versions()
    sign("renew-launcher", "list 2", "--minimum", NEW)
    publish("launcher-info-2")

    say(f"{OLD} is too old now, so it updates and starts again by itself")
    launcher.start()
    launcher.expect_window(NEW, launcher.path_of(NEW))
    expect(launcher.which() == NEW, f"The starter picks {launcher.which()}")
    print(launcher.log())
    launcher.close()

    say(f"And the next start is {NEW} right away")
    launcher.start()
    launcher.expect_window(NEW, launcher.path_of(NEW))
    expect(f"Running version {OLD}" not in launcher.log(), "The old version ran in between")
    launcher.close()

    say(f"{BROKEN} is signed and published, but never opens a window")
    make_draft(BROKEN, new, broken=True)
    sign("sign-launcher", BROKEN, "--release", f"v{BROKEN}")
    publish(f"v{BROKEN}")
    live("ring", BROKEN, "everyone")
    sign("renew-launcher", "list 4", "--minimum", BROKEN)
    publish("launcher-info-4")

    say(f"{NEW} updates to it. That is the first failed start")
    launcher.start()
    expect(wait_until(lambda: f"Version {BROKEN} is ready" in launcher.log()), f"{BROKEN} was not installed")
    expect(wait_until(lambda: launcher.tries(BROKEN) == 1 and not launcher.running()), "The first start of the broken version is not over")
    print(launcher.log())

    say("The second failed start")
    time.sleep(21)
    expect(launcher.which() == BROKEN, f"After one failed start the starter picks {launcher.which()}")
    launcher.start()
    expect(wait_until(lambda: launcher.tries(BROKEN) == 2 and not launcher.running()), "The second start of the broken version is not over")

    say(f"{NEW} is back, and leaves it at that")
    time.sleep(21)
    launcher.start()
    launcher.expect_window(NEW, launcher.path_of(NEW))
    expect(wait_until(lambda: f"Version {BROKEN} didn't start" in launcher.log()), "Nothing was said about the broken version")
    expect(wait_until(lambda: f"newest version for us is {BROKEN}" in launcher.log()), "There was no check for a new version")
    time.sleep(15)
    expect(len(launcher.running()) > 0, "The launcher closed again")
    expect(f"Version {BROKEN} is ready" not in launcher.log(), "The broken version was installed again without asking")
    expect(launcher.which() == NEW, f"The starter picks {launcher.which()}")
    print(launcher.log())
    launcher.close()

    downloads = [r for r in requests if r[0] == FILES_HOST and r[1].endswith(".zip")]
    print(*downloads, sep="\n")
    expect(len(downloads) == 4, f"{NEW} should have been downloaded three times and {BROKEN} once")
    expect(not any(fingerprint for _, _, fingerprint in requests), "GitHub got the fingerprint")
    say("Everything went as it should")


try:
    main(os.path.abspath(sys.argv[1]), os.path.abspath(sys.argv[2]))
finally:
    launcher.close()
