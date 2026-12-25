// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using NSec.Cryptography;
using SS14.Launcher;
using SS14.Launcher.Updates;

namespace Gantry.ReleaseTool;

/// <summary>
/// The commands around versions of the launcher. The private key never leaves the PC of the person who runs them.
/// </summary>
public sealed class LauncherCommands(IGitHub github, TextReader input, TextWriter output, Func<string, string?> env)
{
    private const string ListFile = "launcher.json";
    private const string Checksums = "SHA256SUMS";
    private const string DownloadUrl = "https://github.com/VanguardControl/Gantry/releases/download";

    public void Run(string command, Options options)
    {
        var publicKey = LauncherKey.Load(
                            options.Get("public") ?? "SS14.Launcher/launcher_signing_key",
                            options.Get("client-key") ?? "SS14.Launcher/lupine_signing_key")
                        ?? throw new ToolException(
                            "There is no public launcher key yet, only the placeholder, or it is the same as the client key. See \"Keys\" in RELEASING.md.");

        switch (command)
        {
            case "sign-launcher":
                SignRelease(options, publicKey);
                break;

            case "renew-launcher":
                Renew(options, publicKey);
                break;

            case "set-ring":
                SetRing(options, publicKey);
                break;

            case "check-launcher":
                Check(options, publicKey);
                break;
        }
    }

    private void SignRelease(Options options, PublicKey publicKey)
    {
        RefuseBuildServers();

        var tag = options.Require("release");
        var version = tag.StartsWith('v') ? tag[1..] : "";
        if (!VersionFolder.IsVersion(version))
            throw new ToolException($"{tag} is not a tag like v0.43.0.");

        var (isDraft, files) = github.ReadRelease(tag);
        if (!isDraft)
            throw new ToolException($"{tag} is already published. Only a draft can be signed.");

        if (files.Contains(ListFile))
            throw new ToolException($"{tag} is already signed. To sign it again, delete {ListFile} from the draft first.");

        string[] wanted = [.. LauncherPackageReader.AllFiles, Checksums];
        if (wanted.Except(files).ToList() is { Count: > 0 } missing)
            throw new ToolException($"The draft {tag} has no {string.Join(", ", missing)}. Did its workflow finish?");

        WithFolder(folder =>
        {
            output.WriteLine($"Downloading the packages of {tag}...");
            github.Download(tag, wanted, folder);
            CheckSums(folder);

            var commit = CheckOrigin(tag, folder);
            var packages = LauncherPackageReader.Read(folder, version, $"{DownloadUrl}/{tag}", publicKey);

            var live = ReadLive(options, publicKey);
            var next = live?.Next() ?? LauncherList.CreateFirst();
            next.Add(version, packages);
            RaiseMinimum(next, options);

            output.WriteLine();
            output.WriteLine($"Version {version}, built by our release workflow from commit {commit}, which is on master.");
            foreach (var file in LauncherPackageReader.AllFiles)
            {
                output.WriteLine($"  {file}  {new FileInfo(Path.Combine(folder, file)).Length:N0} bytes  SHA-256 {HashOf(Path.Combine(folder, file))}");
            }

            var signed = Sign(next, live, options, publicKey, version);
            var path = Path.Combine(folder, ListFile);
            File.WriteAllBytes(path, signed);
            github.Upload(tag, path);

            output.WriteLine($"Signed, and {ListFile} is in the draft {tag}. Next: publish the draft. Staff get the version first.");
        });
    }

    private void Renew(Options options, PublicKey publicKey)
    {
        RefuseBuildServers();

        var live = ReadLive(options, publicKey) ?? throw new ToolException("There is no list yet that could be renewed.");
        var next = live.Next();
        RaiseMinimum(next, options);

        var signed = Sign(next, live, options, publicKey, $"list {next.Serial}");
        WithFolder(folder =>
        {
            var path = Path.Combine(folder, ListFile);
            File.WriteAllBytes(path, signed);

            var tag = $"launcher-info-{next.Serial}";
            github.CreateDraft(tag, $"Launcher List {next.Serial}", "A new list of launcher versions for Gantry. There is nothing to download here.", path);
            output.WriteLine($"Signed, and the draft {tag} is ready. Next: publish it.");
        });
    }

