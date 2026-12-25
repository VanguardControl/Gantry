// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using NSec.Cryptography;
using SS14.Launcher.Errors;
using SS14.Launcher.Updates;

namespace Gantry.ReleaseTool;

/// <summary>
/// The signed launcher information, described in <see cref="LauncherInfo"/>, as something that can be extended.
/// </summary>
public sealed class LauncherList
{
    /// <summary>Longer than for the client list, because it takes a person with one of the two sticks to renew it.</summary>
    public const int ValidDays = 120;

    // Enough to go back in the list, and the file stays small.
    private const int KeptVersions = 5;

    private readonly JsonObject _content;

    private LauncherList(JsonObject content)
    {
        _content = content;
    }

    public long Serial => (long)_content["serial"]!;
    public string Minimum => (string)_content["minimum"]!;
    private JsonObject Versions => _content["versions"]!.AsObject();

    /// <summary>What the launcher makes of it.</summary>
    public LauncherInfo Info => LauncherInfo.FromSignedText(_content.ToJsonString());

    /// <summary>Only for the very first list ever.</summary>
    public static LauncherList CreateFirst()
    {
        return new LauncherList(new JsonObject
        {
            ["for"] = LauncherInfo.Purpose,
            ["serial"] = 1L,
            ["expires"] = NewExpiry(),
            ["minimum"] = MinimumRule.None,
            ["versions"] = new JsonObject()
        });
    }

    /// <exception cref="ToolException">The launcher would not accept the file.</exception>
    public static LauncherList Read(byte[] file, PublicKey key)
    {
        try
        {
            LauncherInfo.Parse(file, key);
        }
        catch (LauncherException e)
        {
            throw new ToolException($"{e.Message} ({e.Code}).");
        }

        return new LauncherList(JsonNode.Parse((string)JsonNode.Parse(file)!["manifest"]!)!.AsObject());
    }

    /// <summary>A copy with the next serial number and a new expiry date.</summary>
    public LauncherList Next()
    {
        var content = _content.DeepClone().AsObject();
        content["serial"] = Serial + 1;
        content["expires"] = NewExpiry();
        return new LauncherList(content);
    }

    public void Add(string version, IEnumerable<(string Platform, LauncherPackage Package)> packages)
    {
        var highest = Info.Versions.Keys.MaxBy(Version.Parse);
        if (highest != null && !VersionFolder.IsNewer(version, highest))
            throw new ToolException($"{version} is not higher than {highest}, which is already published. Players only ever move up.");

        var entries = new JsonObject();
        foreach (var (platform, package) in packages)
        {
            entries[platform] = new JsonObject
            {
                ["url"] = package.Url,
                ["size"] = package.Size,
                ["unpacked"] = package.Unpacked,
                ["sha256"] = package.Sha256
            };
        }

        Versions[version] = new JsonObject { ["packages"] = entries };

        foreach (var old in Info.Versions.Keys.OrderByDescending(Version.Parse).Skip(KeptVersions).ToList())
        {
            Versions.Remove(old);
        }
    }

    public void SetMinimum(string minimum)
    {
        if (!VersionFolder.IsVersion(minimum))
            throw new ToolException($"{minimum} is not a version like 0.42.0.");

        if (VersionFolder.IsNewer(Minimum, minimum))
            throw new ToolException($"The minimum is already {Minimum} and never goes down.");

        _content["minimum"] = minimum;
    }

    public byte[] Sign(Key key) => SignedText.Sign(_content.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), key);

    /// <summary>
    /// Checks that this list may replace the live one, and that no published version was changed.
    /// </summary>
    /// <param name="live">Null if there has never been a list.</param>
    public void CheckFollows(LauncherList? live)
    {
        if (live == null)
        {
            if (Serial != 1)
                throw new ToolException($"This is list {Serial}, but no live list was found. Only list 1 can be the first.");
            return;
        }

        if (Serial != live.Serial + 1)
        {
            throw new ToolException(
                $"This is list {Serial}, but the live one is {live.Serial}, so another release came in between. Delete this one and sign again.");
        }

        if (VersionFolder.IsNewer(live.Minimum, Minimum))
            throw new ToolException($"The minimum would go down from {live.Minimum} to {Minimum}.");

        var lowest = Info.Versions.Keys.MinBy(Version.Parse);
        foreach (var (version, old) in live.Versions)
        {
            var dropped = !Versions.ContainsKey(version) && VersionFolder.IsNewer(lowest, version);
            if (!dropped && !JsonNode.DeepEquals(old, Versions[version]))
                throw new ToolException($"{version} is missing or was changed. A published version must stay as it is.");
        }
    }

    public void CheckMinimum(UpdateRings? rings)
    {
        if (MinimumRule.FindProblem(Info, rings) is { } problem)
            throw new ToolException(problem);
    }

    public void Print(TextWriter output)
    {
        var info = Info;
        output.WriteLine($"List {info.Serial}, valid until {info.Expires:yyyy-MM-dd}, minimum version {info.Minimum}");
        foreach (var (version, release) in info.Versions)
        {
            output.WriteLine($"  {version}");
            foreach (var (platform, package) in release.Packages!)
            {
                output.WriteLine($"    {platform}: {package.Size:N0} bytes, SHA-256 {package.Sha256}");
            }
        }
    }

    private static string NewExpiry()
    {
        return DateTimeOffset.UtcNow.AddDays(ValidDays).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
    }
}
