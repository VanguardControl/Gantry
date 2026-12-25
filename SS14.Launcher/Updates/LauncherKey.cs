// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.IO;
using NSec.Cryptography;
using Serilog;

namespace SS14.Launcher.Updates;

/// <summary>
/// The public key for updates of the launcher itself. It is not the key for client builds.
/// </summary>
public static class LauncherKey
{
    /// <summary>
    /// Reads the key, or returns null if the file is missing or still the placeholder. Then the launcher never updates itself.
    /// </summary>
    /// <param name="path">The file with the launcher key.</param>
    /// <param name="clientKeyPath">The file with the key for client builds, which must be another one.</param>
    public static PublicKey? Load(string path, string clientKeyPath)
    {
        if (Read(path) is not { } key)
        {
            Log.Information("There is no public launcher key, so Gantry doesn't update itself");
            return null;
        }

        if (Read(clientKeyPath) is { } clientKey && clientKey.Equals(key))
        {
            Log.Error("The keys for the launcher and for client builds are the same. Gantry doesn't update itself");
            return null;
        }

        return key;
    }

    private static PublicKey? Read(string path)
    {
        try
        {
            return PublicKey.TryImport(SignatureAlgorithm.Ed25519, File.ReadAllBytes(path), KeyBlobFormat.PkixPublicKeyText, out var key)
                ? key
                : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException)
        {
            return null;
        }
    }
}
