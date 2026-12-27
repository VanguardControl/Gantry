// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Toolkit.Mvvm.ComponentModel;
using Serilog;
using SS14.Launcher.Errors;

namespace SS14.Launcher.Models;

// A connection that breaks for a moment shouldn't cost the player a press. Files that have arrived are kept, so another try only gets the rest.
public sealed partial class Updater
{
    internal static TimeSpan[] RetryPauses { get; set; } = [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15)];

    /// <summary>The number of the try that is running or waited for. 0 for the first one.</summary>
    [ObservableProperty] private int _retry;

    public static int Tries => RetryPauses.Length + 1;

    private async Task<T> WithRetries<T>(Func<Task<T>> update, CancellationToken cancel)
    {
        Retry = 0;
        try
        {
            for (var i = 0;; i++)
            {
                try
                {
                    return await update();
                }
                catch (Exception e) when (i < RetryPauses.Length && !cancel.IsCancellationRequested && IsWorthAnotherTry(e))
                {
                    Log.Warning(e, "The download broke off, trying again in {Pause}", RetryPauses[i]);
                    Retry = i + 1;
                    Progress = null;
                    Speed = null;
                    await Task.Delay(RetryPauses[i], cancel);
                }
            }
        }
        finally
        {
            Retry = 0;
        }
    }

    /// <summary>Only for a broken connection. An answer that says no would say it again.</summary>
    internal static bool IsWorthAnotherTry(Exception e) => e switch
    {
        LauncherException { Code: var code } => code == ErrorCodes.NetDownloadInterrupted,
        HttpRequestException { StatusCode: { } status } => (int)status is 502 or 503 or 504,
        HttpRequestException or EndOfStreamException or HttpIOException => true,
        _ => ErrorClassifier.IsTimeout(e)
    };
}
