// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Serilog;

namespace SS14.Launcher.Models;

public enum DownloadKind
{
    Game,
    Engine,
    Module
}

/// <param name="Name">The version, or the name of a module.</param>
/// <param name="Size">In bytes. Null if nobody says it before the download.</param>
/// <param name="Files">How many files of the game are new. Null if that isn't known.</param>
public sealed record DownloadItem(DownloadKind Kind, string Name, long? Size = null, int? Files = null);

/// <summary>
/// Asks the player before anything is downloaded for a join that they didn't press a button for, such as a relaunch after a restart.
/// </summary>
/// <remarks>
/// Every place that downloads files of the game or the engine calls <see cref="PassAsync"/> first. A join that the player pressed a button for
/// has no approval object, because the press was the approval.
/// </remarks>
/// <param name="ask">Shows the question. It waits for as long as the player needs, and anything but a yes is a no.</param>
public sealed class DownloadApproval(Func<IReadOnlyList<DownloadItem>, CancellationToken, Task<bool>> ask)
{
    private static readonly AsyncLocal<DownloadApproval?> CurrentApproval = new();

    private readonly HashSet<(DownloadKind, string)> _approved = [];
    private List<DownloadItem>? _plan;

    /// <summary>The one for the running update. It follows everything that the update awaits.</summary>
    public static DownloadApproval? Current
    {
        get => CurrentApproval.Value;
        set => CurrentApproval.Value = value;
    }

    /// <summary>
    /// Lets a download begin, or asks first.
    /// </summary>
    /// <param name="url">To find out the size. Null if it isn't one file.</param>
    /// <exception cref="OperationCanceledException">The player said no.</exception>
    /// <exception cref="DownloadNeededException">This is only the plan. Nothing may be downloaded.</exception>
    public static async Task PassAsync(DownloadKind kind, string name, HttpClient http, string? url, CancellationToken cancel, int? files = null)
    {
        if (Current is not { } approval || approval._approved.Contains((kind, name)))
            return;

        var item = new DownloadItem(kind, name, url == null ? null : await GetSizeAsync(http, url, cancel), files);
        if (approval._plan is { } plan)
        {
            plan.Add(item);
            throw new DownloadNeededException();
        }

        // The plan didn't see this one, such as an official engine because our own doesn't download.
        await approval.AskAsync([item], cancel);
    }

    /// <summary>
    /// Finds out what a join needs, and asks about all of it at once.
    /// </summary>
    /// <param name="steps">The same code that downloads later. Each one ends at the first thing it needs.</param>
    public async Task PlanAsync(IEnumerable<Func<Task>> steps, CancellationToken cancel)
    {
        var plan = _plan = [];
        try
        {
            foreach (var step in steps)
            {
                try
                {
                    await step();
                }
                catch (DownloadNeededException)
                {
                }
                catch (Exception e) when (!cancel.IsCancellationRequested)
                {
                    // The real update runs into the same thing and reports it. It also asks if it gets further.
                    Log.Warning(e, "Unable to find out everything that this join needs");
                }
            }
        }
        finally
        {
            _plan = null;
        }

        if (plan.Count > 0)
            await AskAsync(plan, cancel);
    }

    private async Task AskAsync(IReadOnlyList<DownloadItem> items, CancellationToken cancel)
    {
        Log.Information("Asking before downloading {Items}", items);
        if (!await ask(items, cancel))
        {
            Log.Information("The player didn't want the download");
            throw new OperationCanceledException("The player didn't want the download");
        }

        foreach (var item in items)
        {
            _approved.Add((item.Kind, item.Name));
        }
    }

    private static async Task<long?> GetSizeAsync(HttpClient http, string url, CancellationToken cancel)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Head, url);
            using var response = await http.SendAsync(request, timeout.Token);
            return response.IsSuccessStatusCode ? response.Content.Headers.ContentLength : null;
        }
        catch (Exception e) when (!cancel.IsCancellationRequested)
        {
            Log.Debug(e, "Nobody says how large {Url} is", url);
            return null;
        }
    }
}

/// <summary>Ends a step of the plan at the point where it would download something.</summary>
public sealed class DownloadNeededException : Exception;
