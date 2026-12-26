// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using NSec.Cryptography;
using SS14.Launcher.Errors;
using SS14.Launcher.Models.Lupine;

namespace SS14.Launcher.Updates;

/// <summary>
/// The signed file with the versions of the launcher.
/// </summary>
/// <remarks>
/// <para>The file is <c>{ "sig": "hex", "manifest": "text" }</c>, like the client list, but signed with the launcher key.</para>
/// <para>The text is <c>{ "for": "gantry-launcher", "serial": 7, "expires": "...", "minimum": "0.42.0", "versions": { "0.43.0":
/// { "packages": { "win-x64": { "url", "size", "sha256", "unpacked" } } } } }</c>. <c>unpacked</c> is the size of all files in it.</para>
/// </remarks>
public sealed class LauncherInfo
{
    /// <summary>Tells this file from everything else that is ever signed.</summary>
    public const string Purpose = "gantry-launcher";

    private const long MaxPackageSize = 500L * 1024 * 1024;
    private const long MaxUnpackedSize = 1536L * 1024 * 1024;

    public long Serial { get; }
    public DateTimeOffset Expires { get; }

    /// <summary>Versions below this one may not join servers.</summary>
    public string Minimum { get; }

    public IReadOnlyDictionary<string, LauncherRelease> Versions { get; }

    private LauncherInfo(long serial, DateTimeOffset expires, string minimum, IReadOnlyDictionary<string, LauncherRelease> versions)
    {
        Serial = serial;
        Expires = expires;
        Minimum = minimum;
        Versions = versions;
    }

    /// <exception cref="LauncherException">The signature is wrong, or the signed text can't be used.</exception>
    public static LauncherInfo Parse(ReadOnlySpan<byte> file, PublicKey key)
    {
        SignedFile? signed;
        try
        {
            signed = JsonSerializer.Deserialize<SignedFile>(file, Helpers.JsonWebOptions);
        }
        catch (JsonException e)
        {
            throw new LauncherException("The launcher information is not valid JSON", ErrorCodes.UpgInfoInvalid, e);
        }

        if (signed?.Manifest == null || !LupineKey.Verify(key, Encoding.UTF8.GetBytes(signed.Manifest), signed.Sig))
            throw new LauncherException("The launcher information has a wrong signature", ErrorCodes.UpgInfoSignature);

        return FromSignedText(signed.Manifest);
    }

    /// <summary>
    /// Reads the text whose signature was already checked. The launcher itself only ever calls <see cref="Parse"/>.
    /// </summary>
    public static LauncherInfo FromSignedText(string text)
    {
        Content? content;
        try
        {
            content = JsonSerializer.Deserialize<Content>(text, Helpers.JsonWebOptions);
        }
        catch (JsonException e)
        {
            throw new LauncherException("The signed launcher information could not be read", ErrorCodes.UpgInfoInvalid, e);
        }

        if (content is not { Purpose: Purpose, Serial: >= 1, Expires: { } expires, Versions: { } versions }
            || !VersionFolder.IsVersion(content.Minimum)
            || !versions.All(v => VersionFolder.IsVersion(v.Key) && IsUsable(v.Value)))
        {
            throw new LauncherException("The signed launcher information is incomplete", ErrorCodes.UpgInfoInvalid);
        }

        return new LauncherInfo(content.Serial, expires, content.Minimum!, versions);
    }

    private static bool IsUsable(LauncherRelease? release)
    {
        return release?.Packages != null && release.Packages.Values.All(p =>
            p is { Size: > 0 and <= MaxPackageSize, Unpacked: > 0 and <= MaxUnpackedSize, Sha256.Length: 64 }
            && p.Sha256.All(char.IsAsciiHexDigit)
            && Uri.TryCreate(p.Url, UriKind.Absolute, out var url)
            && IsAllowed(url));
    }

    private static bool IsAllowed(Uri url)
    {
#if GANTRY_UPDATE_TEST
        if (url.ToString().StartsWith(ConfigConstants.ReleaseDownloads + "/", StringComparison.Ordinal))
            return true;
#endif
        return url.Scheme == Uri.UriSchemeHttps;
    }

    private sealed record SignedFile(string? Manifest, string? Sig);

    private sealed record Content(
        [property: JsonPropertyName("for")] string? Purpose,
        long Serial,
        DateTimeOffset? Expires,
        string? Minimum,
        Dictionary<string, LauncherRelease>? Versions);
}

/// <param name="Packages">By platform, see <see cref="LauncherPlatform"/>.</param>
public sealed record LauncherRelease(Dictionary<string, LauncherPackage>? Packages);

/// <param name="Size">The size of the zip in bytes.</param>
/// <param name="Unpacked">The size of all files in it together.</param>
public sealed record LauncherPackage(string? Url, long Size, long Unpacked, string? Sha256);
