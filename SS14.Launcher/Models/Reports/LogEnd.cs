// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace SS14.Launcher.Models.Reports;

/// <summary>Reads the end of a log that may still be written to.</summary>
public static class LogEnd
{
    /// <returns>Whole lines only. The first one is left out if the reading began in the middle of it, because half a name can't be recognized.</returns>
    public static IReadOnlyList<string> Read(string path, long maxBytes)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var isCut = file.Length > maxBytes;
        file.Seek(-Math.Min(file.Length, maxBytes), SeekOrigin.End);
        using var reader = new StreamReader(file, Encoding.UTF8);
        var lines = reader.ReadToEnd().ReplaceLineEndings("\n").Split('\n');
        return isCut ? lines.Skip(1).ToList() : lines;
    }
}
