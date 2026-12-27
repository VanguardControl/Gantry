// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.Generic;
using SS14.Launcher.Models.Data;

namespace SS14.Launcher.Models;

/// <summary>
/// Settings of our client that players find in Gantry. An engine that doesn't have one of them ignores it.
/// </summary>
public static class GameSettings
{
    /// <summary>Enough to see that the game goes on, and it can still keep up with the server.</summary>
    internal const int BackgroundFrames = 30;

    /// <summary>
    /// The arguments for the game. Whatever is off is left out, so that what somebody set in the game itself stays.
    /// </summary>
    public static IEnumerable<string> GetArguments(DataManager cfg)
    {
        if (cfg.GetCVar(CVars.NightMode))
        {
            yield return "--cvar";
            yield return "lupine.night_mode=true";
        }

        if (cfg.GetCVar(CVars.SaveInBackground))
        {
            yield return "--cvar";
            yield return $"lupine.background_max_fps={BackgroundFrames}";
        }
    }
}
