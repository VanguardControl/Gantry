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

    env = dict(os.environ, GANTRY_APPDATA_NAME=name, XDG_DATA_HOME=os.path.join(root, "data"))

    package = os.path.join(root, "package")
    os.mkdir(package)
    for entry in os.listdir(root):
        if entry not in ("package", "data"):
            shutil.move(os.path.join(root, entry), package)

    version = get_version()
    installed = os.path.join(versions, version)
    tries = os.path.join(versions, f"tries-{version}")

    run_launcher(package, env, logs, f"Running version {version} from {os.path.join(package, 'bin_x64')}", lambda: True)

    # The starter says that it is older, and the same files are the version it has to run.
    shutil.copytree(package, installed)
    with open(os.path.join(package, "version"), "w", newline="\n") as f:
        f.write("0.0.1\n")
    with open(os.path.join(versions, "state"), "w", newline="\n") as f:
        f.write(f"current={version}\n")

    # The launcher deletes the count once its window is open.
    run_launcher(package, env, logs, f"Running version {version} from {os.path.join(installed, 'bin_x64')}", lambda: not os.path.exists(tries))


def run_launcher(package: str, env: dict, logs: str, wanted: str, opened):
    if os.name == "nt":
        subprocess.run([os.path.join(package, "Gantry.exe")], env=env, check=True, timeout=60)
        process = None
    else:
        process = subprocess.Popen(
            ["xvfb-run", "-a", os.path.join(package, "Gantry")],
            env=env, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, start_new_session=True)

    text = ""
    for _ in range(60):
        time.sleep(1)
        text = ""
        if os.path.isdir(logs):
            for log in os.listdir(logs):
                with open(os.path.join(logs, log), encoding="utf-8", errors="replace") as f:
                    text += f.read()
        if wanted in text and "The window is open" in text.split(wanted)[-1] and opened():
            break

    if process is None:
        subprocess.run(["taskkill", "/F", "/IM", "Gantry.exe"], check=False)
    else:
        os.killpg(process.pid, signal.SIGKILL)
        process.wait()
    # Windows keeps the files locked until the process is gone.
    time.sleep(3)

    print(text)
    expect(wanted in text, f"The launcher did not log: {wanted}")
    expect("The window is open" in text.split(wanted)[-1] and opened(), "The launcher did not get as far as its window")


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

    for error in errors:
        print(f"::error::{error}")

    sys.exit(1 if errors else 0)


if __name__ == "__main__":
    main()
