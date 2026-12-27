// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace SS14.Launcher.Models.Devices;

public enum DeviceAction
{
    Vibrate,
    Beep,
    Shock
}

public enum EventCause
{
    /// <summary>Another player asked for it. That can never be a shock.</summary>
    OtherPlayer,

    /// <summary>It happened to the player's own character.</summary>
    OwnCharacter,

    /// <summary>The player tries it on the page.</summary>
    Test
}

/// <summary>Something that happened in the game.</summary>
/// <param name="Strength">From 0 to 100.</param>
public sealed record GameEvent(string Kind, int Strength, EventCause Cause);

/// <summary>What the game can tell. The page only offers these.</summary>
public static class DeviceEvents
{
    public static readonly IReadOnlyList<string> All = ["hull_hit", "shields_down", "ftl", "hurt", "electrocuted", "critical", "revived"];
}

/// <summary>Something that can vibrate, beep or shock. Only <see cref="DeviceControl"/> may call it, and no method may block.</summary>
public interface IDevice
{
    string Id { get; }
    IReadOnlyCollection<DeviceAction> Actions { get; }

    /// <summary>Whether a person can feel it. False for the test device.</summary>
    bool IsReal { get; }

    /// <summary>Whether it is only for adults. Then it has a switch of its own.</summary>
    bool IsAdult => false;

    /// <summary>Starts an effect that ends by itself after this time, also if nobody ever calls the device again.</summary>
    Task RunAsync(DeviceAction action, int strength, TimeSpan length, CancellationToken cancel);

    Task StopAsync(CancellationToken cancel);
}

/// <summary>Stands in for a device and only remembers what it was told.</summary>
public sealed class TestDevice : IDevice
{
    public string Id => "test";
    public IReadOnlyCollection<DeviceAction> Actions { get; } = Enum.GetValues<DeviceAction>();
    public bool IsReal => false;

    public Task RunAsync(DeviceAction action, int strength, TimeSpan length, CancellationToken cancel) => Task.CompletedTask;
    public Task StopAsync(CancellationToken cancel) => Task.CompletedTask;
}

/// <summary>The most that a device may do. Zero anywhere means that it does nothing.</summary>
/// <param name="Strength">From 0 to 100.</param>
/// <param name="Seconds">Of one effect.</param>
/// <param name="Pause">Seconds between the end of one effect and the next.</param>
/// <param name="SecondsPerHour">Of all effects together.</param>
public sealed record DeviceLimits(int Strength = 0, double Seconds = 0, double Pause = 0, double SecondsPerHour = 0)
{
    /// <summary>Whatever the player sets, a shock is never longer.</summary>
    public const double LongestShock = 1;

    public const double LongestEffect = 60;
    public const double ShortestPause = 0.5;
    public const double LongestPause = 120;

    public bool IsOff => Strength <= 0 || Seconds <= 0 || SecondsPerHour <= 0;

    /// <summary>Brings every number into the range that there is. A file can be damaged or changed by hand.</summary>
    public DeviceLimits Sane(DeviceAction action) => new(
        Math.Clamp(Strength, 0, 100),
        Clamp(Seconds, 0, action == DeviceAction.Shock ? LongestShock : LongestEffect),
        Clamp(Pause, ShortestPause, LongestPause),
        Clamp(SecondsPerHour, 0, 3600));

    private static double Clamp(double value, double min, double max) => double.IsFinite(value) ? Math.Clamp(value, min, max) : min;
}

/// <summary>Which event drives what.</summary>
public sealed record DeviceConnection(string Kind, string Device, DeviceAction Action);

public enum DeviceAnswer
{
    Ran,
    SwitchedOff,
    Stopped,
    GameIsGone,
    NotFromOthers,
    ShocksAreOff,
    NoStopKey,
    LimitIsZero,
    Pause,
    HourIsUsedUp,
    DeviceFailed,

    /// <summary>The device would answer, but nobody could be sure that it stops.</summary>
    NotSafe,

    /// <summary>The last stop didn't work yet, so there is nothing else for this device.</summary>
    StopFailed,

    /// <summary>Another copy of Gantry uses the devices.</summary>
    OtherCopy
}

/// <summary>That a device did something in the last hour. Without the reason.</summary>
public sealed record DeviceUse(string Device, DeviceAction Action, DateTimeOffset Start, DateTimeOffset End);

/// <summary>A line of the list of recent events.</summary>
public sealed record DeviceNote(DateTimeOffset Time, string Kind, string Device, DeviceAction Action, int Asked, int Strength, double Seconds, DeviceAnswer Answer);
