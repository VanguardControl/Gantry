#!/usr/bin/env python3

import argparse
import glob
import os
import re
import shutil
import subprocess

from download_net_runtime import (
    PLATFORM_LINUX,
    PLATFORM_LINUX_ARM64,
    PLATFORM_MACOS,
    PLATFORM_MACOS_ARM64,
    PLATFORM_WINDOWS,
    PLATFORM_WINDOWS_ARM64,
    update_netcore_runtime,
)
from exe_set_subsystem import set_subsystem

TFM = "net10.0"

p = os.path.join

# Names in the packages. The projects and the files in PublishFiles keep upstream's names.
NAME = "Gantry"
MAC_CLIENT_NAME = "Gantry Client"
APPHOST_NAMES = {
    "SS14.Launcher": NAME,
    "SS14.Loader": "Gantry.Loader",
}

def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("platform", nargs="*")
    parser.add_argument("--x64-only", action="store_true")

    args = parser.parse_args()
    platforms: list[str] = args.platform
    x64_only: bool = args.x64_only

    script_path = os.path.dirname(os.path.realpath(__file__))
    os.chdir(script_path)

    if "windows" in platforms:
        publish_windows(x64_only)
    if "linux" in platforms:
        publish_linux(x64_only)
    if "osx" in platforms:
        publish_osx()


def publish_windows(x64_only: bool):
    update_netcore_runtime([PLATFORM_WINDOWS])
    if not x64_only:
        update_netcore_runtime([PLATFORM_WINDOWS_ARM64])

    clear_prev_publish("Windows")

    dotnet_publish("SS14.Launcher/SS14.Launcher.csproj", "win-x64", False, "/p:FullRelease=True", "/p:RobustILLink=true")
    dotnet_publish("SS14.Loader/SS14.Loader.csproj", "win-x64", False, "/p:FullRelease=True", "/p:RobustILLink=true")
    if os.name == 'nt':
        dotnet_publish("SS14.Launcher.Bootstrap/SS14.Launcher.Bootstrap.csproj", "win-x64", True, "/p:FullRelease=True", "/p:RobustILLink=true")

    safe_set_subsystem(f"SS14.Launcher/bin/Release/{TFM}/win-x64/publish/SS14.Launcher.exe")
    safe_set_subsystem(f"SS14.Loader/bin/Release/{TFM}/win-x64/publish/SS14.Loader.exe")

    if not x64_only:
        dotnet_publish("SS14.Launcher/SS14.Launcher.csproj", "win-arm64", False, "/p:FullRelease=True", "/p:RobustILLink=true")
        dotnet_publish("SS14.Loader/SS14.Loader.csproj", "win-arm64", False, "/p:FullRelease=True", "/p:RobustILLink=true")
        safe_set_subsystem(f"SS14.Launcher/bin/Release/{TFM}/win-arm64/publish/SS14.Launcher.exe")
        safe_set_subsystem(f"SS14.Loader/bin/Release/{TFM}/win-arm64/publish/SS14.Loader.exe")

    os.makedirs("bin/publish/Windows/bin_x64", exist_ok=True)
    os.makedirs("bin/publish/Windows/dotnet_x64", exist_ok=True)
    if not x64_only:
        os.makedirs("bin/publish/Windows/bin_arm64", exist_ok=True)
        os.makedirs("bin/publish/Windows/dotnet_arm64", exist_ok=True)

    bootstrap_path = f"SS14.Launcher.Bootstrap/bin/Release/{TFM}-windows/win-x64/publish/{NAME}.exe"
    # Natively compiled copy we need to get from a separate worker.
    if os.path.isfile(f"{NAME}.exe"):
        bootstrap_path = f"{NAME}.exe"
    shutil.copyfile(bootstrap_path, f"bin/publish/Windows/{NAME}.exe")
    shutil.copyfile("SS14.Launcher.Bootstrap/console.bat", "bin/publish/Windows/console.bat")

    shutil.copytree("Dependencies/dotnet/windows", "bin/publish/Windows/dotnet_x64", dirs_exist_ok=True)
    shutil.copytree(f"SS14.Launcher/bin/Release/{TFM}/win-x64/publish", "bin/publish/Windows/bin_x64", dirs_exist_ok=True)
    shutil.copytree(f"SS14.Loader/bin/Release/{TFM}/win-x64/publish", "bin/publish/Windows/bin_x64", dirs_exist_ok=True)
    rename_apphosts("bin/publish/Windows/bin_x64", ".exe")

    if not x64_only:
        shutil.copytree("Dependencies/dotnet/windows-arm64", "bin/publish/Windows/dotnet_arm64", dirs_exist_ok=True)
        shutil.copytree(f"SS14.Launcher/bin/Release/{TFM}/win-arm64/publish", "bin/publish/Windows/bin_arm64", dirs_exist_ok=True)
        shutil.copytree(f"SS14.Loader/bin/Release/{TFM}/win-arm64/publish", "bin/publish/Windows/bin_arm64", dirs_exist_ok=True)
        rename_apphosts("bin/publish/Windows/bin_arm64", ".exe")

    copy_legal_files("bin/publish/Windows")
    write_version("bin/publish/Windows")
    shutil.make_archive(f"{NAME}_Windows", "zip", "bin/publish/Windows")

