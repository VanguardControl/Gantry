// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using SS14.Launcher.Errors;
using SS14.Launcher.Localization;

namespace SS14.Launcher.ViewModels;

/// <summary>
/// The screen for a game that couldn't be started: what went wrong, what to try, and the code for staff.
/// </summary>
public sealed class FailedConnectionViewModel(
    MainWindowViewModel window,
    string title,
    string message,
    ErrorCode code,
    string codeText,
    Action? retry,
    ConnectionCheckViewModel? check = null,
    string? number = null) : ViewModelBase
{
    public string Title => title;
    public string Headline => GetHeadline(code, LocalizationManager.Instance);

    // Empty if there is nothing to add to the headline.
    public string Message => message.Trim();
    public string Hint => ErrorHints.Get(code, LocalizationManager.Instance) ?? "";
    public string CodeText => number == null ? codeText : $"{codeText}\n{LocalizationManager.Instance.GetString("gantry-failed-number", ("number", number))}".Trim();

    /// <summary>Null if there is no server to test, such as for a file.</summary>
    public ConnectionCheckViewModel? Check => check;

    // A server that doesn't run Lupine won't run it a moment later either.
    public bool CanRetry => retry != null && code != ErrorCodes.LupNotLupine;

    /// <summary>The headline for this exact code, else the one for its area, else a general one.</summary>
    internal static string GetHeadline(ErrorCode code, LocalizationManager loc)
    {
        var area = $"gantry-failed-{code.Area.ToLowerInvariant()}";
        return loc.TryGetString($"{area}-{code.Number:D3}")
               ?? loc.TryGetString(area)
               ?? loc.GetString("gantry-failed-other");
    }

    public void TryAgain()
    {
        window.FailedConnection = null;
        retry?.Invoke();
    }

    public void Back()
    {
        window.FailedConnection = null;
    }
}
