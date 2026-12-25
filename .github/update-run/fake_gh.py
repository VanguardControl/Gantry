#!/usr/bin/env python3
# SPDX-License-Identifier: AGPL-3.0-or-later

"""Stands in for GitHub's program gh in update_run.py. Drafts are folders in FAKE_GH_DIR."""

import json
import os
import shutil
import sys

ROOT = os.environ["FAKE_GH_DIR"]
COMMIT = "a" * 40


def option(args: list[str], name: str) -> str:
    return args[args.index(name) + 1]


def main(args: list[str]):
    match args[:2]:
        case ["release", "view"]:
            files = os.listdir(os.path.join(ROOT, args[2]))
            print(json.dumps({"isDraft": True, "assets": [{"name": f} for f in files]}))
        case ["release", "download"]:
            for i, arg in enumerate(args):
                if arg == "--pattern":
                    shutil.copy(os.path.join(ROOT, args[2], args[i + 1]), option(args, "--dir"))
        case ["release", "upload"]:
            shutil.copy(args[3], os.path.join(ROOT, args[2]))
        case ["release", "create"]:
            os.makedirs(os.path.join(ROOT, args[2]))
            shutil.copy(args[3], os.path.join(ROOT, args[2]))
        case ["attestation", "verify"]:
            assert os.path.isfile(args[2])
            certificate = {"sourceRepositoryDigest": COMMIT}
            print(json.dumps([{"verificationResult": {"signature": {"certificate": certificate}}}]))
        case ["api", path] if "/commits/" in path:
            print(json.dumps({"sha": COMMIT}))
        case ["api", path] if path.endswith(f"/compare/{COMMIT}...master"):
            print(json.dumps({"status": "identical"}))
        case _:
            sys.exit(f"The stand-in for gh doesn't know {args}")


main(sys.argv[1:])