def publish_linux(x64_only: bool):
    update_netcore_runtime([PLATFORM_LINUX])
    if not x64_only:
        update_netcore_runtime([PLATFORM_LINUX_ARM64])

    clear_prev_publish("Linux")

    os.makedirs("bin/publish/Linux", exist_ok=True)

    dotnet_publish("SS14.Launcher/SS14.Launcher.csproj", "linux-x64", False, "/p:FullRelease=True", "/p:RobustILLink=true")
    dotnet_publish("SS14.Loader/SS14.Loader.csproj", "linux-x64", False, "/p:FullRelease=True", "/p:RobustILLink=true")

    if not x64_only:
        dotnet_publish("SS14.Launcher/SS14.Launcher.csproj", "linux-arm64", False, "/p:FullRelease=True", "/p:RobustILLink=true")
        dotnet_publish("SS14.Loader/SS14.Loader.csproj", "linux-arm64", False, "/p:FullRelease=True", "/p:RobustILLink=true")

    os.makedirs("bin/publish/Linux/bin_x64", exist_ok=True)
    os.makedirs("bin/publish/Linux/dotnet_x64", exist_ok=True)
    if not x64_only:
        os.makedirs("bin/publish/Linux/bin_arm64", exist_ok=True)
        os.makedirs("bin/publish/Linux/dotnet_arm64", exist_ok=True)

    shutil.copytree("Dependencies/dotnet/linux", "bin/publish/Linux/dotnet_x64", dirs_exist_ok=True)
    shutil.copytree(f"SS14.Launcher/bin/Release/{TFM}/linux-x64/publish", "bin/publish/Linux/bin_x64", dirs_exist_ok=True)
    shutil.copytree(f"SS14.Loader/bin/Release/{TFM}/linux-x64/publish", "bin/publish/Linux/bin_x64", dirs_exist_ok=True)
    rename_apphosts("bin/publish/Linux/bin_x64")

    if not x64_only:
        shutil.copytree("Dependencies/dotnet/linux-arm64", "bin/publish/Linux/dotnet_arm64", dirs_exist_ok=True)
        shutil.copytree(f"SS14.Launcher/bin/Release/{TFM}/linux-arm64/publish", "bin/publish/Linux/bin_arm64", dirs_exist_ok=True)
        shutil.copytree(f"SS14.Loader/bin/Release/{TFM}/linux-arm64/publish", "bin/publish/Linux/bin_arm64", dirs_exist_ok=True)
        rename_apphosts("bin/publish/Linux/bin_arm64")

    shutil.copy("PublishFiles/SS14.Launcher", f"bin/publish/Linux/{NAME}")
    shutil.copy("PublishFiles/SS14.desktop", f"bin/publish/Linux/{NAME}.desktop")
    shutil.copyfile("SS14.Launcher/Assets/icon.ico", f"bin/publish/Linux/{NAME}.ico")

    copy_legal_files("bin/publish/Linux")
    write_version("bin/publish/Linux")
    shutil.make_archive(f"{NAME}_Linux", "zip", "bin/publish/Linux")


