// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;

namespace SS14.Launcher.Models.Devices;

/// <summary>The gamepads of this PC. Tests have made-up ones.</summary>
public interface IGamepads
{
    /// <summary>Sets both motors of each gamepad, from 0 to 65535.</summary>
    /// <returns>How many gamepads there are.</returns>
    int Rumble(ushort strength);
}

/// <summary>Rumble of ordinary gamepads. All of them that are plugged in get the same.</summary>
public sealed class GamepadDevice(IGamepads? gamepads = null) : VibratingDevice
{
    private readonly IGamepads _gamepads = gamepads ?? new XInputGamepads();

    public override string Id => "gamepad";
    public override bool IsAdult => false;

    public override async Task<IReadOnlyList<string>> LookAsync(CancellationToken cancel)
    {
        // Zero is what they do anyway.
        var count = await Task.Run(() => _gamepads.Rumble(0), cancel);
        return Enumerable.Range(1, count).Select(i => $"#{i}").ToList();
    }

    // Asking for one that isn't there can take some milliseconds.
    protected override Task VibrateAsync(int strength, TimeSpan length, CancellationToken cancel) => Task.Run(() =>
    {
        // Also for a stop: one that reached no gamepad has stopped none.
        if (_gamepads.Rumble((ushort)ToSteps(strength, ushort.MaxValue)) == 0)
            throw new DeviceMissingException("No gamepad");
    }, cancel);
}

/// <summary>Gamepads that Windows knows through XInput, which is most of them. Elsewhere there are none.</summary>
internal sealed class XInputGamepads : IGamepads
{
    // XInput has four places.
    private const int Places = 4;

    public int Rumble(ushort strength)
    {
        if (!OperatingSystem.IsWindows())
            return 0;

        var found = 0;
        for (uint i = 0; i < Places; i++)
        {
            var vibration = new Vibration { Left = strength, Right = strength };
            if (XInputSetState(i, ref vibration) == 0)
                found++;
        }

        return found;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Vibration
    {
        public ushort Left;
        public ushort Right;
    }

    // Part of Windows since version 8.
    [SupportedOSPlatform("windows")]
    [DllImport("xinput1_4.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint XInputSetState(uint index, ref Vibration vibration);
}
