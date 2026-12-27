// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Threading;
using Splat;
using SS14.Launcher.Models;
using SS14.Launcher.Models.Logins;
using SS14.Launcher.Models.Reports;
using SS14.Launcher.Utility;
using static SS14.Launcher.Models.Connector.ConnectionStatus;

namespace SS14.Launcher.ViewModels;

// What the Updating screen shows besides upstream's status text.
public partial class ConnectingViewModel
{
    private Action? _retry;

    // Null for a file.
    private string? _address;

    private void InitializeGantry()
    {
        _connector.GameEnded += OnGameEnded;
        _connector.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(_connector.Status))
                NoteInHistory();
        };
        _updater.PropertyChanged += (_, _) => AmountChanged();
        _connector.PropertyChanged += (_, _) =>
        {
            AmountChanged();
            OnPropertyChanged(nameof(HeaderText));
            OnPropertyChanged(nameof(StepText));
            OnPropertyChanged(nameof(Steps));
            QuestionChanged();
        };

        // The question can come from the thread that does the update.
        void QuestionChanged()
        {
            if (!Dispatcher.UIThread.CheckAccess())
            {
                Dispatcher.UIThread.Post(QuestionChanged);
                return;
            }

            OnPropertyChanged(nameof(IsAskingDownload));
            OnPropertyChanged(nameof(IsAskingNothing));
            OnPropertyChanged(nameof(DownloadItems));
            OnPropertyChanged(nameof(HeaderText));
        }

        void AmountChanged()
        {
            OnPropertyChanged(nameof(RetryText));
            OnPropertyChanged(nameof(HasPercent));
            OnPropertyChanged(nameof(PercentText));
            OnPropertyChanged(nameof(HasTimeLeft));
            OnPropertyChanged(nameof(TimeLeftText));
        }
    }

    /// <summary>Says that the connection broke and Gantry goes on by itself.</summary>
    public string RetryText => _updater.Retry == 0 ? ""
        : _loc.GetString("gantry-connecting-retry", ("try", _updater.Retry + 1), ("tries", Updater.Tries));

    private int CurrentStep => _connector.Status switch
    {
        Updating => 1,
        StartingClient or ClientRunning or ClientExited => 2,
        _ => 0
    };

    // ---- The history, and the end of the game ----

    private readonly DateTimeOffset _startedAt = DateTimeOffset.UtcNow;

    private void NoteInHistory()
    {
        JoinOutcome? outcome = _connector.Status switch
        {
            ClientRunning => JoinOutcome.Started,
            Cancelled => JoinOutcome.Cancelled,
            _ when IsErrored => JoinOutcome.Failed,
            ClientExited => JoinOutcome.Ended,
            _ => null
        };

        if (outcome is { } o)
            Note(e => e with { Outcome = o, Code = o == JoinOutcome.Failed ? _connector.FailureCode?.ToString() : null });
    }

    private void Note(Func<JoinEntry, JoinEntry> change)
    {
        // A file is no try to join.
        if (_address != null)
            Locator.Current.GetService<JoinHistory>()?.Note(change(new JoinEntry { Number = _connector.Number, Time = _startedAt, Server = _address }));
    }

    private async void OnGameEnded(GameEnd end, IReadOnlyList<string> errors)
    {
        string? report = null;
        if (end.Kind == GameEndKind.Crash)
        {
            UriHelper.TryParseSs14Uri(_address ?? "", out var server);
            var scrubber = CrashReport.MakeScrubber(Locator.Current.GetRequiredService<LoginManager>());
            report = await Task.Run(() => CrashReport.Write(_connector.Number, end, server, errors, scrubber));
        }

        Note(e => e with
        {
            Outcome = report == null ? JoinOutcome.Ended : JoinOutcome.Crashed, PlayedSeconds = (int)end.Played.TotalSeconds, Report = report
        });

        if (report != null)
            _windowVm.ShowCrash(end, _address, report);
    }

    // ---- The question before a download that no press led to ----

    public bool IsAskingDownload => _connector.DownloadQuestion != null;
    public bool IsAskingNothing => !IsAskingDownload && !IsAskingPrivacyPolicy;

    public ConnectingStep[] DownloadItems => _connector.DownloadQuestion?.Select(item =>
    {
        var name = item.Kind switch
        {
            DownloadKind.Game => _loc.GetString("gantry-download-game"),
            DownloadKind.Engine => _loc.GetString("gantry-download-engine", ("version", item.Name)),
            _ => _loc.GetString("gantry-download-module", ("name", item.Name))
        };

        var size = item switch
        {
            { Size: { } bytes } => Helpers.FormatBytes(bytes),
            { Files: { } files } => _loc.GetString("gantry-download-files", ("files", files)),
            _ => _loc.GetString("gantry-download-size-unknown")
        };

        return new ConnectingStep(name, size, false);
    }).ToArray() ?? [];

    public void DownloadAccept() => _connector.AnswerDownload(true);
    public void DownloadDeny() => _connector.AnswerDownload(false);

    public string HeaderText => IsAskingDownload ? _loc.GetString("gantry-download-title") : _connectionType == ConnectionType.ContentBundle
        ? _loc.GetString("gantry-connecting-header-file")
        : _loc.GetString($"gantry-connecting-header-{CurrentStep + 1}");

    public string StepText => _loc.GetString("gantry-connecting-step", ("step", CurrentStep + 1), ("steps", 3));

    public ConnectingStep[] Steps =>
    [
        GetStep(0, _connectionType == ConnectionType.ContentBundle ? "gantry-connecting-step-file" : "gantry-connecting-step-1"),
        GetStep(1, "gantry-connecting-step-2"),
        GetStep(2, "gantry-connecting-step-3")
    ];

    private ConnectingStep GetStep(int index, string nameKey)
    {
        var state = index.CompareTo(CurrentStep) switch
        {
            < 0 => "gantry-connecting-done",
            0 => "gantry-connecting-now",
            _ => "gantry-connecting-waiting"
        };

        return new ConnectingStep(_loc.GetString(nameKey), _loc.GetString(state), index == CurrentStep);
    }

    public bool HasPercent => !ProgressIndeterminate && _updater.Progress is { total: > 0 };

    public string PercentText => HasPercent ? $"{Math.Floor(Math.Clamp(Progress, 0, 1) * 100):0}%" : "";

    public bool HasTimeLeft => TimeLeftText.Length > 0;

    public string TimeLeftText
    {
        get
        {
            // Files of unknown size say nothing about the time.
            if (!HasPercent || _updater.Speed is not > 0 || _updater.Progress is not (var done, var total, Updater.ProgressUnit.Bytes))
                return "";

            var seconds = Math.Ceiling((total - done) / (double) _updater.Speed.Value);
            return seconds < 90
                ? _loc.GetString("gantry-connecting-seconds", ("seconds", Math.Max(1, seconds)))
                : _loc.GetString("gantry-connecting-minutes", ("minutes", Math.Ceiling(seconds / 60)));
        }
    }
}

public sealed record ConnectingStep(string Name, string State, bool IsCurrent)
{
    // Read out as one line, the same as it looks.
    public override string ToString() => $"{Name}: {State}";
}
