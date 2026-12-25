// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using SS14.Launcher.Models.Checks;

namespace SS14.Launcher.Models.ServerStatus;

public enum WatchState
{
    /// <summary>Not asked yet.</summary>
    Unknown,
    Online,
    Silent
}

/// <summary>
/// Remembers how one server answered while Gantry was open: since when it is silent, why, and what is new when it is back.
/// </summary>
/// <param name="now">The time.</param>
/// <param name="roll">A random number from 0 to 1.</param>
public sealed class ServerWatch(Func<DateTimeOffset> now, Func<double> roll)
{
    private static readonly TimeSpan BackIsNews = TimeSpan.FromMinutes(30);

    private int _failures;
    private int? _round;
    private DateTimeOffset? _backSince;

    public WatchState State { get; private set; }

    /// <summary>When the server last answered. Null if it hasn't yet.</summary>
    public DateTimeOffset? LastAnswer { get; private set; }

    /// <summary>When the first question without an answer was asked. Null while the server answers.</summary>
    public DateTimeOffset? SilentSince { get; private set; }

    /// <summary>What the last question ran into. Null while the server answers.</summary>
    public WebResult? Reason { get; private set; }

    /// <summary>When the server came back, for as long as that is news.</summary>
    public DateTimeOffset? BackSince => State == WatchState.Online && now() - _backSince < BackIsNews ? _backSince : null;

    /// <summary>Whether another round runs than before the silence. Null if we don't know.</summary>
    public bool? HasNewRound { get; private set; }

    public void NoteAnswer(int? round)
    {
        if (State == WatchState.Silent && LastAnswer != null)
        {
            _backSince = now();
            HasNewRound = _round == null || round == null ? null : _round != round;
        }

        State = WatchState.Online;
        LastAnswer = now();
        SilentSince = null;
        Reason = null;
        _failures = 0;
        _round = round;
    }

    public void NoteFailure(WebResult reason)
    {
        _failures++;
        SilentSince ??= now();
        Reason = reason;

        // One lost question happens. The next one follows soon and decides.
        if (State != WatchState.Online || _failures > 1)
            State = WatchState.Silent;
    }

    /// <summary>
    /// The time until the next question. It has a random part, so that not all launchers ask in the same second when the server is back.
    /// </summary>
    public TimeSpan GetPause(bool isMinimized)
    {
        var seconds = State switch
        {
            WatchState.Online when _failures > 0 => 5,
            WatchState.Silent => (now() - SilentSince!.Value).TotalMinutes switch
            {
                < 10 => 30,
                < 60 => 60,
                _ => 300
            },
            _ => 60
        };

        if (isMinimized)
            seconds = Math.Max(seconds, 300);

        return TimeSpan.FromSeconds(seconds * (1 + roll() / 2));
    }
}
