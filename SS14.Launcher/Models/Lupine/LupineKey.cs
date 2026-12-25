// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.IO;
using NSec.Cryptography;
using Serilog;
using SS14.Launcher.Errors;

namespace SS14.Launcher.Models.Lupine;

/// <summary>
/// The public key for our own engine builds and their manifest. Official builds are checked with the official key.
/// </summary>
public static class LupineKey
{
    /// <summary>
    /// The key file the loader has to check an installed engine with.
    /// </summary>
    /// <remarks>
    /// Names of our form are only ever installed from our manifest, and the official ones never have that form,
    /// so the name says where the file came from.
    /// </remarks>
    public static string PathFor(string installedEngineVersion)
    {
        return LupineServer.TryGetBase(installedEngineVersion, out _)
            ? LauncherPaths.PathLupinePublicKey
            : LauncherPaths.PathPublicKey;
    }

    /// <summary>
    /// Reads the key, or returns null if the file is missing or still the placeholder. Then none of our builds can be used.
    /// </summary>
    public static PublicKey? Load(string path)
    {
        try
        {
            if (PublicKey.TryImport(SignatureAlgorithm.Ed25519, File.ReadAllBytes(path), KeyBlobFormat.PkixPublicKeyText, out var key))
                return key;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException)
        {
            Log.Warning(e, "Unable to read the Lupine public key");
        }

        Log.Information("There is no Lupine public key, so Lupine client builds are unavailable ({ErrorCode})", ErrorCodes.LupNoKey);
        return null;
    }

    public static bool Verify(PublicKey key, ReadOnlySpan<byte> data, string? signature)
    {
        try
        {
            return signature != null && SignatureAlgorithm.Ed25519.Verify(key, data, Convert.FromHexString(signature));
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