    /// <summary>Without the private key, for the workflow that publishes a signed list.</summary>
    private void Check(Options options, PublicKey publicKey)
    {
        var list = LauncherList.Read(File.ReadAllBytes(options.Require("list")), publicKey);
        list.Print(output);

        // Only list 1 can be the first, so nothing has to be fetched to see whether that is true.
        if (options.Get("first") == "yes")
            list.CheckFollows(null);
        else if (options.Get("live") != null)
            list.CheckFollows(ReadLive(options, publicKey));

        list.CheckMinimum(ReadRings(options));

        if (options.Get("packages") is { } folder)
        {
            var version = options.Require("version");
            var expected = LauncherPackageReader.Read(folder, version, $"{DownloadUrl}/v{version}", publicKey);
            var listed = list.Info.Versions.GetValueOrDefault(version)?.Packages;
            if (listed == null || listed.Count != expected.Count || expected.Any(e => listed.GetValueOrDefault(e.Platform) != e.Package))
                throw new ToolException($"The packages of {version} are not the ones in the list.");
        }

        if (options.Get("min-days") is { } days && list.Info.Expires < DateTimeOffset.UtcNow.AddDays(int.Parse(days)))
            throw new ToolException($"The launcher list expires on {list.Info.Expires:yyyy-MM-dd}. Somebody with the key has to run renew-launcher.");

        output.WriteLine("The list is fine.");
    }

    /// <summary>
    /// Opens a version further, or stops it. Refuses what would lock out players below the minimum version.
    /// </summary>
    private void SetRing(Options options, PublicKey publicKey)
    {
        var info = LauncherList.Read(File.ReadAllBytes(options.Require("list")), publicKey).Info;
        var old = ReadRings(options);
        var rings = old?.Versions.ToDictionary() ?? [];
        var version = options.Require("version");
        var to = options.Require("to") switch
        {
            "stopped" => UpdateRing.Stopped,
            "staff" => UpdateRing.Staff,
            "volunteers" => UpdateRing.Volunteers,
            "everyone" => UpdateRing.Everyone,
            var other => throw new ToolException($"{other} is not one of stopped, staff, volunteers, everyone.")
        };

        if (!info.Versions.ContainsKey(version) && !rings.ContainsKey(version))
            throw new ToolException($"{version} is not published. Published are: {string.Join(", ", info.Versions.Keys)}.");

        if (options.Get("only-new") != "yes" || !rings.ContainsKey(version))
        {
            var isLower = to < rings.GetValueOrDefault(version);
            var before = MinimumRule.FindProblem(info, old);
            rings[version] = to;

            if (isLower && before == null && MinimumRule.FindProblem(info, RingsOf(rings)) is { } problem)
                throw new ToolException($"{version} can't be set to {NameOf(to)}. {problem} {FindWayOut(info, rings, version)}");
        }

        foreach (var (name, ring) in rings.OrderByDescending(r => Version.Parse(r.Key)))
        {
            output.WriteLine($"{name}: {NameOf(ring)}");
        }

        // With the launcher's own code, before anything is written.
        RingsOf(rings);
        File.WriteAllBytes(options.Require("out"), Write(rings));
    }

    private static string FindWayOut(LauncherInfo info, Dictionary<string, UpdateRing> rings, string version)
    {
        var other = info.Versions.Keys
            .Where(v => v != version && rings.GetValueOrDefault(v) != UpdateRing.Stopped)
            .OrderByDescending(Version.Parse)
            .FirstOrDefault(v => MinimumRule.FindProblem(info, RingsOf(new Dictionary<string, UpdateRing>(rings) { [v] = UpdateRing.Everyone })) == null);

        return other != null
            ? $"Do this instead: set {other} to everyone, then try {version} again."
            : $"Do this instead: release a fixed, higher version, set it to everyone, then try {version} again. "
              + "Until then, players can join with the official launcher.";
    }

    private static UpdateRings RingsOf(Dictionary<string, UpdateRing> rings)
        => UpdateRings.Parse(Write(rings)) ?? throw new ToolException("The launcher could not read the new rings.json.");

    private static byte[] Write(Dictionary<string, UpdateRing> rings)
    {
        var versions = rings.OrderByDescending(r => Version.Parse(r.Key)).ToDictionary(r => r.Key, r => NameOf(r.Value));
        return JsonSerializer.SerializeToUtf8Bytes(new { versions }, new JsonSerializerOptions { WriteIndented = true });
    }

