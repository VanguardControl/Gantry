#!/usr/bin/env python3
# SPDX-License-Identifier: AGPL-3.0-or-later

"""Everything that is checked on somebody's own PC instead of on GitHub.

  python check.py                  list the checks
  python check.py NAME             run one
  python check.py join FOLDER      this one needs a clone of Wolfgate that it may build in
  python check.py game SERVER ZIPS a packaged server for Windows, and the folder with our client zips

All but "workflows" compile Gantry. AGENTS.md says what may run beside other work. No check changes the hosts file, certificates, the
firewall or other settings of the system."""

import importlib.util
import os
import shutil
import subprocess
import sys
import tempfile

ROOT = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, ROOT)
from checks import own_programs  # noqa: E402

WINDOWS, LINUX = os.name == "nt", sys.platform == "linux"
SYSTEM = "Windows" if WINDOWS else "Linux" if LINUX else "macOS"
TOOL = ["dotnet", "build", "Gantry.ReleaseTool", "--configuration", "Release"]


def run(*args: str, cwd: str = ROOT, **env: str):
    print(f"--- {' '.join(args)}", flush=True)
    result = subprocess.run(args, cwd=cwd, env={**os.environ, **env})
    if result.returncode != 0:
        sys.exit(f"Failed with {result.returncode}: {' '.join(args)}")


def python(*args: str, **options):
    run(sys.executable, "-u", *args, **options)


def copy(target: str):
    """Copies the files that git knows or would add, so that nothing is built in, changed in or deleted from the clone."""
    for folder in ("", "Robust.LoaderApi"):
        source = os.path.join(ROOT, folder)
        if folder and not os.path.exists(os.path.join(source, ".git")):
            sys.exit("Run this first: git submodule update --init --recursive")
        listed = subprocess.run(["git", "ls-files", "-z", "--cached", "--others", "--exclude-standard"], cwd=source, capture_output=True, check=True)
        for name in set(listed.stdout.decode().split("\0")):
            path = os.path.join(source, name)
            if name and os.path.isfile(path):
                to = os.path.join(target, folder, name)
                os.makedirs(os.path.dirname(to), exist_ok=True)
                shutil.copy2(path, to)


def no_other_gantry():
    if own_programs.every():
        sys.exit("Close Gantry first. A second one would hand over to it instead of starting.")


# ---- The checks ----

def tests():
    pictures = os.path.join(tempfile.gettempdir(), "gantry-screens")
    run("dotnet", "test", "--configuration", "Release", GANTRY_RENDER_DIR=pictures, GantryCheck="true")
    print(f"Pictures of all screens: {pictures}")


def starter():
    if WINDOWS:
        run("dotnet", "publish", "SS14.Launcher.Bootstrap", "-r", "win-x64")
        python("checks/starter.py", "SS14.Launcher.Bootstrap/bin/Release/net10.0-windows/win-x64/publish/Gantry.exe")
    else:
        python("checks/starter.py", "PublishFiles/SS14.Launcher")


def packages():
    no_other_gantry()
    with tempfile.TemporaryDirectory(prefix="gantry-packages-", ignore_cleanup_errors=True) as folder:
        copy(folder)
        names = ["Gantry_Windows.zip"] if WINDOWS else ["Gantry_Linux.zip", "Gantry_macOS.zip"]
        python("publish.py", *(["windows", "--x64-only"] if WINDOWS else ["linux", "osx"]), cwd=folder)
        python("check_packages.py", *names, cwd=folder)
        python("check_packages.py", "--start", names[0] if WINDOWS or LINUX else names[1], cwd=folder)


def release():
    run(*TOOL)
    python("checks/release_tool.py")
    python(".github/launcher-release/rehearse.py")


def update():
    no_other_gantry()
    if LINUX and os.path.exists("/tmp/.X99-lock"):
        sys.exit("The screen :99 is taken")
    with tempfile.TemporaryDirectory(prefix="gantry-update-", ignore_cleanup_errors=True) as folder:
        copy(folder)
        props = os.path.join(folder, "Launcher.props")
        package = "Gantry_Windows.zip" if WINDOWS else "Gantry_Linux.zip"
        # A build that gets its updates from this PC, see Launcher.props.
        env = {"GantryUpdateTest": "true"}
        for name in ("old", "new"):
            if name == "new":
                with open(props, encoding="utf-8") as f:
                    text = f.read()
                before, _, rest = text.partition("<Version>")
                with open(props, "w", encoding="utf-8", newline="\n") as f:
                    f.write(f"{before}<Version>99.0.0</Version>{rest.partition('</Version>')[2]}")
            python("publish.py", *(["windows", "--x64-only"] if WINDOWS else ["linux"]), cwd=folder, **env)
            os.makedirs(os.path.join(folder, "built", name))
            shutil.move(os.path.join(folder, package), os.path.join(folder, "built", name))
        run(*TOOL, cwd=folder, **env)
        python("checks/update_run.py", "built/old", "built/new", cwd=folder)


def connection():
    run("dotnet", "build", "SS14.Launcher.Tests", "--configuration", "Release")
    python("checks/connection.py")


def join(wolfgate: str = ""):
    if not os.path.isdir(os.path.join(wolfgate, "RobustToolbox", "Tools")):
        sys.exit("Name the folder of a clone of Wolfgate with its submodules, which this check may build in: check.py join FOLDER")
    with tempfile.TemporaryDirectory(prefix="gantry-join-", ignore_cleanup_errors=True) as folder:
        copy(folder)
        python("checks/join/run.py", folder, os.path.abspath(wolfgate))


