// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using Avalonia.Threading;
using Microsoft.Toolkit.Mvvm.ComponentModel;
using Serilog;
using Splat;
using SS14.Launcher.Errors;
using SS14.Launcher.Localization;
using SS14.Launcher.Models.Checks;
using SS14.Launcher.Utility;

namespace SS14.Launcher.ViewModels;

/// <summary>
/// The connection check as the player sees it, on its own page or under a failed join. See CONNECTION_CHECK.md.
/// </summary>
public sealed partial class ConnectionCheckViewModel : ViewModelBase
{
    private readonly LocalizationManager _loc = LocalizationManager.Instance;
    private readonly Uri _server;
    private readonly string? _name;
    private readonly ErrorCode? _failure;
    private readonly CheckPacing _pacing;
    private readonly Action? _back;

    private CancellationTokenSource? _running;
    private CheckResult? _result;
    private CheckVerdict _verdict;
    private DateTimeOffset _finishedAt;

    [ObservableProperty] private bool _isReportShown;

    /// <param name="server">The server's address.</param>
    /// <param name="name">Its name, if we know it.</param>
    /// <param name="failure">Why the join failed, if one did.</param>
    /// <param name="back">Leaves the page. Null if the check is only a part of another page.</param>
    /// <param name="pacing">Tests replace this.</param>
    public ConnectionCheckViewModel(Uri server, string? name, ErrorCode? failure, Action? back = null, CheckPacing? pacing = null)
    {
        _server = server;
        _name = name;
        _failure = failure;
        _back = back;
        _pacing = pacing ?? CheckPacing.Shared;
        Rows = MakeRows();
    }

    public Uri Server => _server;
    public string ServerName => string.IsNullOrWhiteSpace(_name) ? _server.Host : _name;

    public bool IsRunning => _running != null;
    public bool IsNotStarted => !IsRunning && _result == null;
    public bool HasVerdict => !IsRunning && _result is { IsFinished: true };
    public bool HasRows => IsRunning || HasVerdict;
    public string RunningText => _loc.GetString("gantry-check-running", ("server", ServerName));

    /// <summary>These stay the same objects, so a screen reader doesn't start over with each result.</summary>
    public IReadOnlyList<CheckRow> Rows { get; }

    // ---- Start and stop ----

    public bool CanStart => !IsRunning && _pacing.GetWait(_server) == TimeSpan.Zero;
    public bool MustWait => !IsRunning && !CanStart;

    /// <summary>
    /// After a failed join it starts by itself, but only if the connection was the problem and the last check is long enough ago.
    /// </summary>
    public void StartAfterFailure()
    {
        if (_failure is { Area: "NET" } code && code != ErrorCodes.NetBadConnectAddress && CanStart)
            Start();
    }

    public async void Start()
    {
        if (!CanStart)
            return;

        _pacing.Note(_server);
        var running = _running = new CancellationTokenSource();
        IsReportShown = false;
        Show(new CheckResult());
        try
        {
            var check = ConnectionCheck.Create(_server, Locator.Current.GetRequiredService<HttpClient>());
            var result = await check.RunAsync(r => Dispatcher.UIThread.Post(() =>
            {
                if (_running == running)
                    Show(r);
            }), running.Token);

            _running = null;
            Show(result);
            Log.Information("Connection check: {Verdict}", _verdict);
        }
        catch (OperationCanceledException)
        {
            _running = null;
            _result = null;
            Refresh();
        }
        finally
        {
            running.Dispose();
        }

        // The button to do it again comes back by itself.
        DispatcherTimer.RunOnce(Refresh, _pacing.GetWait(_server) + TimeSpan.FromSeconds(1));
    }

    public bool HasBack => _back != null;

    public void Back() => _back?.Invoke();

    public void Cancel()
    {
        Stop();
        Back();
    }

    /// <summary>For when the check isn't on the screen any more.</summary>
    public void Stop() => _running?.Cancel();

    /// <summary>Shows what is known so far.</summary>
    internal void Show(CheckResult result)
    {
        _result = result;
        if (result.IsFinished)
        {
            _verdict = CheckVerdicts.Decide(result);
            _finishedAt = DateTimeOffset.UtcNow;
        }

        UpdateRows(result);
        Refresh();
    }

    private void Refresh() => OnPropertyChanged(string.Empty);

    // ---- The verdict ----

    private string VerdictKey => $"gantry-check-{_verdict.ToString().ToLowerInvariant()}";

    public string VerdictText => HasVerdict ? _loc.GetString(VerdictKey) : "";

    public string TipText
    {
        get
        {
            if (!HasVerdict)
                return "";

            if (_verdict == CheckVerdict.TooManyTries && _result!.Port!.WaitMinutes is > 0 and var minutes)
                return _loc.GetString("gantry-check-toomanytries-tip-minutes", ("minutes", minutes));

            return _loc.GetString($"{VerdictKey}-tip", ("seconds", (int)Math.Round(_result!.Port?.BusySeconds ?? 0)));
        }
    }

