// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Serilog;

namespace SS14.Launcher.Models.Reports;

/// <summary>Reads what the game wrote before it ended.</summary>
public static partial class GameLog
{
    private const string Goodbye = "Shutting down!";
    private const int MaxRead = 512 * 1024;
    private const int MaxLines = 60;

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
            return Colors().Replace(string.Join('\n', LogEnd.Read(path, MaxRead)), "");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Warning(e, "Unable to read the game's log");
            return "";
        }
    }

    /// <summary>
    /// The last errors with the lines that belong to them, and nothing of what the game says in between. The lines can be long: whoever cuts them
    /// has to take the player's names out first.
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
        .Where(l => l.Length > 0);
}
