// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Text.Json;

namespace SS14.Launcher.Models.Devices;

/// <summary>
/// Reads what the game sends, see DEVICES.md. It takes the kind, the strength and the cause, and nothing else, so there is no way to change a setting
/// with it.
/// </summary>
public static class DeviceMessage
{
    private const int MaxLength = 1000;
    private const int MaxKind = 40;

    /// <returns>False if the line isn't one of the messages. Then nothing happens.</returns>
    public static bool Handle(string line, DeviceControl control)
    {
        if (line.Length > MaxLength)
            return false;

        try
        {
            using var json = JsonDocument.Parse(line);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return false;

            if (root.TryGetProperty("alive", out var alive) && alive.ValueKind == JsonValueKind.True)
            {
                control.NoteAlive();
                return true;
            }

            if (root.TryGetProperty("gone", out var gone) && gone.ValueKind == JsonValueKind.True)
            {
                control.NoteGone();
                return true;
            }

            if (!root.TryGetProperty("event", out var kind) || kind.ValueKind != JsonValueKind.String || kind.GetString() is not { Length: > 0 and <= MaxKind } name
                || !root.TryGetProperty("strength", out var strength) || strength.ValueKind != JsonValueKind.Number || !strength.TryGetInt32(out var value))
            {
                return false;
            }

            // Whatever doesn't clearly say that it happened to the player's own character counts as another player's doing.
            var isOwn = root.TryGetProperty("cause", out var cause) && cause.ValueKind == JsonValueKind.String && cause.GetString() == "self";
            control.Handle(new GameEvent(name, value, isOwn ? EventCause.OwnCharacter : EventCause.OtherPlayer));
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
