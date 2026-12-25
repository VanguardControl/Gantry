// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Text.Json;

namespace SS14.Launcher.Updates;

/// <summary>
/// How far a version may go, or how early a player wants new versions.
/// </summary>
public enum UpdateRing
{
    Stopped = 0,
    Staff = 1,
    Volunteers = 2,
    Everyone = 3
}

/// <summary>
/// The file that says how far each version may go: <c>{ "versions": { "0.43.0": "volunteers" } }</c>.
/// </summary>
/// <remarks>
/// It isn't signed, so everything in it may come from an attacker. It only ever narrows down the signed file, and anything unusual
/// makes the whole file count as missing.
/// </remarks>
public sealed class UpdateRings
{
    public const int MaxSize = 16 * 1024;
    private const int MaxVersions = 200;

    private readonly Dictionary<string, UpdateRing> _versions;

    public IReadOnlyDictionary<string, UpdateRing> Versions => _versions;

    private UpdateRings(Dictionary<string, UpdateRing> versions)
    {
        _versions = versions;
    }

    /// <returns>Null if the file isn't exactly as it should be.</returns>
    public static UpdateRings? Parse(ReadOnlyMemory<byte> file)
    {
        if (file.Length > MaxSize)
            return null;

        try
        {
            using var document = JsonDocument.Parse(file, new JsonDocumentOptions { MaxDepth = 2, AllowDuplicateProperties = false });

            if (document.RootElement.ValueKind != JsonValueKind.Object
                || document.RootElement.GetPropertyCount() != 1
                || !document.RootElement.TryGetProperty("versions", out var list)
                || list.ValueKind != JsonValueKind.Object
                || list.GetPropertyCount() > MaxVersions)
            {
                return null;
            }

            var versions = new Dictionary<string, UpdateRing>();
            foreach (var entry in list.EnumerateObject())
            {
                if (!VersionFolder.IsVersion(entry.Name) || entry.Value.ValueKind != JsonValueKind.String)
                    return null;

                UpdateRing? ring = entry.Value.GetString() switch
                {
                    "stopped" => UpdateRing.Stopped,
                    "staff" => UpdateRing.Staff,
                    "volunteers" => UpdateRing.Volunteers,
                    "everyone" => UpdateRing.Everyone,
                    _ => null
                };

                if (ring == null)
                    return null;

                versions.Add(entry.Name, ring.Value);
            }

            return new UpdateRings(versions);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Whether somebody in this ring may get the version.</summary>
    public bool Allows(string version, UpdateRing player)
    {
        return _versions.TryGetValue(version, out var reach) && reach != UpdateRing.Stopped && reach >= player;
    }

    public bool IsStopped(string version) => _versions.TryGetValue(version, out var reach) && reach == UpdateRing.Stopped;
}
