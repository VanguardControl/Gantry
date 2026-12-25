// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using NSec.Cryptography;
using SS14.Launcher.Errors;
using SS14.Launcher.Models.Lupine;

namespace Gantry.ReleaseTool;

/// <summary>
/// The signed list of client builds, described in <see cref="LupineManifest"/>, as something that can be extended.
/// </summary>
public sealed class ClientList
{
    /// <summary>How long a list is valid. Every new one starts from the beginning.</summary>
    public const int ValidDays = 60;

    private const string DownloadUrl = "https://github.com/VanguardControl/Gantry/releases/download";

    public static readonly string[] Platforms = ["win-x64", "linux-x64", "linux-arm64", "osx-x64", "osx-arm64"];

    private readonly JsonObject _content;

    private ClientList(JsonObject content)
    {
        _content = content;
    }

    public long Serial => (long)_content["serial"]!;

    public DateTimeOffset Expires => (DateTimeOffset)_content["expires"]!;

    private JsonObject Builds => _content["builds"]!.AsObject();

    /// <summary>Only for the very first list ever.</summary>
    public static ClientList CreateFirst()
    {
        return new ClientList(new JsonObject { ["serial"] = 1, ["expires"] = NewExpiry(), ["builds"] = new JsonObject() });
    }

    /// <exception cref="ToolException">The launcher would not accept the file.</exception>
    public static ClientList Read(byte[] file, PublicKey key)
    {
        try
        {
            LupineManifest.Parse(file, key);
        }
        catch (LauncherException e)
        {
            throw new ToolException($"{e.Message} ({e.Code}).");
        }

        return new ClientList(JsonNode.Parse((string)JsonNode.Parse(file)!["manifest"]!)!.AsObject());
    }

    /// <summary>A copy with the next serial number and a new expiry date.</summary>
    public ClientList Next()
    {
        var content = _content.DeepClone().AsObject();
        content["serial"] = Serial + 1;
        content["expires"] = NewExpiry();
        return new ClientList(content);
    }

    public void Add(string name, int protocol, string? fixes, string zips, Key key)
    {
        if (!LupineServer.TryGetBase(name, out var baseVersion))
            throw new ToolException($"{name} is not a build name like lupine-299.2.4-1.");

        if (Builds.ContainsKey(name))
            throw new ToolException($"{name} is already published, and a published build is never changed. Raise LupineBuildNumber in Lupine and build again.");

        if (protocol < 1)
            throw new ToolException("The protocol has to be at least 1.");

        var fixList = (fixes ?? "").Split([',', ' '], StringSplitOptions.RemoveEmptyEntries);
        if (fixList.FirstOrDefault(f => !Regex.IsMatch(f, @"\A[0-9]+(\.[0-9]+){2,3}\z")) is { } wrong)
            throw new ToolException($"\"{wrong}\" in the fixes is not an upstream version like 299.2.5.");

        var platforms = new JsonObject();
        foreach (var platform in Platforms)
        {
            var zip = ReadZip(zips, platform);
            platforms[platform] = new JsonObject
            {
                ["url"] = $"{DownloadUrl}/{name}/{ZipName(platform)}",
                ["sha256"] = Convert.ToHexString(SHA256.HashData(zip)),
                ["sig"] = Convert.ToHexString(SignatureAlgorithm.Ed25519.Sign(key, zip))
            };
        }

        Builds[name] = new JsonObject
        {
            ["base"] = baseVersion,
            ["protocol"] = protocol,
            ["fixes"] = new JsonArray(fixList.Select(f => (JsonNode)f).ToArray()),
            ["platforms"] = platforms
        };
    }

