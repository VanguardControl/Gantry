using System;
using System.Runtime.InteropServices;
using JetBrains.Annotations;
using SS14.Launcher.Utility;

namespace SS14.Launcher.Models.Data;

/// <summary>
/// Contains definitions for all launcher configuration values.
/// </summary>
/// <remarks>
/// The fields of this class are automatically searched for all CVar definitions.
/// </remarks>
/// <see cref="DataManager"/>
[UsedImplicitly]
public static class CVars
{
    /// <summary>
    /// Default to using compatibility options for rendering etc,
    /// that are less likely to immediately crash on buggy drivers.
    /// </summary>
    public static readonly CVarDef<bool> CompatMode = CVarDef.Create("CompatMode", false);

    /// <summary>
    /// Comma-separated names of the launcher warnings that the user already acknowledged and shouldn't be shown again.
    /// </summary>
    public static readonly CVarDef<string> DismissedWarnings = CVarDef.Create("DismissedWarnings", "");

    /// <summary>
    /// Whether to download updates for favorite servers in the background, so they're ready when joining.
    /// </summary>
    public static readonly CVarDef<bool> PrefetchFavoriteServers = CVarDef.Create("PrefetchFavoriteServers", false);

    /// <summary>
    /// Disable checking engine build signatures when launching game.
    /// Only enable if you know what you're doing.
    /// </summary>
    /// <remarks>
    /// This is ignored on release builds, for security reasons.
    /// </remarks>
    public static readonly CVarDef<bool> DisableSigning = CVarDef.Create("DisableSigning", false);

    /// <summary>
    /// Enable local overriding of engine versions.
    /// </summary>
    /// <remarks>
    /// If enabled and on a development build,
    /// the launcher will pull all engine versions and modules from <see cref="EngineOverridePath"/>.
    /// This can be set to <c>RobustToolbox/release/</c> to instantly pull in packaged engine builds.
    /// </remarks>
    public static readonly CVarDef<bool> EngineOverrideEnabled = CVarDef.Create("EngineOverrideEnabled", false);

    /// <summary>
    /// Path to load engines from when using <see cref="EngineOverrideEnabled"/>.
    /// </summary>
    public static readonly CVarDef<string> EngineOverridePath = CVarDef.Create("EngineOverridePath", "");

    /// <summary>
    /// Verbose logging of launcher logs.
    /// </summary>
    public static readonly CVarDef<bool> LogLauncherVerbose = CVarDef.Create("LogLauncherVerbose", false);

    /// <summary>
    /// Enable multi-account support on release builds.
    /// </summary>
    public static readonly CVarDef<bool> MultiAccounts = CVarDef.Create("MultiAccounts", false);

    /// <summary>
    /// Currently selected login in the drop down.
    /// </summary>
    public static readonly CVarDef<string> SelectedLogin = CVarDef.Create("SelectedLogin", "");

    public static readonly CVarDef<string> Fingerprint = CVarDef.Create("Fingerprint", "");

    /// <summary>
    /// Maximum amount of TOTAL versions to keep in the content database.
    /// </summary>
    public static readonly CVarDef<int> MaxVersionsToKeep = CVarDef.Create("MaxVersionsToKeep", 15);

    /// <summary>
    /// Maximum amount of versions to keep of a specific fork ID.
    /// </summary>
    public static readonly CVarDef<int> MaxForkVersionsToKeep = CVarDef.Create("MaxForkVersionsToKeep", 3);

     /// <summary>
    /// If a download gets interrupted, keep the files for a week.
    /// </summary>
    public static readonly CVarDef<int> InterruptibleDownloadKeepHours = CVarDef.Create("InterruptibleDownloadKeepHours", 7 * 24);

    /// <summary>
    /// Whether to display override assets (trans rights).
    /// </summary>
    public static readonly CVarDef<bool> OverrideAssets = CVarDef.Create("OverrideAssets", true);

    /// <summary>
    /// Stores the minimum player count value used by the "minimum player count" filter.
    /// </summary>
    /// <seealso cref="ServerFilter.PlayerCountMin"/>
    public static readonly CVarDef<int> FilterPlayerCountMinValue = CVarDef.Create("FilterPlayerCountMinValue", 0);

    /// <summary>
    /// Stores the maximum player count value used by the "maximum player count" filter.
    /// </summary>
    /// <seealso cref="ServerFilter.PlayerCountMax"/>
    public static readonly CVarDef<int> FilterPlayerCountMaxValue = CVarDef.Create("FilterPlayerCountMaxValue", 0);

