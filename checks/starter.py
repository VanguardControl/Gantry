#!/usr/bin/env python3
# SPDX-License-Identifier: AGPL-3.0-or-later

"""Checks which version a starter picks: starter.py <Gantry.exe or PublishFiles/SS14.Launcher>

The Windows and the Linux starter are different programs, so both run through the same cases."""

import os
import platform
import shutil
import subprocess
import sys
import tempfile
import time

WINDOWS = os.name == "nt"
PROGRAM = "Gantry.exe" if WINDOWS else "Gantry"
BIN = "bin_x64"

# name, built-in version, installed versions, state, the age of each try in seconds, expected
CASES = [
    ("nothing installed", "0.1.0", [], None, {}, "built-in"),
    ("current", "0.1.0", ["0.2.0", "0.3.0"], "current=0.3.0\nprevious=0.2.0\n", {}, "0.3.0"),
    ("numbers, not text", "0.9.0", ["0.10.0"], "current=0.10.0\n", {}, "0.10.0"),
    ("one failed start", "0.1.0", ["0.2.0", "0.3.0"], "current=0.3.0\nprevious=0.2.0\n", {"0.3.0": [60]}, "0.3.0"),
    ("two failed starts", "0.1.0", ["0.2.0", "0.3.0"], "current=0.3.0\nprevious=0.2.0\n", {"0.3.0": [60, 90]}, "0.2.0"),
    ("two starts on their way", "0.1.0", ["0.2.0", "0.3.0"], "current=0.3.0\nprevious=0.2.0\n", {"0.3.0": [1, 2, 3]}, "0.3.0"),
    ("one failed, one on its way", "0.1.0", ["0.2.0", "0.3.0"], "current=0.3.0\nprevious=0.2.0\n", {"0.3.0": [60, 2]}, "0.3.0"),
    ("clock was set back", "0.1.0", ["0.2.0", "0.3.0"], "current=0.3.0\nprevious=0.2.0\n", {"0.3.0": [-3600, -3600]}, "0.2.0"),
    ("tries of another version", "0.1.0", ["0.3.0"], "current=0.3.0\n", {"10.3.0": [60, 60], "0.3.01": [60, 60]}, "0.3.0"),
    ("both failed", "0.1.0", ["0.2.0", "0.3.0"], "current=0.3.0\nprevious=0.2.0\n", {"0.3.0": [60, 60], "0.2.0": [60, 60, 60]}, "built-in"),
    ("folder is gone", "0.1.0", ["0.2.0"], "current=0.3.0\nprevious=0.2.0\n", {}, "0.2.0"),
    ("same as built-in", "0.3.0", ["0.3.0"], "current=0.3.0\n", {}, "built-in"),
    ("built-in is newer", "0.4.0", ["0.3.0"], "current=0.3.0\n", {}, "built-in"),
    ("no built-in version", None, ["0.3.0"], "current=0.3.0\n", {}, "0.3.0"),
    ("Windows line ends", "0.1.0", ["0.3.0"], "current=0.3.0\r\n", {}, "0.3.0" if WINDOWS else "built-in"),
    ("a path", "0.1.0", ["0.3.0"], "current=../versions/0.3.0\n", {}, "built-in"),
    ("a command", "0.1.0", ["0.3.0"], "current=$(touch evil)\n", {}, "built-in"),
    ("leading zero", "0.1.0", ["0.03.0"], "current=0.03.0\n", {}, "built-in"),
    ("four numbers", "0.1.0", ["0.3.0.0"], "current=0.3.0.0\n", {}, "built-in"),
    ("damaged", "0.1.0", ["0.3.0"], "\0\0\0\0", {}, "built-in"),
    ("empty", "0.1.0", ["0.3.0"], "", {}, "built-in"),
]


def write(path: str, text: str):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", newline="") as f:
        f.write(text)


def main():
    source = os.path.abspath(sys.argv[1])
    failed = 0
    for name, built_in, installed, state, tries, expected in CASES:
        with tempfile.TemporaryDirectory() as root:
            starter = os.path.join(root, "Folder With Spaces", PROGRAM)
            os.makedirs(os.path.dirname(starter))
            shutil.copy(source, starter)
            os.chmod(starter, 0o755)

            env = dict(os.environ)
            if WINDOWS:
                # The folder comes from Windows itself, so the test uses a data folder of its own in there.
                env["GANTRY_APPDATA_NAME"] = "starter-test"
                data = os.path.join(env["LOCALAPPDATA"], "Gantry", "starter-test")
                shutil.rmtree(data, ignore_errors=True)
            else:
                env["XDG_DATA_HOME"] = os.path.join(root, "data")
                data = os.path.join(root, "data", "Gantry", "launcher")
            versions = os.path.join(data, "versions")

            if built_in:
                write(os.path.join(root, "Folder With Spaces", "version"), built_in + "\n")
            for version in installed:
                write(os.path.join(versions, version, BIN, PROGRAM), "")
            if state is not None:
                write(os.path.join(versions, "state"), state)
            for version, ages in tries.items():
                for number, age in enumerate(ages):
                    path = os.path.join(versions, f"try-{version}-{number}")
                    write(path, "")
                    os.utime(path, (time.time() - age, time.time() - age))

            result = subprocess.run([starter, "--which"], env=env, cwd=root, capture_output=True, text=True, timeout=60)
            picked = result.stdout.strip()
            count = len([f for f in os.listdir(versions) if f.startswith("try-")]) if os.path.isdir(versions) else 0
            ok = picked == expected and result.returncode == 0 and count == sum(map(len, tries.values()))
            failed += not ok
            print(f"{'ok  ' if ok else 'FAIL'} {name}: {picked!r}" + ("" if ok else f", expected {expected!r} {result.stderr}"))

    if WINDOWS:
        shutil.rmtree(os.path.join(os.environ["LOCALAPPDATA"], "Gantry", "starter-test"), ignore_errors=True)
    if failed:
        print(f"::error::The starter picked the wrong version in {failed} cases")
    sys.exit(1 if failed else 0)


if __name__ == "__main__":
    main()
