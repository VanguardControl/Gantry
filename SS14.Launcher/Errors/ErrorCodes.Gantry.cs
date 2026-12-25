// SPDX-License-Identifier: AGPL-3.0-or-later

namespace SS14.Launcher.Errors;

public static partial class ErrorCodes
{
    // An area of our own, so upstream can add codes to theirs without a clash.
    private const string Lup = "LUP"; // Lupine servers and client builds

    /// <summary>The server doesn't run Lupine, or says so in a way that can't be right.</summary>
    public static readonly ErrorCode LupNotLupine = new(Lup, 1);

    /// <summary>There is no public key for Lupine builds in this launcher.</summary>
    public static readonly ErrorCode LupNoKey = new(Lup, 2);

    /// <summary>The Lupine build manifest has a wrong signature.</summary>
    public static readonly ErrorCode LupManifestSignature = new(Lup, 3);

    /// <summary>The Lupine build manifest can't be read.</summary>
    public static readonly ErrorCode LupManifestInvalid = new(Lup, 4);

    /// <summary>The Lupine build manifest is older than one we already had.</summary>
    public static readonly ErrorCode LupManifestOld = new(Lup, 5);

    /// <summary>A Lupine client build has a wrong signature.</summary>
    public static readonly ErrorCode LupBuildSignature = new(Lup, 6);

    /// <summary>The official client was started because the Lupine build can't be used.</summary>
    public static readonly ErrorCode LupOfficialFallback = new(Lup, 7);

    /// <summary>The Lupine build manifest is past its expiry date.</summary>
    public static readonly ErrorCode LupManifestExpired = new(Lup, 8);

    private const string Upg = "UPG"; // Gantry updating itself

    /// <summary>A new version of the launcher didn't start, so the one before it was started.</summary>
    public static readonly ErrorCode UpgDidNotStart = new(Upg, 1);
}