    /// <summary>
    /// Stores whether the user has seen the Wine warning.
    /// </summary>
    public static readonly CVarDef<bool> WineWarningShown = CVarDef.Create("WineWarningShown", false);

    /// <summary>
    /// Language the user selected. Null means it should be automatically selected based on system language.
    /// </summary>
    public static readonly CVarDef<string?> Language = CVarDef.Create<string?>("Language", null);

    /// <summary>
    /// Whether the player wants new versions of the launcher before everybody else.
    /// </summary>
    public static readonly CVarDef<bool> NewVersionsEarly = CVarDef.Create("NewVersionsEarly", false);

    /// <summary>
    /// Whether to show a message on the desktop when a new shift begins on the server on Home.
    /// </summary>
    public static readonly CVarDef<bool> AlertNewShift = CVarDef.Create("AlertNewShift", false);

    /// <summary>
    /// The same for when that server answers again.
    /// </summary>
    public static readonly CVarDef<bool> AlertServerBack = CVarDef.Create("AlertServerBack", false);

    /// <summary>
    /// The same for a new version of the launcher.
    /// </summary>
    public static readonly CVarDef<bool> AlertUpdate = CVarDef.Create("AlertUpdate", false);

    /// <summary>
    /// Whether to join the same server again after the game crashed, once a countdown is over.
    /// </summary>
    public static readonly CVarDef<bool> RejoinAfterCrash = CVarDef.Create("RejoinAfterCrash", true);

    /// <summary>
    /// Whether the settings file was written anew since logins are encrypted. No setting for the player.
    /// </summary>
    public static readonly CVarDef<bool> OldLoginsErased = CVarDef.Create("OldLoginsErased", false);

    /// <summary>
    /// The most that downloads of the game may take, in megabytes per second. 0 for no limit.
    /// </summary>
    public static readonly CVarDef<int> DownloadLimit = CVarDef.Create("DownloadLimit", 0);

    /// <summary>
    /// Whether the game cleans up its memory with several processor cores, see <see cref="GameMemory"/>.
    /// </summary>
    public static readonly CVarDef<bool> FasterStart = CVarDef.Create("FasterStart", true);

    /// <summary>
    /// Whether the game turns loud sounds down, see <see cref="GameSettings"/>.
    /// </summary>
    public static readonly CVarDef<bool> NightMode = CVarDef.Create("NightMode", false);

    /// <summary>
    /// Whether the game draws fewer frames while another window is in front.
    /// </summary>
    public static readonly CVarDef<bool> SaveInBackground = CVarDef.Create("SaveInBackground", false);

    /// <summary>
    /// Turns off the launcher's animations, even if the system doesn't ask for it.
    /// </summary>
    public static readonly CVarDef<bool> ReducedMotion = CVarDef.Create("ReducedMotion", false);

    /// <summary>
    /// The CPU architecture this launcher was last run with.
    /// </summary>
    /// <remarks>
    /// Used to delete engine builds of other architectures on startup.
    /// Defaults to x64 so that people upgrading to a proper ARM64 launcher on e.g. Apple Silicon
    /// properly get their existing installations cleared.
    /// </remarks>
    public static readonly CVarDef<int> CurrentArchitecture = CVarDef.Create("CurrentArchitecture", (int) Architecture.X64);
}

/// <summary>
/// Base definition of a CVar.
/// </summary>
/// <seealso cref="DataManager"/>
/// <seealso cref="CVars"/>
public abstract class CVarDef
{
    public string Name { get; }
    public object? DefaultValue { get; }
    public Type ValueType { get; }

    private protected CVarDef(string name, object? defaultValue, Type type)
    {
        Name = name;
        DefaultValue = defaultValue;
        ValueType = type;
    }

    public static CVarDef<T> Create<T>(
        string name,
        T defaultValue)
    {
        return new CVarDef<T>(name, defaultValue);
    }
}

/// <summary>
/// Generic specialized definition of CVar definition.
/// </summary>
/// <typeparam name="T">The type of value stored in this CVar.</typeparam>
public sealed class CVarDef<T> : CVarDef
{
    public new T DefaultValue { get; }

    internal CVarDef(string name, T defaultValue) : base(name, defaultValue, typeof(T))
    {
        DefaultValue = defaultValue;
    }
}