def game(server: str = "", zips: str = ""):
    if not os.path.isfile(os.path.join(server, "Robust.Server.exe")) or not os.path.isfile(os.path.join(zips, "Robust.Client_win-x64.zip")):
        sys.exit("Name the folder of a packaged server and the one with our client zips: check.py game SERVER ZIPS")
    no_other_gantry()
    with tempfile.TemporaryDirectory(prefix="gantry-game-", ignore_cleanup_errors=True) as folder:
        copy(folder)
        env = {"GantryUpdateTest": "true"}
        python("publish.py", "windows", "--x64-only", cwd=folder, **env)
        run(*TOOL, cwd=folder, **env)
        python("checks/game_run.py", "Gantry_Windows.zip", os.path.abspath(server), os.path.abspath(zips), cwd=folder)


def workflows():
    python("checks/workflows.py")


# What to run, the systems, the programs it needs besides .NET, git and Python, when, how long, and what it does on the PC.
# The times are from GitHub's machines with 4 processors and 16 GB of memory.
CHECKS = {
    "tests": (tests, "Windows Linux", [], "before every push", "2 min",
              "Compiles in the clone and runs all launcher and screen tests. Stops at a package with a known high security "
              "hole. Pictures go to the folder for temporary files."),
    "workflows": (workflows, "Windows Linux macOS", [], "when a workflow changes", "1 s", "Only reads files."),
    "starter": (starter, "Windows Linux", [], "when a starter changes", "1 min",
                "Compiles in the clone. On Windows it uses %LOCALAPPDATA%\\Gantry\\starter-test and deletes it again."),
    "packages": (packages, "Windows Linux macOS", [], "when packaging or a start changes", "4 min",
                 "Packs this system's version in a temporary copy and opens its window. Downloads .NET. On Windows it uses the folders "
                 "Gantry\\package-check in the user's application data and deletes them again."),
    "release": (release, "Windows Linux", ["openssl"], "when the release tool, live.py or a list changes", "3 min",
                "Compiles in the clone. Makes throwaway keys and deletes them again. Nothing is sent to GitHub."),
    "update": (update, "Windows Linux", ["openssl"], "before a release that changes updates or the starter", "10 min",
               "Packs two versions in a temporary copy, opens their windows and presses buttons in them. A server that only this PC reaches plays "
               "GitHub. Don't use the PC meanwhile. On Windows it uses the folders Gantry\\update-run in the application data and deletes them again."),
    "connection": (connection, "Windows Linux", [], "when the connection check changes", "3 min",
                   "Compiles in the clone, downloads an official server (45 MB) and starts it for this PC only, on port 47821. Asks the account "
                   "service, as the launcher does."),
    "join": (join, "Linux", ["openssl", "xvfb-run", "zip"], "before a release that changes how servers are joined", "25 min",
             "Builds in the clone of Wolfgate that is named. Downloads the official client, launcher and a server. Uses ports 1212 and 1213. "
             "GitHub's machine needed 16 GB of swap space on top of its memory."),
    "game": (game, "Windows", ["openssl"], "before a release that changes how the game is downloaded or started", "25 min",
             "Packs Gantry in a temporary copy. Starts a packaged server, Gantry and the real game, and presses buttons in Gantry. Don't use the PC "
             "meanwhile. Needs 12 GB of free memory. Only this PC is contacted, except for the official engine's list and download. Gantry and the "
             "game use a user folder of their own, which is deleted again. Uses ports 47812 to 47815."),
}
# On Linux the real window is on a screen that isn't there.
MORE_ON_LINUX = {"packages": ["xvfb-run", "unzip"], "update": ["Xvfb", "xdotool", "unzip"]}


def show():
    print(__doc__)
    for name, (_, systems, programs, when, time, what) in CHECKS.items():
        needs = programs + (MORE_ON_LINUX.get(name, []) if LINUX else [])
        print(f"\n{name}: {when}. About {time}. {', '.join(systems.split())}.")
        print(f"  {what}" + (f" Needs {', '.join(needs)}." if needs else ""))


def main():
    if len(sys.argv) < 2 or sys.argv[1] not in CHECKS:
        show()
        sys.exit(len(sys.argv) > 1)
    name = sys.argv[1]
    action, systems, programs, *_ = CHECKS[name]
    if SYSTEM not in systems.split():
        sys.exit(f"{name} doesn't run on {SYSTEM}, only on {', '.join(systems.split())}")

    if WINDOWS:
        # Git brings openssl along but doesn't always make it known. This also finds a git that is only a link.
        inside = subprocess.run(["git", "--exec-path"], capture_output=True, text=True, check=True).stdout.strip()
        os.environ["PATH"] += os.pathsep + os.path.normpath(os.path.join(inside, "..", "..", "..", "usr", "bin"))
        # The native compiler of .NET asks this program for the linker, and only finds it here in a "Developer Prompt".
        os.environ["PATH"] += os.pathsep + os.path.join(os.environ.get("ProgramFiles(x86)", ""), "Microsoft Visual Studio", "Installer")
    missing = [p for p in programs + (MORE_ON_LINUX.get(name, []) if LINUX else []) if shutil.which(p) is None]
    if LINUX and name == "update" and importlib.util.find_spec("PIL") is None:
        missing.append("python3-pil")
    if missing:
        sys.exit(f"Install these first: {', '.join(missing)}")
    action(*sys.argv[2:])


if __name__ == "__main__":
    main()
