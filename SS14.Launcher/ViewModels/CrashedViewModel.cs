// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using Avalonia.Threading;
using Microsoft.Toolkit.Mvvm.ComponentModel;
using SS14.Launcher.Localization;
using SS14.Launcher.Models.Reports;

namespace SS14.Launcher.ViewModels;

/// <summary>
/// The page after the game crashed. It joins the same server again after a countdown, unless the player stops it or that makes no sense.
/// </summary>
public sealed partial class CrashedViewModel : ViewModelBase
{
    private const int Countdown = 10;

    private readonly LocalizationManager _loc = LocalizationManager.Instance;
    private readonly MainWindowViewModel _window;
    private readonly GameEnd _end;
    private readonly RejoinPlan _plan;
    private readonly string? _address;
    private DispatcherTimer? _timer;

    [ObservableProperty] private int _secondsLeft;
    [ObservableProperty] private bool _isReportShown;

    public CrashedViewModel(MainWindowViewModel window, GameEnd end, RejoinPlan plan, string? address, string report)
    {
        _window = window;
        _end = end;
        _plan = plan;
        _address = address;
        Report = report;

        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(SecondsLeft))
                return;

            OnPropertyChanged(nameof(IsCounting));
            OnPropertyChanged(nameof(IsWaiting));
            OnPropertyChanged(nameof(CountdownText));
        };

        if (plan != RejoinPlan.Countdown)
            return;

        SecondsLeft = Countdown;
        _timer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Normal, (_, _) => Tick());
    }

    /// <summary>What the player can read and copy. It is only on this PC.</summary>
    public string Report { get; }

    public string AboutText => _loc.GetString("gantry-crash-about", ("minutes", (int)_end.Played.TotalMinutes), ("seconds", (int)_end.Played.TotalSeconds));

    public string PlanText => _plan switch
    {
        RejoinPlan.TooEarly => _loc.GetString("gantry-crash-early"),
        RejoinPlan.OnlyButton => _loc.GetString("gantry-crash-again"),
        _ => ""
    };

    public bool IsCounting => SecondsLeft > 0;
    public string CountdownText => _loc.GetString("gantry-crash-countdown", ("seconds", SecondsLeft));

    /// <summary>Whether the player can join again and no countdown does it.</summary>
    public bool IsWaiting => !IsCounting && _address != null;

    public bool IsEarly => _plan == RejoinPlan.TooEarly;

    internal void Tick()
    {
        if (!IsCounting)
            return;

        SecondsLeft--;
        if (IsCounting)
            return;

        // Nobody pressed anything, so a download needs a yes.
        Stop();
        Join(wasPressed: false);
    }

    /// <summary>Ends the countdown. Also for when the page isn't on the screen any more.</summary>
    public void Stop()
    {
        _timer?.Stop();
        _timer = null;
        SecondsLeft = 0;
    }

    public void JoinNow()
    {
        Stop();
        Join(wasPressed: true);
    }

    private void Join(bool wasPressed)
    {
        if (_address != null && _window.ConnectingVM == null)
            ConnectingViewModel.StartConnect(_window, _address, wasPressed: wasPressed);
    }

    public void CheckConnection()
    {
        if (_address != null)
            _window.CheckConnection(_address, null);
    }

    public void OpenLogs() => Helpers.OpenFolder(LauncherPaths.DirLogs);
    public void ShowReport() => IsReportShown = true;
    public void Back() => _window.Crashed = null;
}
