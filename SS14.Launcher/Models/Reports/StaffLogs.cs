// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using SS14.Launcher.Models.Checks;

namespace SS14.Launcher.Models.Reports;

/// <summary>
/// Puts the newest logs into one file that the player can give to staff, after taking out what points to the player. It stays on this PC.
/// </summary>
public static class StaffLogs
{
    private const int LauncherLogs = 2;
    private const int GameLogs = 3;
    private const int MaxLines = 5000;
    private const int MaxLineLength = 2000;
    private const long MaxRead = 4 * 1024 * 1024;

    /// <param name="logs">The folder with the logs.</param>
    /// <param name="target">The folder for the file.</param>
    /// <returns>The file.</returns>
    public static string Create(string logs, string target, Scrubber scrubber, DateTimeOffset now)
    {
        Directory.CreateDirectory(target);
        var path = Path.Combine(target, $"gantry-logs-{now.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture)}.zip");
        using var zip = new ZipArchive(new FileStream(path, FileMode.CreateNew), ZipArchiveMode.Create);
        Add("about.txt",
        [
            $"Gantry {LauncherVersion.Version?.ToString(3)}, {now.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} UTC",
            $"System: {CheckReport.GetSystem()}",
            $"Processors: {Environment.ProcessorCount}",
            $"Memory: {GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1024 / 1024} MB",
            "Only the end of long logs is in here. Accounts, logins, addresses and the user name were taken out. Names of other players can still be there."
        ]);

        foreach (var file in Choose(logs))
        {
            Add(Path.GetFileName(file), ReadEnd(file));
        }

        return path;

        void Add(string name, IEnumerable<string> lines)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
            foreach (var line in lines)
            {
                writer.Write(scrubber.Clean(line));
                writer.Write('\n');
            }
        }
    }

    private static IEnumerable<string> Choose(string logs)
    {
        var output = Path.Combine(logs, LauncherPaths.ClientStdoutLogName);
        var errors = Path.Combine(logs, LauncherPaths.ClientStderrLogName);
        return Directory.GetFiles(logs, "launcher-*.log").OrderDescending(StringComparer.Ordinal).Take(LauncherLogs)
            .Concat(new[] { output, errors }.SelectMany(p => GameLogFiles.Older(p).Prepend(p).Take(GameLogs)))
            .Where(File.Exists);
    }

    private static IEnumerable<string> ReadEnd(string path)
    {
        // The launcher and the game still write to theirs.
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        file.Seek(-Math.Min(file.Length, MaxRead), SeekOrigin.End);
        using var reader = new StreamReader(file, Encoding.UTF8);
        return reader.ReadToEnd().ReplaceLineEndings("\n").Split('\n')
            .TakeLast(MaxLines)
            .Select(l => l.Length > MaxLineLength ? l[..MaxLineLength] + "…" : l)
            .ToList();
    }
}
