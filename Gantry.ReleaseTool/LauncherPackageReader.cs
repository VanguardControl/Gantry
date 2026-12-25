// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using NSec.Cryptography;
using SS14.Launcher.Errors;
using SS14.Launcher.Updates;

namespace Gantry.ReleaseTool;

/// <summary>
/// Looks into the packages of a launcher release before they are signed, the way the launcher does before it installs them.
/// </summary>
public static class LauncherPackageReader
{
    /// <summary>The packages that players get as updates, and the platforms in them. macOS only gets a notice.</summary>
    private static readonly (string File, string[] Platforms)[] Files =
    [
        ("Gantry_Windows.zip", ["win-x64"]),
        ("Gantry_Linux.zip", ["linux-x64", "linux-arm64"])
    ];

    /// <summary>Everything in a release that people can download.</summary>
    public static readonly string[] AllFiles = ["Gantry_Windows.zip", "Gantry_Linux.zip", "Gantry_macOS.zip"];

    /// <param name="folder">Where the packages are.</param>
    /// <param name="version">The version they have to contain.</param>
    /// <param name="downloadUrl">Where players will find the files.</param>
    /// <param name="publicKey">The launcher key, which has to be in them, or nobody could update from this version.</param>
    public static List<(string Platform, LauncherPackage Package)> Read(string folder, string version, string downloadUrl, PublicKey publicKey)
    {
        var result = new List<(string, LauncherPackage)>();
        foreach (var (file, platforms) in Files)
        {
            var path = Path.Combine(folder, file);
            using var zip = File.OpenRead(path);

            long unpacked;
            using (var archive = new ZipArchive(zip, ZipArchiveMode.Read, leaveOpen: true))
            {
                unpacked = archive.Entries.Sum(e => e.Length);
            }

            var target = Directory.CreateTempSubdirectory("gantry-package-").FullName;
            try
            {
                zip.Position = 0;
                PackageUnpacker.Unpack(zip, Path.Combine(target, "x"), unpacked);
                foreach (var platform in platforms)
                {
                    Check(file, Path.Combine(target, "x"), version, MinimumRule.Platforms.Single(p => p.Name == platform), publicKey);
                }
            }
            catch (LauncherException e)
            {
                throw new ToolException($"{file}: {e.Message} ({e.Code}).");
            }
            catch (Exception e) when (e is IOException or InvalidDataException)
            {
                throw new ToolException($"{file} can't be unpacked: {e.Message}");
            }
            finally
            {
                Directory.Delete(target, true);
            }

            zip.Position = 0;
            var package = new LauncherPackage($"{downloadUrl}/{file}", zip.Length, unpacked, Convert.ToHexString(SHA256.HashData(zip)));
            result.AddRange(platforms.Select(p => (p, package)));
        }

        return result;
    }

    private static void Check(string file, string folder, string version, LauncherPlatform platform, PublicKey publicKey)
    {
        if (!File.Exists(Path.Combine(folder, platform.Program)))
            throw new ToolException($"{file} doesn't contain {platform.Program}.");

        var inside = File.Exists(Path.Combine(folder, "version")) ? File.ReadAllText(Path.Combine(folder, "version")).Trim() : "none";
        if (inside != version)
            throw new ToolException($"{file} contains version {inside} instead of {version}. Does Launcher.props have the version of the tag?");

        var bin = Path.GetDirectoryName(Path.Combine(folder, platform.Program))!;
        var key = LauncherKey.Load(Path.Combine(bin, "launcher_signing_key"), Path.Combine(bin, "lupine_signing_key"));
        if (key == null || !key.Equals(publicKey))
            throw new ToolException($"{file} doesn't contain the public launcher key, so nobody could update from {version} to the next version.");
    }
}
