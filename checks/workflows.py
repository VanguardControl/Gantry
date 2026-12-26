#!/usr/bin/env python3
# SPDX-License-Identifier: AGPL-3.0-or-later

"""Checks what every workflow has to keep to. It only reads files."""

import glob
import os
import re
import sys

# Nothing runs by itself. A pull request gets one job, and everything else waits for a person who releases something.
ALLOWED = {
    "check.yml": {"pull_request"},
    "client-release.yml": {"workflow_dispatch"},
    "client-publish.yml": {"release"},
    "launcher-publish.yml": {"release", "workflow_dispatch"},
    "launcher-rings.yml": {"workflow_dispatch"},
    "publish-release.yml": {"push"},
    # Not there yet, see RELEASING.md.
    "client-list-check.yml": {"schedule", "workflow_dispatch"},
}


def main():
    errors = []
    for path in sorted(glob.glob(".github/workflows/*.y*ml")):
        name = os.path.basename(path)
        with open(path, encoding="utf-8") as f:
            text = f.read()

        block = re.search(r"^on:\n((?:[ #].*\n|\n)+)", text, re.MULTILINE)
        triggers = set(re.findall(r"^  (\w+):", block.group(1), re.MULTILINE)) if block else set()
        if triggers != ALLOWED.get(name):
            errors.append(f"{name}: it starts on {sorted(triggers)}, which isn't what checks/workflows.py allows")
        if name == "publish-release.yml" and not re.search(r"^  push:\n    tags:\n    - 'v\*'\n\n", text, re.MULTILINE):
            errors.append(f"{name}: it has to start on v tags only")

        # Only with this does a step fail when a command before a pipe fails.
        if name != "check.yml" and "\ndefaults:\n  run:\n    shell: bash\n" not in text:
            errors.append(f"{name}: no default shell: bash, so a failure before a pipe is hidden")
        for action in re.findall(r"uses: *(\S+)", text):
            if not re.search(r"@[0-9a-f]{40}$", action):
                errors.append(f"{name}: {action} is not pinned to a full hash")
        for repository in re.findall(r"repository: *(\S+)", text):
            if (name, repository) != ("client-release.yml", "VanguardControl/Lupine"):
                errors.append(f"{name}: it fetches {repository}")

    print("\n".join(errors) or "All workflows are fine")
    sys.exit(bool(errors))


main()
