#!/usr/bin/env python3
# SPDX-License-Identifier: AGPL-3.0-or-later

"""Checks the packages publish.py made. With --start it also starts the loader inside one of them."""

import argparse
import os
import plistlib
import re
import shutil
import signal
import subprocess
import sys
import tempfile
import time
import zipfile

from checks import own_programs

LEGAL = ["LICENSE", "LICENSE.txt", "attribution.yml"]
APP = "Gantry.app/Contents"
CLIENT_APP = f"{APP}/Resources/Gantry Client.app/Contents"

# Names of the official launcher that must not come back after an upstream merge.
OFFICIAL_NAMES = {
    "SS14", "SS14.desktop", "SS14.ico",
    "Space Station 14.app", "Space Station 14 Launcher.app", "Space Station 14 Launcher.exe",
}

errors: list[str] = []


def expect(condition: bool, message: str):
    if not condition:
        errors.append(message)


class Package:
    def __init__(self, path: str):
        self.name = os.path.basename(path)
        self.zip = zipfile.ZipFile(path)
        self.files = {i.filename: i for i in self.zip.infolist() if not i.is_dir()}

    def has(self, *paths: str):
        for path in paths:
            expect(path in self.files, f"{self.name}: {path} is missing")

    def executable(self, *paths: str):
        self.has(*paths)
        for path in paths:
            if path in self.files:
                expect(self.files[path].external_attr >> 16 & 0o111 == 0o111, f"{self.name}: {path} is not executable")

    def contains(self, path: str, data: bytes):
        if path in self.files:
            expect(data in self.zip.read(path), f"{self.name}: {path} does not contain {data!r}")

    def is_no_test_build(self):
        """The build for checks/update_run.py gets its updates from the same PC. It must never become a release."""
        launchers = [path for path in self.files if path.endswith("/SS14.Launcher.dll")]
        expect(bool(launchers), f"{self.name}: there is no launcher in it")
        for path in launchers:
            data = self.zip.read(path)
            expect("github.com/VanguardControl/Gantry/releases/download".encode("utf-16-le") in data, f"{self.name}: {path} doesn't know our releases")
            expect("127.0.0.1:47812".encode("utf-16-le") not in data, f"{self.name}: {path} is a test build")

    def no_official_names(self):
        for path in self.files:
            official = OFFICIAL_NAMES.intersection(path.split("/"))
            expect(not official, f"{self.name}: {path} has an official launcher's name")


def check_apphosts(package: Package, bin_dir: str, extension: str = ""):
    """The renamed executables still have to name the .dll they start."""
    for exe, dll in (("Gantry", "SS14.Launcher.dll"), ("Gantry.Loader", "SS14.Loader.dll")):
        path = f"{bin_dir}/{exe}{extension}"
        package.has(path, f"{bin_dir}/{dll}")
        package.contains(path, dll.encode())
        old = f"{bin_dir}/{dll.removesuffix('.dll')}{extension}"
        expect(old not in package.files, f"{package.name}: {old} should have been renamed")

    package.has(f"{bin_dir}/signing_key", f"{bin_dir}/lupine_signing_key", f"{bin_dir}/launcher_signing_key")


def check_version(package: Package):
    package.has("version")
    package.contains("version", f"{get_version()}\n".encode())


def check_windows(package: Package):
    package.has("Gantry.exe", "console.bat", "dotnet_x64/dotnet.exe", *LEGAL)
    package.contains("console.bat", b'"Gantry.exe"')
    check_version(package)
    check_apphosts(package, "bin_x64", ".exe")
    for path in ("Gantry.exe", "bin_x64/Gantry.exe", "bin_x64/Gantry.Loader.exe"):
        # The names in the file properties and the task manager are UTF-16.
        package.contains(path, "Gantry".encode("utf-16-le"))


def check_linux(package: Package):
    package.has("Gantry.ico", *LEGAL)
    package.executable("Gantry", "Gantry.desktop")
    package.contains("Gantry", b'/Gantry" "$@"')
    check_version(package)
    for arch in ("x64", "arm64"):
        check_apphosts(package, f"bin_{arch}")
        package.executable(f"bin_{arch}/Gantry", f"bin_{arch}/Gantry.Loader", f"dotnet_{arch}/dotnet")


def check_macos(package: Package):
    package.has(*LEGAL)
    for arch in ("x86_64", "arm64"):
        package.has(f"{APP}/Resources/{arch}/bin/SS14.Launcher.dll", f"{CLIENT_APP}/Resources/{arch}/bin/SS14.Loader.dll")
        package.executable(f"{APP}/Resources/{arch}/dotnet/dotnet")

    for contents in (APP, CLIENT_APP):
        plist = f"{contents}/Info.plist"
        package.has(plist)
        if plist not in package.files:
            continue

        info = plistlib.loads(package.zip.read(plist))
        package.executable(f"{contents}/MacOS/{info['CFBundleExecutable']}")
        package.has(f"{contents}/Resources/{info['CFBundleIconFile']}.icns")
        for key in ("CFBundleName", "CFBundleDisplayName"):
            expect(info[key].startswith("Gantry"), f"{package.name}: {key} in {plist} is {info[key]}")
        identifier = info["CFBundleIdentifier"]
        expect("spacestation14" not in identifier, f"{package.name}: {plist} uses the official identifier {identifier}")


