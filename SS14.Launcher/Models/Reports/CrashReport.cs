// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using SS14.Launcher.Models.Checks;
using SS14.Launcher.Models.Logins;

namespace SS14.Launcher.Models.Reports;

/// <summary>
/// The report about a crashed game, as the player reads it. It stays on this PC. In English, because staff read it.
/// </summary>
public static class CrashReport
{
    private const int MaxLine = 400;

    /// <remarks>Not for the UI thread, because cleaning a very long line takes a while.</remarks>
    public static string Write(string number, GameEnd end, Uri? server, IReadOnlyList<string> errors, Scrubber scrubber)
    {
        var text = new StringBuilder();
        Line($"Gantry {LauncherVersion.Version?.ToString(3)} crash report, {end.EndedAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} UTC");
        Line($"Number: {number}");
        Line($"System: {CheckReport.GetSystem()}");
        Line($"Server: {(server == null ? "none, a file was opened" : CheckReport.GetServer(server))}");
        Line($"Engine: {end.EngineVersion ?? "unknown"}");
        Line($"Game: {end.GameVersion ?? "unknown"}");
        Line($"Exit code: {end.Describe()}");
        Line(string.Create(CultureInfo.InvariantCulture, $"Ran for: {(int)end.Played.TotalHours}:{end.Played:mm\\:ss}"));
        Line("");
        Line(errors.Count == 0 ? "The game wrote no errors." : "The last errors the game wrote:");
        foreach (var error in errors)
        {
            var clean = scrubber.Clean(error);
            Line(clean.Length > MaxLine ? clean[..MaxLine] + "…" : clean);
        }

        // Over everything, because the versions come from the server too.
        return scrubber.Clean(text.ToString().TrimEnd());

        void Line(string line) => text.Append(line).Append('\n');
    }

    /// <summary>Knows the accounts and the names on this PC.</summary>
    public static Scrubber MakeScrubber(LoginManager logins)
    {
        var accounts = logins.Logins.Items.Select(l => l.LoginInfo).ToList();
        return new Scrubber(
            [.. accounts.Select(a => a.Username ?? ""), Environment.UserName, Environment.MachineName, Path.GetFileName(Home)],
            [.. accounts.Select(a => a.Token.Token ?? ""), .. accounts.Select(a => a.UserId.ToString())],
            Home);
    }

    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
}