    // Only where a VPN could explain it, and as something to try, not as the reason.
    public bool ShowVpnTip => HasVerdict && _result?.Network?.HasVpn == true && _verdict is
        CheckVerdict.NothingAnswers or CheckVerdict.NoNames or CheckVerdict.TooManyFromNetwork or CheckVerdict.ServerNameNotFound
        or CheckVerdict.ServerSilent or CheckVerdict.WebSilent or CheckVerdict.PortSilent or CheckVerdict.PortSilentOthersOpen
        or CheckVerdict.FilesCutOff or CheckVerdict.BadLine;

    // ---- What can be copied ----

    /// <summary>Exactly what the Copy button takes. The player sees it before that.</summary>
    public string ReportText => HasVerdict ? CheckReport.Write(_result!, _verdict, _server, _failure, _finishedAt) : "";

    public void ShowReport() => IsReportShown = true;

    // ---- The rows ----

    private CheckRow[] MakeRows()
    {
        return new[] { "network", "name", "account", "hub", "server", "port", "files", "line" }
            .Select(key => new CheckRow(key, _loc.GetString($"gantry-check-row-{key}")))
            .ToArray();
    }

    private void UpdateRows(CheckResult result)
    {
        Set("network", result.Network is { } network,
            result.Network?.IsConnected == true ? RowState.Fine : RowState.Problem,
            result.Network switch
            {
                { IsConnected: false } => "network-offline",
                { HasVpn: true } => "network-vpn",
                _ => "network-connected"
            });

        Set("name", result.Name != null, result.Name?.State == NameState.NotFound ? RowState.Problem : RowState.Fine,
            $"name-{result.Name?.State.ToString().ToLowerInvariant()}");

        SetWeb("account", result.Account);
        SetWeb("hub", result.Hub);
        SetWeb("server", result.Server);

        Set("port", result.Port != null,
            result.Port?.State switch
            {
                PortState.Answered => RowState.Fine,
                PortState.Silent => RowState.NoAnswer,
                _ => RowState.Problem
            },
            $"port-{result.Port?.State.ToString().ToLowerInvariant()}", ("questions", result.Port?.Questions ?? 0));

        Set("files", result.Files != null,
            result.Files?.State switch
            {
                FilesState.Answered => RowState.Fine,
                FilesState.NotThere => RowState.Unclear,
                _ => RowState.Problem
            },
            $"files-{result.Files?.State.ToString().ToLowerInvariant()}", ("status", result.Files?.HttpStatus ?? 0));

        Set("line", result.Line != null, result.Line?.IsBad == true ? RowState.Problem : RowState.Fine,
            result.Line is { } line && line.Lost == line.Count ? "line-lost" : "line-answered",
            ("answered", (result.Line?.Count - result.Line?.Lost) ?? 0), ("count", result.Line?.Count ?? 0),
            ("median", result.Line?.MedianMilliseconds ?? 0), ("slowest", result.Line?.SlowestMilliseconds ?? 0));

        void SetWeb(string key, WebResult? web)
        {
            Set(key, web != null,
                web?.State switch
                {
                    WebState.Good => RowState.Fine,
                    WebState.TimedOut => RowState.NoAnswer,
                    _ => RowState.Problem
                },
                $"web-{web?.State.ToString().ToLowerInvariant()}", ("status", web?.HttpStatus ?? 0), ("ms", web?.Milliseconds ?? 0));
        }

        void Set(string key, bool isTested, RowState state, string detail, params (string, object?)[] args)
        {
            var row = Rows.Single(r => r.Key == key);
            if (!isTested)
                state = result.IsFinished ? RowState.NotTested : RowState.Testing;

            row.State = state;
            row.StateText = _loc.GetString($"gantry-check-state-{state.ToString().ToLowerInvariant()}");
            row.Detail = isTested ? _loc.GetString($"gantry-check-{detail}", args) : "";
        }
    }
}

public enum RowState
{
    Testing,
    Fine,
    Problem,
    NoAnswer,
    Unclear,
    NotTested
}

/// <summary>One step of the check.</summary>
public sealed partial class CheckRow(string key, string name) : ObservableObject
{
    public string Key => key;
    public string Name => name;

    [ObservableProperty] private string _stateText = "";
    [ObservableProperty] private string _detail = "";

    private RowState _state;

    public RowState State
    {
        get => _state;
        set
        {
            if (!SetProperty(ref _state, value))
                return;

            OnPropertyChanged(nameof(IsFine));
            OnPropertyChanged(nameof(IsProblem));
        }
    }

    public bool IsFine => State == RowState.Fine;
    public bool IsProblem => State is RowState.Problem or RowState.NoAnswer;

    // Read out as one line, the same as it looks.
    public override string ToString() => Detail.Length == 0 ? $"{Name}: {StateText}" : $"{Name}: {StateText}. {Detail}";
}