def start_loader(path: str):
    """Without arguments the loader prints its usage and exits with 1, which shows that the package can start it."""
    with tempfile.TemporaryDirectory() as root:
        if os.name == "nt":
            with zipfile.ZipFile(path) as package:
                package.extractall(root)
        else:
            # zipfile doesn't restore the executable bits.
            subprocess.run(["unzip", "-q", path, "-d", root], check=True)

        env = dict(os.environ)
        if "Windows" in path:
            command, dotnet = "bin_x64/Gantry.Loader.exe", "dotnet_x64"
        elif "Linux" in path:
            command, dotnet = "bin_x64/Gantry.Loader", "dotnet_x64"
        else:
            command, dotnet = f"{CLIENT_APP}/MacOS/GantryClient", f"{APP}/Resources/{os.uname().machine}/dotnet"

        env["DOTNET_ROOT"] = os.path.join(root, dotnet)
        result = subprocess.run([os.path.join(root, command)], env=env, capture_output=True, text=True, timeout=120)
        print(result.stdout, result.stderr)
        expect(result.returncode == 1, f"The loader exited with {result.returncode} instead of 1")
        expect("Usage: SS14.Loader" in result.stdout, "The loader did not print its usage")

        if "macOS" not in path:
            start_launcher(root)


def start_launcher(root: str):
    """Starts the launcher next to the starter, and then the same one as an installed version."""
    windows = os.name == "nt"
    name = "package-check"
    if windows:
        logs = os.path.join(os.environ["APPDATA"], "Gantry", name, "logs")
        versions = os.path.join(os.environ["LOCALAPPDATA"], "Gantry", name, "versions")
    else:
        logs = os.path.join(root, "data", "Gantry", name, "logs")
        versions = os.path.join(root, "data", "Gantry", name, "versions")

    def forget():
        for folder in (os.path.dirname(logs), os.path.dirname(versions)):
            shutil.rmtree(folder, ignore_errors=True)

    # An earlier check on the same PC can have left something.
    forget()

    env = dict(os.environ, GANTRY_APPDATA_NAME=name, XDG_DATA_HOME=os.path.join(root, "data"))

    package = os.path.join(root, "package")
    os.mkdir(package)
    for entry in os.listdir(root):
        if entry not in ("package", "data"):
            shutil.move(os.path.join(root, entry), package)

    version = get_version()
    installed = os.path.join(versions, version)
    launcher = Launcher(package, env, logs, versions)

    print("--- The version next to the starter")
    launcher.start(f"Running version {version} from {os.path.join(package, 'bin_x64')}")
    launcher.close()

    # The starter says that it is older, and the same files are the version it has to run.
    shutil.copytree(package, installed)
    with open(os.path.join(package, "version"), "w", newline="\n") as f:
        f.write("0.0.1\n")
    with open(os.path.join(versions, "state"), "w", newline="\n") as f:
        f.write(f"current={version}\n")

    def tries() -> list[str]:
        return [f for f in os.listdir(versions) if f.startswith("try-")]

    print("--- An installed version")
    from_installed = f"Running version {version} from {os.path.join(installed, 'bin_x64')}"
    launcher.start(from_installed)
    expect(wait_until(lambda: not tries()), "The start still counts as failed after the window opened")

    print("--- More starts while it is open, as a link or a reconnect does them")
    launcher.hand_over("--commands", ":Ping")
    launcher.hand_over("--commands", ":Ping")
    launcher.hand_over()
    expect(wait_until(lambda: launcher.log().count("Launcher command: :Ping") >= 3), "The open launcher did not get the commands")
    expect(wait_until(lambda: not tries()), f"A start that handed over still counts as failed: {tries()}")
    launcher.close()

    print("--- And again")
    # Tries only count after a while, and nobody wants to wait for that here.
    for name in tries():
        os.utime(os.path.join(versions, name), (0, 0))
    launcher.start(from_installed)
    launcher.close()
    forget()


def wait_until(condition, seconds: int = 60) -> bool:
    for _ in range(seconds * 2):
        if condition():
            return True
        time.sleep(0.5)
    return False


class Launcher:
    def __init__(self, package: str, env: dict, logs: str, versions: str):
        self.starter = os.path.join(package, "Gantry.exe" if os.name == "nt" else "Gantry")
        self.folders = (package, versions)
        self.env = env
        self.logs = logs
        self.process = None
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

    def start(self, wanted: str):
        self.seen += len(self.log())
        if os.name == "nt":
            subprocess.run([self.starter], env=self.env, check=True, timeout=60)
        else:
            self.process = subprocess.Popen(
                ["xvfb-run", "-a", self.starter],
                env=self.env, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, start_new_session=True)

        opened = wait_until(lambda: "The window is open" in self.log())
        expect(wanted in self.log(), f"The launcher did not log: {wanted}")
        expect(opened, "The launcher did not get as far as its window")

    def hand_over(self, *args: str):
        subprocess.run([self.starter, *args], env=self.env, check=True, timeout=60)

    def close(self):
        print(self.log())
        if self.process is None:
            own_programs.stop(*self.folders)
        else:
            os.killpg(self.process.pid, signal.SIGKILL)
            self.process.wait()
        # Windows keeps the files locked until the process is gone.
        time.sleep(3)


def get_version() -> str:
    with open("Launcher.props", encoding="utf-8") as f:
        return re.search(r"<Version>(\d+\.\d+\.\d+)</Version>", f.read()).group(1)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("packages", nargs="+")
    parser.add_argument("--start", action="store_true")
    args = parser.parse_args()

    checks = {"Gantry_Windows.zip": check_windows, "Gantry_Linux.zip": check_linux, "Gantry_macOS.zip": check_macos}
    for path in args.packages:
        if args.start:
            start_loader(path)
            continue

        package = Package(path)
        checks[package.name](package)
        package.no_official_names()
        package.is_no_test_build()

    for error in errors:
        print(f"::error::{error}")

    sys.exit(1 if errors else 0)


if __name__ == "__main__":
    main()
