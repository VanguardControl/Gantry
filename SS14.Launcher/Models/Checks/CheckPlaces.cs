// SPDX-License-Identifier: AGPL-3.0-or-later

namespace SS14.Launcher.Models.Checks;

public enum PlaceState
{
    Fine,
    Problem,

    /// <summary>The check can't tell.</summary>
    Unknown
}

/// <summary>
/// The three places where the trouble can be: this PC with its network, the way after the router, and the server.
/// </summary>
public sealed record CheckPlaces(PlaceState Home, PlaceState Way, PlaceState Server)
{
    public static CheckPlaces Look(CheckResult result)
    {
        var verdict = CheckVerdicts.Decide(result);
        var lineIsGood = result.Line is { IsBad: false };

        // Whatever is good at the far end was good on the way there too.
        var home = verdict is CheckVerdict.NoNetwork or CheckVerdict.ClockWrong or CheckVerdict.BadHome ? PlaceState.Problem
            : lineIsGood || result.Router is { HasAnswer: true, IsBad: false } ? PlaceState.Fine
            : PlaceState.Unknown;

        var way = verdict is CheckVerdict.BadRoute or CheckVerdict.WrongAnswer ? PlaceState.Problem
            : lineIsGood && result.Port?.HasAnswer == true ? PlaceState.Fine
            : PlaceState.Unknown;

        var server = verdict is CheckVerdict.ServerFull or CheckVerdict.ServerBusy or CheckVerdict.ServerError ? PlaceState.Problem
            : lineIsGood && result is { Server.State: WebState.Good, Port.HasAnswer: true } ? PlaceState.Fine
            : PlaceState.Unknown;

        return new CheckPlaces(home, way, server);
    }
}
