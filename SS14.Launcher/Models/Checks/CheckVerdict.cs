// SPDX-License-Identifier: AGPL-3.0-or-later

using System;

namespace SS14.Launcher.Models.Checks;

/// <summary>
/// The one sentence a check ends with. The names are also what staff read in a copied result, so they stay as they are.
/// </summary>
public enum CheckVerdict
{
    /// <summary>Everything we could test answered.</summary>
    AllAnswered,

    NoNetwork,

    /// <summary>Neither the server nor the official services answered.</summary>
    NothingAnswers,

    /// <summary>No name could be looked up.</summary>
    NoNames,

    ServerFull,
    TooManyFromNetwork,
    TooManyTries,
    ClockWrong,
    ServerNameNotFound,

    /// <summary>Neither the server's web port nor its game port answered.</summary>
    ServerSilent,

    /// <summary>The server's web port answered with an error.</summary>
    ServerError,

    /// <summary>Something else answered in the server's place.</summary>
    WrongAnswer,

    /// <summary>Only the server's web port is silent.</summary>
    WebSilent,

    /// <summary>Only the game's port is silent.</summary>
    PortSilent,

    /// <summary>The game's port is silent, but a second port for the same kind of traffic answered.</summary>
    PortSilentOthersOpen,

    PortRefused,
    ServerBusy,
    AccountSilent,
    FilesCutOff,
    BadLine,

    /// <summary>Already the way to the player's own router is bad.</summary>
    BadHome,

    /// <summary>The line is bad, but not in the player's home.</summary>
    BadRoute,

    /// <summary>Too little could be tested to say anything.</summary>
    Unclear
}

public static class CheckVerdicts
{
    private static readonly TimeSpan ClockTolerance = TimeSpan.FromMinutes(5);
    private const double BusyAfterSeconds = 2;

    /// <summary>
    /// The first rule that fits, from what stops everything to what only slows things down.
    /// </summary>
    public static CheckVerdict Decide(CheckResult result)
    {
        var server = result.Server;
        var port = result.Port;
        var othersAnswer = result.Account?.HasAnswer == true || result.Hub?.HasAnswer == true;
        var serverAnswers = server?.HasAnswer == true || port?.HasAnswer == true;

        // The server said it itself, so there is nothing to guess.
        switch (port?.State)
        {
            case PortState.Full:
                return CheckVerdict.ServerFull;
            case PortState.TooManyFromNetwork:
                return CheckVerdict.TooManyFromNetwork;
            case PortState.TooManyTries:
                return CheckVerdict.TooManyTries;
        }

        // A clock that is off only matters if it broke something.
        if (result.ClockOff is { } off && off.Duration() > ClockTolerance && HasTlsProblem(result))
            return CheckVerdict.ClockWrong;

        if (!othersAnswer && !serverAnswers)
        {
            if (result.Account == null || result.Hub == null)
                return CheckVerdict.Unclear;

            if (result.Network is { IsConnected: false })
                return CheckVerdict.NoNetwork;

            return result.Account.State == WebState.NameNotFound && result.Hub.State == WebState.NameNotFound
                ? CheckVerdict.NoNames
                : CheckVerdict.NothingAnswers;
        }

        if (result.Name?.State == NameState.NotFound)
            return CheckVerdict.ServerNameNotFound;

        switch (server)
        {
            case null:
                return CheckVerdict.Unclear;
            case { State: WebState.HttpError }:
                return CheckVerdict.ServerError;
            case { State: WebState.WrongAnswer }:
                return CheckVerdict.WrongAnswer;
            case { HasAnswer: false }:
                return port?.HasAnswer == true ? CheckVerdict.WebSilent : CheckVerdict.ServerSilent;
        }

        switch (port)
        {
            case { State: PortState.Silent }:
                return port.SecondPort == true ? CheckVerdict.PortSilentOthersOpen : CheckVerdict.PortSilent;
            case { State: PortState.Refused }:
                return CheckVerdict.PortRefused;
            case { BusySeconds: >= BusyAfterSeconds }:
                return CheckVerdict.ServerBusy;
        }

        if (result.Account is { State: not WebState.Good })
            return CheckVerdict.AccountSilent;

        if (result.Files is { State: FilesState.CutOff or FilesState.Refused })
            return CheckVerdict.FilesCutOff;

        // The line to the server contains the way to the router, so that one comes first.
        if (result.Router is { IsBad: true })
            return CheckVerdict.BadHome;

        if (result.Line is { IsBad: true })
            return result.Router is { HasAnswer: true } ? CheckVerdict.BadRoute : CheckVerdict.BadLine;

        return port == null || result.Account == null ? CheckVerdict.Unclear : CheckVerdict.AllAnswered;
    }

    private static bool HasTlsProblem(CheckResult result)
    {
        return result.Account?.State == WebState.NoSecureConnection
               || result.Hub?.State == WebState.NoSecureConnection
               || result.Server?.State == WebState.NoSecureConnection;
    }
}
