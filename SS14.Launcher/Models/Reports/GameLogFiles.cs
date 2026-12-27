// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Serilog;

namespace SS14.Launcher.Models.Reports;

/// <summary>Keeps the logs of the last games. The newest one has the name it always had.</summary>
public static class GameLogFiles
{
    internal const int Kept = 20;

    /// <summary>Puts the log of the game before aside, so that the next one doesn't overwrite it.</summary>
    public static void Rotate(string path)
    {
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists)
                return;

            if (file.Length == 0)
            {
                file.Delete();
                return;
            }

            // From client.stdout.log to client.stdout.2026-12-27_18-04-11.log.
            var time = file.LastWriteTime.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture);
            file.MoveTo(Path.ChangeExtension(path, $".{time}{Path.GetExtension(path)}"), overwrite: true);
            foreach (var old in Older(path).Skip(Kept - 1))
            {
                File.Delete(old);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Warning(e, "Unable to keep the log of the last game");
        }
    }

    /// <summary>The logs that were put aside, the newest first.</summary>
    public static IEnumerable<string> Older(string path)
    {
        var folder = Path.GetDirectoryName(path)!;
        return Directory.Exists(folder)
            ? Directory.GetFiles(folder, $"{Path.GetFileNameWithoutExtension(path)}.*-*_*{Path.GetExtension(path)}").OrderDescending(StringComparer.Ordinal)
            : [];
    }
}