    public void Withdraw(string name, string? replacement)
    {
        if (Builds[name] is not JsonObject build)
            throw new ToolException($"{name} is not in the list.");

        if (replacement != null)
        {
            if (replacement == name || Builds[replacement] is not JsonObject other)
                throw new ToolException($"The replacement {replacement} is not another build in the list. Release it first.");

            if ((string?)other["base"] != (string?)build["base"] || (int?)other["protocol"] != (int?)build["protocol"])
                throw new ToolException($"{replacement} has another base or protocol than {name}, so it can't replace it.");

            if ((bool?)other["insecure"] == true)
                throw new ToolException($"{replacement} was withdrawn itself.");
        }

        build["insecure"] = true;
        if (replacement == null)
            build.Remove("redirect");
        else
            build["redirect"] = replacement;
    }

    public byte[] Sign(Key key)
    {
        var text = _content.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        return JsonSerializer.SerializeToUtf8Bytes(new
        {
            sig = Convert.ToHexString(SignatureAlgorithm.Ed25519.Sign(key, Encoding.UTF8.GetBytes(text))),
            manifest = text
        });
    }

    /// <summary>
    /// Checks that this list may replace the live one, and that no published build is missing or was changed.
    /// </summary>
    /// <param name="live">Null if there has never been a list.</param>
    public void CheckFollows(ClientList? live)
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
                $"This is list {Serial}, but the live one is {live.Serial}, so another release came in between. Delete this one and run the workflow again.");
        }

        foreach (var (name, old) in live.Builds)
        {
            if (Builds[name] is not JsonObject now || !JsonNode.DeepEquals(WithoutWithdrawal(old!.AsObject()), WithoutWithdrawal(now)))
                throw new ToolException($"{name} is missing or was changed. A published build must stay as it is.");

            if ((bool?)old["insecure"] == true && (bool?)now["insecure"] != true)
                throw new ToolException($"{name} was withdrawn and can't come back. Release a new build.");
        }
    }

    /// <summary>
    /// Checks that the launcher would use this build and accept each of its zips.
    /// </summary>
    public void CheckZips(string name, string zips, PublicKey key)
    {
        if (WhatPlayersGet(name) != name)
            throw new ToolException($"The launcher would not use {name}.");

        foreach (var platform in Platforms)
        {
            var zip = ReadZip(zips, platform);
            var entry = Builds[name]!["platforms"]![platform];
            if (!LupineKey.Verify(key, zip, (string?)entry?["sig"])
                || (string?)entry!["sha256"] != Convert.ToHexString(SHA256.HashData(zip)))
            {
                throw new ToolException($"{ZipName(platform)} doesn't match its signature in the list.");
            }
        }
    }

    /// <summary>
    /// Asks the launcher's code what it starts on a server that names this build. Null means the official client.
    /// </summary>
    public string? WhatPlayersGet(string name)
    {
        var info = Builds[name] ?? throw new ToolException($"{name} is not in the list.");
        var protocol = (int)info["protocol"]!;
        var server = new LupineServer(name, (string)info["base"]!, protocol, protocol);

        return LupineManifest.FromSignedText(_content.ToJsonString()).Find(server)?.Name;
    }

    public void Print(TextWriter output)
    {
        output.WriteLine($"List {Serial}, valid until {Expires:yyyy-MM-dd}");
        foreach (var (name, build) in Builds)
        {
            var fixes = build!["fixes"] is JsonArray { Count: > 0 } list ? $", with the fixes of {string.Join(", ", list)}" : "";
            var state = (bool?)build["insecure"] == true ? $", WITHDRAWN, players get {WhatPlayersGet(name) ?? "the official client"}" : "";
            output.WriteLine($"  {name}, protocol {build["protocol"]}{fixes}{state}");
        }
    }

    private static JsonObject WithoutWithdrawal(JsonObject build)
    {
        var copy = build.DeepClone().AsObject();
        copy.Remove("insecure");
        copy.Remove("redirect");
        return copy;
    }

    private static string ZipName(string platform) => $"Robust.Client_{platform}.zip";

    private static byte[] ReadZip(string folder, string platform)
    {
        var path = Path.Combine(folder, ZipName(platform));
        return File.Exists(path) ? File.ReadAllBytes(path) : throw new ToolException($"{path} is missing.");
    }

    private static string NewExpiry()
    {
        return DateTimeOffset.UtcNow.AddDays(ValidDays).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
    }
}
