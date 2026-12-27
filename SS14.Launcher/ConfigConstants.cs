using Serilog;
using System;
using SS14.Launcher.Utility;

namespace SS14.Launcher;

public static class ConfigConstants
{
    // The one switch for update information. While it is off nothing is requested and no player is told to update.
    // Turn it on only once LauncherDataBaseUrl is Gantry's own feed and its signature is checked.
    public static readonly bool DoVersionCheck = false;

    // Refresh login tokens if they're within <this much> of expiry.
    public static readonly TimeSpan TokenRefreshThreshold = TimeSpan.FromDays(15);

    // If the user leaves the launcher running for absolute ages, this is how often we'll update their login tokens.
    public static readonly TimeSpan TokenRefreshInterval = TimeSpan.FromDays(7);

    // The amount of time before a server is considered timed out for status checks.
    public static readonly TimeSpan ServerStatusTimeout = TimeSpan.FromSeconds(5);

    // Check the command queue this often.
    public static readonly TimeSpan CommandQueueCheckInterval = TimeSpan.FromSeconds(1);

    public const string LauncherCommandsNamedPipeName = "Gantry.CommandPipe";
    // Amount of time to wait before the launcher decides to ignore named pipes entirely to keep the rest of the launcher functional.
    public const int LauncherCommandsNamedPipeTimeout = 150;
    // How long a new launcher waits for the primary launcher to answer its version announcement.
    public const int LauncherCommandsVersionReplyTimeout = 500;
    // How long a new launcher waits for an older primary launcher to close after it agreed to make way.
    public const int LauncherCommandsTakeOverTimeout = 10000;
    // Amount of time to wait to let a redialling client properly die
    public const int LauncherCommandsRedialWaitTimeout = 1000;

    public static readonly UrlFallbackSetStats InfraRoute = new(2);
    public static readonly UrlFallbackSetStats CdnRoute = new(2);

    public static readonly UrlFallbackSet AuthUrl = new(["https://auth.spacestation14.com/", "https://auth.fallback.spacestation14.com/"], InfraRoute);
    public static readonly UrlFallbackSet[] DefaultHubUrls = [new(["https://hub.spacestation14.com/", "https://hub.fallback.spacestation14.com/"], InfraRoute)];
    // We never talk to the account site ourselves, it just follows wherever auth and hub ended up.
    // If we only get through via the fallback, the browser probably won't do any better on the primary.
    private static readonly UrlFallbackSet AccountBaseUrl = new([
        "https://account.spacestation14.com/Identity/Account/",
        "https://account.fallback.spacestation14.com/Identity/Account/"
    ], InfraRoute);
    public static readonly UrlFallbackSet AccountManagementUrl = AccountBaseUrl + "Manage";
    public static readonly UrlFallbackSet AccountRegisterUrl = AccountBaseUrl + "Register";
    public static readonly UrlFallbackSet AccountResendConfirmationUrl = AccountBaseUrl + "ResendEmailConfirmation";
    public static readonly UrlFallbackSet AccountForgotPasswordUrl = AccountBaseUrl + "ForgotPassword";

    // PLACEHOLDERS: Gantry's own addresses aren't decided. Replace all of these before the first release.
    // The .invalid domain is reserved and never resolves, so none of them can lead to somebody else's site.
    private const string PlaceholderBaseUrl = "https://gantry.invalid/";
    public const string WebsiteUrl = PlaceholderBaseUrl + "website";
    public const string DiscordUrl = PlaceholderBaseUrl + "discord";
    public const string NewsFeedUrl = PlaceholderBaseUrl + "news.xml";
    // The server on Home, which the Play button joins.
#if GANTRY_UPDATE_TEST
    // checks/game_run.py has one there.
    public const string HomeServerAddress = "ss14://127.0.0.1:47813";
#else
    public const string HomeServerAddress = "ss14s://gantry.invalid";
#endif
    private const string LauncherDataUrl = PlaceholderBaseUrl + "launcher-data/";
    // End of placeholders.

    // The latest release is always the launcher: client builds are pre-releases.
    public const string DownloadUrl = "https://github.com/VanguardControl/Gantry/releases/latest";

    /// <summary>The page of one version, also if it isn't the latest.</summary>
    public static string VersionUrl(string version) => $"https://github.com/VanguardControl/Gantry/releases/tag/v{version}";

    // Where versions of the launcher come from.
#if GANTRY_UPDATE_TEST
    // A build that only checks/update_run.py and checks/game_run.py use. It accepts this one address and still checks every signature.
    public const string ReleaseDownloads = "http://127.0.0.1:47812/releases/download";
#else
    public const string ReleaseDownloads = "https://github.com/VanguardControl/Gantry/releases/download";
#endif

    // The service of SERVICE.md. There is none yet, and without an address nothing is asked or sent.
    public const string ServiceUrl = PlaceholderBaseUrl + "service/";

    // Versions of the launcher itself, see UPDATES.md. The first file is signed with the launcher key, the second isn't signed.
    public const string LauncherInfoUrl = ReleaseDownloads + "/launcher-info/launcher.json";
    public const string LauncherRingsUrl = ReleaseDownloads + "/launcher-info/rings.json";

    public const string TranslateUrl = "https://docs.spacestation14.com/en/general-development/contributing-translations.html";
    public static bool IsAuthOverride;

    private static readonly UrlFallbackSet RobustBuildsBaseUrl = new([
        "https://robust-builds.cdn.spacestation14.com/",
        "https://robust-builds.fallback.cdn.spacestation14.com/"
    ], CdnRoute);

    // Never Space Wizards' launcher-data: that describes the official launcher's versions and branding.
    private static readonly UrlFallbackSet LauncherDataBaseUrl = new([LauncherDataUrl]);

    public static readonly UrlFallbackSet RobustBuildsManifest = RobustBuildsBaseUrl + "manifest.json";
    public static readonly UrlFallbackSet RobustModulesManifest = RobustBuildsBaseUrl + "modules.json";

    // Our own client builds, see LupineManifest. One release with a fixed tag holds the current list, and nothing else.
    // Not "releases/latest": that is for the launcher, which players download from the same repository.
    public static readonly UrlFallbackSet LupineBuildsManifest = new([
        ReleaseDownloads + "/client-list/manifest.json"
    ]);

    // How long to keep cached copies of Robust manifests.
    // TODO: Take this from Cache-Control header responses instead.
    public static readonly TimeSpan RobustManifestCacheTime = TimeSpan.FromMinutes(15);

    public static readonly UrlFallbackSet UrlLauncherInfo = LauncherDataBaseUrl + "info.json";
    public static readonly UrlFallbackSet UrlAssetsBase = LauncherDataBaseUrl + "assets/";

    public const string FallbackUsername = "JoeGenero";

    static ConfigConstants()
    {
        var envVarAuthUrl = Environment.GetEnvironmentVariable("GANTRY_OVERRIDE_AUTH_URL");
        if (!string.IsNullOrEmpty(envVarAuthUrl))
        {
            Log.Information("Auth override envar detected. Switching to: {AuthUrl}", envVarAuthUrl);
            AuthUrl = new UrlFallbackSet([envVarAuthUrl]);
#if !DEBUG
            IsAuthOverride = true;
#endif
        }
    }

    /// <summary>
    /// Whether an address is one of the placeholders above, so there is nothing to fetch from it.
    /// </summary>
    public static bool IsPlaceholder(string url)
    {
        return Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Host.EndsWith(".invalid", StringComparison.OrdinalIgnoreCase);
    }
}
