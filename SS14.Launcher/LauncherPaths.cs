using System;
using System.IO;
using System.Runtime.InteropServices;

namespace SS14.Launcher;

/// <summary>
///     Contains file paths used by the launcher to manage data.
/// </summary>
public static class LauncherPaths
{
    // Not "Space Station 14": the official launcher keeps its data there, and so does the game itself.
    public static readonly string AppDataPath = Path.Combine("Gantry", GetAppDataName());
    public static readonly string EngineInstallationsDirName = "engines";
    public static readonly string EngineModulesDirName = "modules";
    public static readonly string ServerContentDirName = "server content";
    public static readonly string LogsDirName = "logs";
    public static readonly string LauncherLogName = "launcher-.log"; // Serilog will append yyyyMMdd to the filename
    public static readonly string ClientMacLogName = "client.mac.log";
    public static readonly string ClientStdoutLogName = "client.stdout.log";
    public static readonly string ClientStderrLogName = "client.stderr.log";

    public static readonly string DirLauncherInstall = GetInstallDir();
    public static readonly string DirUserData = GetUserDataDir();
    public static readonly string DirLocalData = GetLocalUserDataDir();
    public static readonly string DirEngineInstallations = Path.Combine(DirUserData, EngineInstallationsDirName);
    public static readonly string DirModuleInstallations = Path.Combine(DirUserData, EngineModulesDirName);
    // Legacy server content directory. No longer used except to delete on launch.
    public static readonly string DirServerContent = Path.Combine(DirUserData, ServerContentDirName);
    public static readonly string DirLogs = Path.Combine(DirUserData, LogsDirName);
    public static readonly string PathLauncherLog = Path.Combine(DirLogs, LauncherLogName);
    public static readonly string PathClientMacLog = Path.Combine(DirLogs, ClientMacLogName);
    public static readonly string PathClientStdoutLog = Path.Combine(DirLogs, ClientStdoutLogName);
    public static readonly string PathClientStderrLog = Path.Combine(DirLogs, ClientStderrLogName);
    public static readonly string PathPublicKey = Path.Combine(DirLauncherInstall, "signing_key");
    public static readonly string PathLupinePublicKey = Path.Combine(DirLauncherInstall, "lupine_signing_key");
    public static readonly string PathLauncherKey = Path.Combine(DirLauncherInstall, "launcher_signing_key");
    public static readonly string PathLauncherInfo = Path.Combine(DirUserData, "launcher_info.json");
    public static readonly string DirStaffLogs = Path.Combine(DirUserData, "logs for staff");
    public static readonly string PathDevices = Path.Combine(DirUserData, "devices.json");
    public static readonly string PathJoinHistory = Path.Combine(DirUserData, "join_history.json");
    public static readonly string PathLupineManifest = Path.Combine(DirUserData, "lupine_manifest.json");
    public static readonly string DirVersions = Path.Combine(DirLocalData, "versions");
    public static readonly string PathContentDb = Path.Combine(DirLocalData, "content.db");
    public static readonly string PathOverrideAssetsDb = Path.Combine(DirLocalData, "override_assets.db");

    public static void CreateDirs()
    {
        Ensure(DirLogs);
        Ensure(DirLocalData);
        Ensure(DirEngineInstallations);
        Ensure(DirModuleInstallations);

        static void Ensure(string path) => Helpers.EnsureDirectoryExists(path);
    }

    private static string GetInstallDir()
    {
        return Path.GetDirectoryName(typeof(LauncherPaths).Assembly.Location)!;
    }

    private static string GetUserDataDir()
    {
        string appDataDir;

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
        {
            var xdgDataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
            if (string.IsNullOrEmpty(xdgDataHome) || !Path.IsPathRooted(xdgDataHome))
            {
                appDataDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
            }
            else
            {
                appDataDir = xdgDataHome;
            }
        }
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
        {
            appDataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Library", "Application Support");
        }
        else
        {
            appDataDir = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        }

        return Path.Combine(appDataDir, AppDataPath);
    }

    private static string GetLocalUserDataDir()
    {
        if (OperatingSystem.IsWindows())
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(localAppData, AppDataPath);
        }

        return GetUserDataDir();
    }

    private static string GetAppDataName()
    {
        var envVar = Environment.GetEnvironmentVariable("GANTRY_APPDATA_NAME");
        if (!string.IsNullOrEmpty(envVar))
            return envVar;

        return "launcher";
    }
}
