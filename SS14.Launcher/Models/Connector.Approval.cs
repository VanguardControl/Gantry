// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Toolkit.Mvvm.ComponentModel;

namespace SS14.Launcher.Models;

public partial class Connector
{
    private TaskCompletionSource<bool>? _downloadAnswer;

    /// <summary>What has to be downloaded before the player can join, while we wait for their answer. Null otherwise.</summary>
    [ObservableProperty] private IReadOnlyList<DownloadItem>? _downloadQuestion;

    /// <summary>
    /// False if no press of the player led here, such as the game calling us after a server restart. Then every download needs a yes.
    /// </summary>
    public bool WasPressed { get; init; } = true;

    private DownloadApproval? MakeApproval() => WasPressed ? null : new DownloadApproval(AskForDownload);

    private async Task<bool> AskForDownload(IReadOnlyList<DownloadItem> items, CancellationToken cancel)
    {
        _downloadAnswer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        DownloadQuestion = items;
        try
        {
            // Without a time limit: nothing but the player's answer goes on from here.
            return await _downloadAnswer.Task.WaitAsync(cancel);
        }
        finally
        {
            DownloadQuestion = null;
            _downloadAnswer = null;
        }
    }

    public void AnswerDownload(bool wanted) => _downloadAnswer?.TrySetResult(wanted);
}