def publish_osx():
    update_netcore_runtime([PLATFORM_MACOS, PLATFORM_MACOS_ARM64])

    clear_prev_publish("macOS")

    os.makedirs("bin/publish/macOS", exist_ok=True)
    app_root = f"bin/publish/macOS/{NAME}.app"
    shutil.copytree("PublishFiles/Space Station 14 Launcher.app", app_root)

    res_root = f"{app_root}/Contents/Resources"
    loader_app_root = f"{res_root}/{MAC_CLIENT_NAME}.app"

    # The new names of the executables must match CFBundleExecutable in each Info.plist.
    os.rename(f"{app_root}/Contents/MacOS/SS14", f"{app_root}/Contents/MacOS/Gantry")
    os.rename(f"{res_root}/Space Station 14.app", loader_app_root)
    os.rename(f"{loader_app_root}/Contents/MacOS/SS14", f"{loader_app_root}/Contents/MacOS/GantryClient")

    loader_res_root = f"{loader_app_root}/Contents/Resources"

    for arch in ["x64", "arm64"]:
        full_arch_name = "x86_64" if arch == "x64" else arch
        dotnet_publish("SS14.Launcher/SS14.Launcher.csproj", f"osx-{arch}", False, "/p:FullRelease=True", "/p:RobustILLink=true")
        dotnet_publish("SS14.Loader/SS14.Loader.csproj", f"osx-{arch}", False, "/p:FullRelease=True", "/p:RobustILLink=true")

        shutil.copytree(f"SS14.Launcher/bin/Release/{TFM}/osx-{arch}/publish", f"{res_root}/{full_arch_name}/bin", dirs_exist_ok=True)
        shutil.copytree(f"SS14.Loader/bin/Release/{TFM}/osx-{arch}/publish", f"{loader_res_root}/{full_arch_name}/bin", dirs_exist_ok=True)

    shutil.copytree("Dependencies/dotnet/mac", f"{res_root}/x86_64/dotnet")
    shutil.copytree("Dependencies/dotnet/mac-arm64", f"{res_root}/arm64/dotnet")

    copy_legal_files("bin/publish/macOS")
    shutil.make_archive(f"{NAME}_macOS", "zip", "bin/publish/macOS/")

def rename_apphosts(bin_dir: str, extension: str = ""):
    # The path of the .dll to run is stored inside the apphost, so only the file name changes.
    for old, new in APPHOST_NAMES.items():
        os.rename(p(bin_dir, old + extension), p(bin_dir, new + extension))


def copy_legal_files(package_dir: str):
    shutil.copyfile("LICENSE", p(package_dir, "LICENSE"))
    shutil.copyfile("LICENSE.txt", p(package_dir, "LICENSE.txt"))
    shutil.copyfile("SS14.Launcher/Assets/attribution.yml", p(package_dir, "attribution.yml"))


def write_version(package_dir: str):
    # The starter compares it with the versions that Gantry installed itself.
    with open(p(package_dir, "version"), "w", newline="\n") as f:
        f.write(get_version() + "\n")


def get_version() -> str:
    with open("Launcher.props", encoding="utf-8") as f:
        return re.search(r"<Version>(\d+\.\d+\.\d+)</Version>", f.read()).group(1)


def clear_prev_publish(publish_dir: str):
    shutil.rmtree(f"bin/publish/{publish_dir}", ignore_errors=True)

    for path in glob.glob("**/bin"):
        shutil.rmtree(path)


def run(*args: str):
    subprocess.run(args, shell=False, check=True)

def safe_set_subsystem(exe: str):
    if os.name != 'nt':
        set_subsystem(exe, 2)

def dotnet_publish(proj: str, rid: str, self_contained: bool, *args: str):
    run(
        "dotnet",
        "publish",
        proj,
        "--runtime",
        rid,
        "--self-contained" if self_contained else "--no-self-contained",
        "--configuration",
        "Release",
        "/nologo",
        *args)

if __name__ == "__main__":
    main()
