#!/usr/bin/env python3
# SPDX-License-Identifier: AGPL-3.0-or-later

"""Checks the client zips that Lupine's Tools/package_client_build.py made: check_client_build.py <build name> <folder>"""

import os
import sys
import zipfile

PLATFORMS = ["win-x64", "linux-x64", "linux-arm64", "osx-x64", "osx-arm64"]


def check(build: str, folder: str) -> list[str]:
    errors = []

    expected = {f"Robust.Client_{rid}.zip" for rid in PLATFORMS}
    found = {f for f in os.listdir(folder) if f.endswith(".zip")}
    if found != expected:
        errors.append(f"Expected {sorted(expected)}, found {sorted(found)}")

    for name in sorted(found & expected):
        # SS14.Loader looks inside the app bundle on macOS.
        root = "Space Station 14.app/Contents/Resources/" if "_osx-" in name else ""
        with zipfile.ZipFile(os.path.join(folder, name)) as package:
            if (broken := package.testzip()) is not None:
                errors.append(f"{name}: {broken} is damaged")

            files = set(package.namelist())
            for file in ("Robust.Client.dll", "Robust.Shared.dll"):
                if root + file not in files:
                    errors.append(f"{name}: {file} is missing")

            if not any(f.startswith(root + "Resources/") for f in files):
                errors.append(f"{name}: the resources are missing")

            # The name is compiled in, and the handshake with the server uses it.
            shared = root + "Robust.Shared.dll"
            if shared in files and build.encode() not in package.read(shared):
                errors.append(f"{name}: it was not compiled as {build}")

        print(f"{name}: {len(files)} files, {os.path.getsize(os.path.join(folder, name)) / 1024 / 1024:.1f} MiB")

    return errors


if __name__ == "__main__":
    problems = check(sys.argv[1], sys.argv[2])
    for problem in problems:
        print(f"::error::{problem}")
    sys.exit(1 if problems else 0)
