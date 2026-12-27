// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Serilog;

namespace SS14.Launcher.Models.Reports;

/// <summary>Reads what the game wrote before it ended.</summary>
public static partial class GameLog
{
    private const string Goodbye = "Shutting down!";
    private const int MaxRead = 512 * 1024;
    private const int MaxLines = 60;
    private const int MaxLength = 400;

    [GeneratedRegex(@"\x1b\[[0-9;?]*[A-Za-z]")]
    private static partial Regex Colors();

    [GeneratedRegex(@"^\[(ERRO|FATL)\]|^Unhandled exception|^Fatal error|^Stack overflow|^Process terminated", RegexOptions.IgnoreCase)]
    private static partial Regex ErrorStart();

    [GeneratedRegex(@"^\[[A-Z]{4}\]")]
    private static partial Regex LineStart();

    public static (bool SaidGoodbye, IReadOnlyList<string> Errors) Read(string output, string errors)
    {
        var text = ReadEnd(output);
        return (text.Contains(Goodbye, StringComparison.Ordinal), FindErrors(text, ReadEnd(errors)));
    }

    private static string ReadEnd(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            file.Seek(-Math.Min(file.Length, MaxRead), SeekOrigin.End);
            using var reader = new StreamReader(file, Encoding.UTF8);
            return Colors().Replace(reader.ReadToEnd(), "");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Warning(e, "Unable to read the game's log");
            return "";
        }
    }

    /// <summary>
    /// The last errors with the lines that belong to them, and nothing of what the game says in between.
    /// </summary>
    internal static IReadOnlyList<string> FindErrors(string output, string errors)
    {
        var found = new List<string>();
        var isError = false;
        foreach (var line in Split(output))
        {
            if (ErrorStart().IsMatch(line))
                isError = true;
            else if (LineStart().IsMatch(line))
                isError = false;

            if (isError)
                found.Add(line);
        }

        // .NET writes there why it gave up.
        found.AddRange(Split(errors));
        return found.TakeLast(MaxLines).ToList();
    }

    private static IEnumerable<string> Split(string text) => text.ReplaceLineEndings("\n").Split('\n')
        .Select(l => l.TrimEnd())
        .Where(l => l.Length > 0)
        .Select(l => l.Length > MaxLength ? l[..MaxLength] + "…" : l);
}
