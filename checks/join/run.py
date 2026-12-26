#!/usr/bin/env python3
# SPDX-License-Identifier: AGPL-3.0-or-later

"""Joins a Wolfgate server on Lupine with the official client and with ours: run.py <Gantry> <a clone of Wolfgate>. See check.py.

Gantry is a copy that may be built in. The clone's RobustToolbox has to be at the Lupine commit that is to be tested."""

import os
import shutil
import subprocess
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))

gantry, wolfgate = map(os.path.abspath, sys.argv[1:3])
work = tempfile.mkdtemp(prefix="gantry-join-")


def run(*args: str, cwd: str = work, **env: str):
    print(f"--- {' '.join(args)}", flush=True)
    subprocess.run(args, cwd=cwd, env={**os.environ, **env}, check=True)


def package(*args: str):
    run("dotnet", "run", "--project", "Content.Packaging", "--configuration", "Release", "--no-build", *args, cwd=wolfgate)


def main():
    # The scripts next to this one expect both under these names.
    os.symlink(gantry, os.path.join(work, "gantry"))
    os.symlink(wolfgate, os.path.join(work, "wolfgate"))
    engine = os.path.join(wolfgate, "RobustToolbox")
    for folder in (wolfgate, engine):
        run("git", "log", "-1", "--format=%H %s", cwd=folder)

    run(sys.executable, os.path.join(HERE, "download.py"))
    run("dotnet", "build", "Content.Packaging", "--configuration", "Release", "/m", cwd=wolfgate)
    package("server", "--platform", "linux-x64")
    package("client", "--no-wipe-release")
    run(sys.executable, "Tools/package_client_build.py", "--platform", "linux-x64", cwd=engine)
    run("dotnet", "publish", "SS14.Loader/SS14.Loader.csproj", "--runtime", "linux-x64", "--no-self-contained", "--configuration", "Release",
        "/p:FullRelease=True", "/p:RobustILLink=true", cwd=gantry)
    for marked in ("true", "false"):
        run("dotnet", "build", os.path.join(gantry, "checks/join/LupineProof/Content.Client.LupineProof.csproj"), "-c", "Release",
            f"-p:Marked={marked}", f"-p:EngineBin={engine}/bin/Client/linux-x64/publish",
            f"-p:BaseIntermediateOutputPath={work}/work/obj-{marked}/", "-o", f"{work}/work/proof-{marked}")

    # Drawn by the processor on a screen of its own, and without sound.
    dotnet = os.environ.get("DOTNET_ROOT") or os.path.dirname(os.path.realpath(shutil.which("dotnet")))
    run("xvfb-run", "--auto-servernum", "--server-args=-screen 0 1280x800x24", sys.executable, os.path.join(HERE, "join.py"),
        LIBGL_ALWAYS_SOFTWARE="1", ALSOFT_DRIVERS="null", DOTNET_ROOT=dotnet)


try:
    main()
except subprocess.CalledProcessError as e:
    print(f"::error::Failed. The logs are in {work}/work/logs")
    sys.exit(e.returncode)
shutil.rmtree(work, ignore_errors=True)
