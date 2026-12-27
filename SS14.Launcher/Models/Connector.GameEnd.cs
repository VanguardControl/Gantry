// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Serilog;
using SS14.Launcher.Models.Reports;

namespace SS14.Launcher.Models;

public partial class Connector
{
    // The game's last lines come through a pipe that may still be read.
    private static readonly TimeSpan LogWait = TimeSpan.FromSeconds(1);

    /// <summary>What this try is called in the history and in reports.</summary>
    public string Number { get; } = JoinNumber.Create();

    /// <summary>The game ran and is over now. With the last errors it wrote.</summary>
    public event Action<GameEnd, IReadOnlyList<string>>? GameEnded;

    private async Task NoteGameEnd(Process game, long started, ContentLaunchInfo launch, ServerBuildInformation? build)
    {
        var played = Stopwatch.GetElapsedTime(started);

        // Then this was only the program that starts the game, and we never hear of the game itself.
        if (OperatingSystem.IsMacOS())
            return;

        var exitCode = game.ExitCode;
        await Task.Delay(LogWait);
        var (saidGoodbye, errors) = await Task.Run(() => GameLog.Read(LauncherPaths.PathClientStdoutLog, LauncherPaths.PathClientStderrLog));
        var end = new GameEnd(
            exitCode, saidGoodbye, DateTimeOffset.UtcNow, played,
            launch.ModuleInfo.FirstOrDefault(m => m.Module == "Robust").Version, build?.Version);

        Log.Information("The game ended after {Played} with the code {ExitCode} ({Kind})", played, exitCode, end.Kind);
        GameEnded?.Invoke(end, errors);
    }
}
