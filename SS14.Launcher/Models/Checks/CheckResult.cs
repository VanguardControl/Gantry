// SPDX-License-Identifier: AGPL-3.0-or-later

using System;

namespace SS14.Launcher.Models.Checks;

/// <summary>
/// What a connection check has measured so far. Null means not tested, or not yet. See CONNECTION_CHECK.md.
/// </summary>
public sealed record CheckResult
{
    public NetworkResult? Network { get; init; }

    /// <summary>The way to the player's own router. Null if there is none that we know of, or it can't be asked.</summary>
    public RouterResult? Router { get; init; }

    /// <summary>The lookup of the server's name.</summary>
    public NameResult? Name { get; init; }

    public WebResult? Account { get; init; }

    /// <summary>The official server list. It tells a problem with one address from one with all of them.</summary>
    public WebResult? Hub { get; init; }

    /// <summary>The server's web port, which Gantry needs before every join.</summary>
    public WebResult? Server { get; init; }

    public PortResult? Port { get; init; }
    public FilesResult? Files { get; init; }
    public LineResult? Line { get; init; }

    /// <summary>How far this PC's clock is ahead of the others. Null if nobody told us the time.</summary>
    public TimeSpan? ClockOff { get; init; }

    public bool IsFinished { get; init; }
}

/// <param name="IsConnected">What the system says. It can be wrong in both directions.</param>
/// <param name="HasVpn">Whether an adapter that looks like a VPN is up. Not whether it is at fault.</param>
/// <param name="IsWifi">Whether the way out is Wi-Fi. Null if we can't tell.</param>
public sealed record NetworkResult(bool IsConnected, bool HasVpn, bool? IsWifi = null);

/// <param name="Count">Pings sent.</param>
/// <param name="Lost">Pings without an answer. All of them say nothing, because many routers don't answer any.</param>
public sealed record RouterResult(int Count, int Lost, int MedianMilliseconds, int SlowestMilliseconds)
{
    public bool HasAnswer => Lost < Count;

    // A router is in the same home, so it usually answers within a few milliseconds. Few pings, so only clear cases count.
    public bool IsBad => HasAnswer && (Lost * 100 >= Count * 20 || MedianMilliseconds >= 100);
}

public enum NameState
{
    Found,
    NotFound,

    /// <summary>The address is a number already.</summary>
    NotNeeded
}

public sealed record NameResult(NameState State, bool HasIPv4 = false, bool HasIPv6 = false);

public enum WebState
{
    Good,

    /// <summary>Something answered, but with an error such as 502.</summary>
    HttpError,

    /// <summary>Something answered that is no game server, such as the login page of a hotel's network.</summary>
    WrongAnswer,
    NameNotFound,
    Refused,
    NoSecureConnection,
    TimedOut,
    Failed
}

/// <param name="Milliseconds">Until the answer. 0 if there was none.</param>
public sealed record WebResult(WebState State, int HttpStatus = 0, int Milliseconds = 0)
{
    /// <summary>Whether anything at all came back.</summary>
    public bool HasAnswer => State is WebState.Good or WebState.HttpError or WebState.WrongAnswer;
}

public enum PortState
{
    Answered,
    Full,
    TooManyFromNetwork,
    TooManyTries,

    /// <summary>The other side, or something on the way, said that nobody is listening.</summary>
    Refused,

    /// <summary>Nothing came back. That alone doesn't say why.</summary>
    Silent
}

/// <param name="Questions">How many were sent.</param>
/// <param name="WaitMinutes">For <see cref="PortState.TooManyTries"/>, if the server said how long.</param>
/// <param name="SecondPort">Whether a second port answered. Null if the server doesn't offer one to compare with.</param>
/// <param name="BusySeconds">How long the server's main thread has been stuck, if the server told us.</param>
public sealed record PortResult(PortState State, int Questions, int WaitMinutes = 0, bool? SecondPort = null, double? BusySeconds = null)
{
    public bool HasAnswer => State is not (PortState.Silent or PortState.Refused);
}

public enum FilesState
{
    Answered,

    /// <summary>The server doesn't have it at the usual address. It may be at another one.</summary>
    NotThere,

    /// <summary>The request came back with an error that doesn't come from a game server.</summary>
    Refused,

    /// <summary>The connection was cut or nothing came back, although other requests to the same address work.</summary>
    CutOff
}

public sealed record FilesResult(FilesState State, int HttpStatus = 0);

/// <param name="Count">Questions sent.</param>
/// <param name="Lost">Questions without an answer.</param>
/// <param name="ThroughGamePort">Whether this was the game's own way. If not, it was the web port, which hides lost packets.</param>
public sealed record LineResult(int Count, int Lost, int MedianMilliseconds, int SlowestMilliseconds, bool ThroughGamePort)
{
    // Few questions, so only clear cases count.
    public bool IsBad => Lost * 100 >= Count * 15 || MedianMilliseconds >= 800 || SlowestMilliseconds >= 2500;
}
