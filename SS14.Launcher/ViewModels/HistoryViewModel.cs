// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Toolkit.Mvvm.ComponentModel;
using SS14.Launcher.Localization;
using SS14.Launcher.Models.Reports;

namespace SS14.Launcher.ViewModels;

/// <summary>The last tries to join, with the reports about them.</summary>
public sealed class HistoryViewModel(JoinHistory history) : ViewModelBase
{
    public IReadOnlyList<HistoryRow> Rows { get; private set; } = [];

    public bool IsEmpty => Rows.Count == 0;

    /// <summary>Reads the list again. The page doesn't change while somebody reads it.</summary>
    public void Refresh()
    {
        Rows = history.Entries.Select(e => new HistoryRow(e)).ToList();
        OnPropertyChanged(string.Empty);
    }

    public void Clear()
    {
        history.Clear();
        Refresh();
    }
}

public sealed partial class HistoryRow(JoinEntry entry) : ObservableObject
{
    private readonly LocalizationManager _loc = LocalizationManager.Instance;

    [ObservableProperty] private bool _isReportShown;

    public string Server => entry.Server;
    public string Number => entry.Number;
    public string TimeText => entry.Time.ToLocalTime().ToString("g");
    public bool IsProblem => entry.Outcome is JoinOutcome.Failed or JoinOutcome.Crashed;

    public string OutcomeText => entry.Outcome switch
    {
        JoinOutcome.Failed => _loc.GetString("gantry-history-failed", ("code", entry.Code ?? "")),
        _ => _loc.GetString($"gantry-history-{entry.Outcome.ToString().ToLowerInvariant()}", ("minutes", entry.PlayedSeconds / 60))
    };

    public string Report => entry.Report ?? "";
    public bool HasReport => entry.Report != null;

    // Several rows have this button, so its name says which one it is.
    public string ShowName => _loc.GetString("gantry-history-show-name", ("number", Number));

    public void ToggleReport() => IsReportShown = !IsReportShown;
}
