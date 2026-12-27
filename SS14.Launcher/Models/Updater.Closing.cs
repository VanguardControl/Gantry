// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Threading;
using System.Threading.Tasks;
using Serilog;

namespace SS14.Launcher.Models;

// Whoever closes Gantry during a download shouldn't lose what has arrived. It is only kept if the update ends in an orderly way.
public sealed partial class Updater
{
    private readonly CancellationTokenSource _closing = new();

    /// <summary>The part of the running update that writes to the content database. It never needs the UI thread.</summary>
    private Task _databaseWork = Task.CompletedTask;

    /// <summary>
    /// Ends a running download and waits until its files are saved. Only for when Gantry closes, because no update can run after it.
    /// </summary>
    /// <returns>False if it took too long. Then the files of this download are lost, and nothing else.</returns>
    public bool StopForClosing(TimeSpan limit)
    {
        var work = _databaseWork;
        _closing.Cancel();
        if (work.IsCompleted)
            return true;

        Log.Information("Saving what has been downloaded before closing");
        if (Task.WhenAny(work, Task.Delay(limit)).GetAwaiter().GetResult() == work)
            return true;

        Log.Warning("Saving the download took too long, giving up");
        return false;
    }
}