    private static string NameOf(UpdateRing ring) => ring.ToString().ToLowerInvariant();

    private byte[] Sign(LauncherList next, LauncherList? live, Options options, PublicKey publicKey, string confirm)
    {
        next.CheckFollows(live);

        output.WriteLine();
        output.WriteLine("This is what you sign:");
        next.Print(output);
        if (live != null && live.Minimum != next.Minimum)
            output.WriteLine($"THE MINIMUM VERSION GOES UP from {live.Minimum} to {next.Minimum}. Everybody below it has to update before they can play.");

        output.WriteLine();
        output.Write($"Type \"{confirm}\" to sign, or anything else to stop: ");
        if (input.ReadLine()?.Trim() != confirm)
            throw new ToolException("Nothing was signed.");

        // Only now, so that the key is in memory as briefly as possible.
        byte[] signed;
        using (var key = SignedText.ReadPrivateKey(ReadKeyFile(options.Require("key")), publicKey, "The key file"))
        {
            signed = next.Sign(key);
        }

        // With the launcher's own code.
        LauncherList.Read(signed, publicKey).CheckFollows(live);
        return signed;
    }

    private static string ReadKeyFile(string path)
    {
        try
        {
            return File.ReadAllText(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ToolException($"The key file {path} can't be read. Is the stick plugged in and unlocked?");
        }
    }

    private void RaiseMinimum(LauncherList next, Options options)
    {
        if (options.Get("minimum") is { } minimum)
            next.SetMinimum(minimum);

        next.CheckMinimum(ReadRings(options));
    }

    private LauncherList? ReadLive(Options options, PublicKey publicKey)
    {
        var file = options.Get("live") is { } path ? File.ReadAllBytes(path) : github.Fetch(ConfigConstants.LauncherInfoUrl);
        var first = options.Get("first") == "yes";

        // Without this, a missing file would start over at 1.
        if (file == null != first)
            throw new ToolException("Add --first yes if, and only if, no version was ever signed before.");

        return file == null ? null : LauncherList.Read(file, publicKey);
    }

    private UpdateRings? ReadRings(Options options)
    {
        var file = options.Get("rings") is { } path ? File.ReadAllBytes(path) : github.Fetch(ConfigConstants.LauncherRingsUrl);
        if (file == null)
            return null;

        return UpdateRings.Parse(file) ?? throw new ToolException("The launcher can't read rings.json.");
    }

    private string CheckOrigin(string tag, string folder)
    {
        output.WriteLine("Asking GitHub where the packages come from...");
        var commit = github.ReadCommit(tag);
        foreach (var file in LauncherPackageReader.AllFiles)
        {
            var origin = github.VerifyOrigin(Path.Combine(folder, file), tag);
            if (origin != commit)
                throw new ToolException($"{file} was built from {origin}, but {tag} is {commit}. Somebody moved the tag or exchanged the file.");
        }

        return github.IsOnMaster(commit) ? commit : throw new ToolException($"The commit {commit} of {tag} is not on master.");
    }

    private static void CheckSums(string folder)
    {
        var listed = File.ReadAllLines(Path.Combine(folder, Checksums))
            .Select(line => line.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Where(parts => parts.Length == 2)
            .ToDictionary(parts => parts[1].TrimStart('*'), parts => parts[0]);

        foreach (var file in LauncherPackageReader.AllFiles)
        {
            if (!HashOf(Path.Combine(folder, file)).Equals(listed.GetValueOrDefault(file), StringComparison.OrdinalIgnoreCase))
                throw new ToolException($"{file} doesn't match {Checksums}.");
        }
    }

    private static string HashOf(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private void RefuseBuildServers()
    {
        if (!string.IsNullOrEmpty(env("CI")) || !string.IsNullOrEmpty(env("GITHUB_ACTIONS")))
            throw new ToolException("The launcher is never signed on a build server. Run this on the PC of somebody who keeps the key.");
    }

    private static void WithFolder(Action<string> action)
    {
        var folder = Directory.CreateTempSubdirectory("gantry-release-").FullName;
        try
        {
            action(folder);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
