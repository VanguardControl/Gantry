# SPDX-License-Identifier: AGPL-3.0-or-later

"""Finds and stops only the programs that a check started itself, by the folder they are in. Somebody's own Gantry has the same name."""

import os
import subprocess

LIST = """
[Console]::OutputEncoding = [Text.Encoding]::UTF8
Get-Process Gantry, Gantry.Loader -ErrorAction SilentlyContinue | ForEach-Object { "$($_.Id)|$($_.Path)" }
exit 0
"""


def every() -> list[tuple[int, str]]:
    """Each Gantry on this machine that we may look at: its number and its program."""
    found = []
    if os.name == "nt":
        listed = subprocess.run(["powershell", "-NoProfile", "-Command", LIST], capture_output=True, encoding="utf-8", check=True).stdout
        for line in listed.splitlines():
            number, _, path = line.partition("|")
            if number.isdigit():
                found.append((int(number), path))
        return found

    if not os.path.isdir("/proc"):
        return found
    for process in os.listdir("/proc"):
        try:
            path = os.readlink(f"/proc/{process}/exe")
        except OSError:
            continue
        if process.isdigit() and os.path.basename(path) in ("Gantry", "Gantry.Loader"):
            found.append((int(process), path))
    return found


def running(*folders: str) -> list[int]:
    """The ones whose program is in one of these folders."""
    # realpath, because Windows can name the folder for temporary files in a short way.
    roots = [os.path.normcase(os.path.realpath(folder)) + os.sep for folder in folders]
    return [number for number, path in every()
            if path and any(os.path.normcase(os.path.realpath(path)).startswith(root) for root in roots)]


def stop(*folders: str):
    for number in running(*folders):
        command = ["taskkill", "/F", "/PID", str(number)] if os.name == "nt" else ["kill", "-KILL", str(number)]
        subprocess.run(command, check=False, capture_output=True)
