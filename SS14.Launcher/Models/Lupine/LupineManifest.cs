// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using NSec.Cryptography;
using SS14.Launcher.Errors;

namespace SS14.Launcher.Models.Lupine;

/// <summary>
/// The list of our own client builds.
/// </summary>
/// <remarks>
/// <para>The file is <c>{ "sig": "hex", "manifest": "text" }</c>. The signature covers the UTF-8 bytes of the text.</para>
/// <para>The text is JSON again:
/// <c>{ "serial": 7, "expires": "2027-02-23T00:00:00Z", "builds": { "lupine-299.2.4-1": { ... } } }</c>.
/// Every published file has a higher serial number than the one before. A build has the layout of the official manifest
/// (<c>insecure</c>, <c>redirect</c>, <c>platforms</c>) and three more fields: <c>base</c>, <c>protocol</c> and <c>fixes</c>.</para>
/// <para>After <c>expires</c> nothing new is installed from the list. Otherwise somebody who controls the address could show
/// an old list forever and hide that a build was withdrawn.</para>
/// </remarks>
public sealed class LupineManifest
{
    private readonly Dictionary<string, LupineBuildInfo> _builds;

    public long Serial { get; }

    public DateTimeOffset Expires { get; }

    private LupineManifest(long serial, DateTimeOffset expires, Dictionary<string, LupineBuildInfo> builds)
    {
        Serial = serial;
        Expires = expires;
        _builds = builds;
    }

    /// <exception cref="LauncherException">The signature is wrong, or the signed text can't be used.</exception>
    public static LupineManifest Parse(ReadOnlySpan<byte> file, PublicKey key)
    {
        SignedFile? signed;
        try
        {
            signed = JsonSerializer.Deserialize<SignedFile>(file, Helpers.JsonWebOptions);
        }
        catch (JsonException e)
        {
            throw new LauncherException("The Lupine manifest is not valid JSON", ErrorCodes.LupManifestInvalid, e);
        }

        if (signed?.Manifest == null || !LupineKey.Verify(key, Encoding.UTF8.GetBytes(signed.Manifest), signed.Sig))
            throw new LauncherException("The Lupine manifest has a wrong signature", ErrorCodes.LupManifestSignature);

        return FromSignedText(signed.Manifest);
    }

    /// <summary>
    /// Reads the text whose signature was already checked. The launcher itself only ever calls <see cref="Parse"/>.
    /// </summary>
    public static LupineManifest FromSignedText(string text)
    {
        Content? content;
        try
        {
            content = JsonSerializer.Deserialize<Content>(text, Helpers.JsonWebOptions);
        }
        catch (JsonException e)
        {
            throw new LauncherException("The signed Lupine manifest could not be read", ErrorCodes.LupManifestInvalid, e);
        }

        if (content?.Builds == null || content.Serial < 1 || content.Expires is not { } expires)
            throw new LauncherException("The signed Lupine manifest is incomplete", ErrorCodes.LupManifestInvalid);

        return new LupineManifest(content.Serial, expires, content.Builds);
    }

    public bool Lists(string build) => _builds.ContainsKey(build);

    /// <summary>
    /// The build to use for a server: the one it names, or the one that replaced it.
    /// Null if it is missing, withdrawn without a replacement, or doesn't fit the server.
    /// </summary>
    public LupineBuild? Find(LupineServer server)
    {
        var name = server.Build;
        var seen = new HashSet<string>();
        int? protocol = null;

        while (seen.Add(name))
        {
            if (!_builds.TryGetValue(name, out var info) || info?.Platforms == null)
                return null;

            if (!LupineServer.TryGetBase(name, out var baseVersion) || info.Base != baseVersion || info.Base != server.Base)
                return null;

            if (info.Protocol < server.MinProtocol || info.Protocol > server.Protocol)
                return null;

            // A replacement has to speak exactly what the build it replaces spoke.
            protocol ??= info.Protocol;
            if (info.Protocol != protocol)
                return null;

            if (info.Redirect == null)
                return info.Insecure ? null : new LupineBuild(name, info);

            name = info.Redirect;
        }

        return null;
    }

    private sealed record SignedFile(string? Manifest, string? Sig);

    private sealed record Content(long Serial, DateTimeOffset? Expires, Dictionary<string, LupineBuildInfo>? Builds);
}

/// <param name="Base">The upstream version the build is made from.</param>
/// <param name="Protocol">The Lupine protocol the client speaks.</param>
/// <param name="Fixes">Later upstream versions whose security fixes are in this build too.</param>
/// <param name="Insecure">The build was withdrawn.</param>
/// <param name="Redirect">The build to use instead.</param>
public sealed record LupineBuildInfo(
    string? Base,
    int Protocol,
    string[]? Fixes,
    bool Insecure,
    string? Redirect,
    Dictionary<string, LupineBuildFile>? Platforms);

public sealed record LupineBuildFile(string Url, string Sha256, string Sig);

public sealed record LupineBuild(string Name, LupineBuildInfo Info)
{
    /// <summary>
    /// Whether the build has every security fix that upstream marked for its base.
    /// </summary>
    public bool IsPatched(UpstreamVersion? upstream)
    {
        // Without upstream's word on the version we can't know.
        if (upstream == null)
            return false;

        return !upstream.Insecure
               || (upstream.FixedIn != null && Info.Fixes?.Contains(upstream.FixedIn) == true);
    }
}

/// <summary>
/// What the official manifest says about an engine version.
/// </summary>
/// <param name="FixedIn">The version that replaces it, or null if there is none.</param>
public sealed record UpstreamVersion(bool Insecure, string? FixedIn);
