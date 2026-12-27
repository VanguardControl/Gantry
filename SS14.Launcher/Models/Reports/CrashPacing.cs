// SPDX-License-Identifier: AGPL-3.0-or-later

using System;

namespace SS14.Launcher.Models.Reports;

public enum RejoinPlan
{
    /// <summary>There is nothing to join, because the player opened a file.</summary>
    None,

    /// <summary>Join again after a countdown that the player can stop.</summary>
    Countdown,

    /// <summary>The player doesn't want the countdown, so there is only a button.</summary>
    SwitchedOff,

    /// <summary>It crashed a short while ago too, so only the player's press joins again.</summary>
    OnlyButton,

    /// <summary>It had barely started, so the same would happen again. The player gets help to find the reason instead.</summary>
    TooEarly
}

/// <summary>Decides what happens after a crash, so that a game that keeps crashing isn't started over and over.</summary>
public sealed class CrashPacing(Func<DateTimeOffset> now)
{
    private static readonly TimeSpan Pause = TimeSpan.FromMinutes(10);

    public static readonly CrashPacing Shared = new(() => DateTimeOffset.UtcNow);

    private DateTimeOffset? _last;

    public RejoinPlan Note(GameEnd end, bool hasServer, bool isWanted = true)
    {
        var isSecond = now() - _last < Pause;
        _last = now();
        return !hasServer ? RejoinPlan.None
            : end.IsEarly ? RejoinPlan.TooEarly
            : isSecond ? RejoinPlan.OnlyButton
            : isWanted ? RejoinPlan.Countdown
            : RejoinPlan.SwitchedOff;
    }
}
