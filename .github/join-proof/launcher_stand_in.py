#!/usr/bin/env python3
# SPDX-License-Identifier: AGPL-3.0-or-later
"""What the game starts when it wants to be started again by the launcher. Writes down how it was called; rejoin.py then
does what the launcher would."""
import json
import os
import sys
import time

folder, name = os.environ["JOIN_PROOF_REDIALS"], os.environ["JOIN_PROOF_CLIENT"]
path = os.path.join(folder, f"{name}-{time.time_ns()}.json")
with open(path + ".part", "w", encoding="utf-8") as file:
    json.dump({"time": time.time(), "name": name, "args": sys.argv[1:],
               "leaked": sorted(key for key in os.environ if key.startswith(("ROBUST_AUTH", "SS14_LOADER")))}, file)
os.rename(path + ".part", path)
