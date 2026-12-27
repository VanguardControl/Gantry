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
    /// <summary>How many places for a gamepad there are, whether something is plugged in or not.</summary>
    int Places { get; }

    /// <summary>Sets both motors of the gamepad at this place, from 0 to 65535.</summary>
    /// <returns>False if there is none.</returns>
    bool Rumble(int place, ushort strength);
}

/// <summary>Rumble of ordinary gamepads. All of them that are plugged in get the same.</summary>
public sealed class GamepadDevice : VibratingDevice
{
    /// <summary>For this many milliseconds a stop fails if a gamepad that shook is gone. Then it only waits in the background.</summary>
    internal const long GoneTime = 3000;

    private static readonly TimeSpan LookAgainTime = TimeSpan.FromSeconds(1);

    private readonly IGamepads _gamepads;
    private readonly Func<long> _clock;
    private readonly Timer _comeBack;
    private readonly Lock _lock = new();

    // The places that took a strength and no zero since then. Only they need a stop.
    private readonly bool[] _shakes;
    private long? _goneSince;
    private bool _isStopping;

    /// <param name="clock">Milliseconds. Tests have their own.</param>
    public GamepadDevice(IGamepads? gamepads = null, Func<long>? clock = null)
    {
        _gamepads = gamepads ?? new XInputGamepads();
        _clock = clock ?? (() => Environment.TickCount64);
        _shakes = new bool[_gamepads.Places];
        _comeBack = new Timer(_ => StopThoseThatCameBack());
    }

    public override string Id => "gamepad";
    public override bool IsAdult => false;

    protected override Task<IReadOnlyList<string>> FindAsync(CancellationToken cancel)
    {
        lock (_lock)
        {
            // Zero is what they do anyway.
            return Task.FromResult<IReadOnlyList<string>>(
                Enumerable.Range(0, _shakes.Length).Where(StopOne).Select(i => $"#{i + 1}").ToList());
        }
    }

    protected override Task VibrateAsync(int strength, TimeSpan length, CancellationToken cancel)
    {
        lock (_lock)
        {
            if (strength == 0)
                StopAll();
            else
                Shake((ushort)ToSteps(strength, ushort.MaxValue));
        }

        return Task.CompletedTask;
    }

    private void Shake(ushort strength)
    {
        (_isStopping, _goneSince) = (false, null);
        var found = false;
        for (var i = 0; i < _shakes.Length; i++)
        {
            if (!_gamepads.Rumble(i, strength))
                continue;

            _shakes[i] = true;
            found = true;
        }

        if (!found)
            throw new DeviceMissingException("No gamepad");
    }

    private bool StopOne(int place)
    {
        if (!_gamepads.Rumble(place, 0))
            return false;

        _shakes[place] = false;
        return true;
    }

    private void StopAll()
    {
        _isStopping = true;
        for (var i = 0; i < _shakes.Length; i++)
        {
            if (_shakes[i])
                StopOne(i);
        }

        if (!_shakes.Contains(true))
        {
            _goneSince = null;
            return;
        }

        // Unplugged, or its battery is empty. If it comes back, it may go on shaking.
        _comeBack.Change(LookAgainTime, LookAgainTime);
        _goneSince ??= _clock();
        if (_clock() - _goneSince < GoneTime)
            throw new DeviceMissingException("A gamepad that shook is gone");
    }

    private void StopThoseThatCameBack()
    {
        lock (_lock)
        {
            for (var i = 0; i < _shakes.Length && _isStopping; i++)
            {
                if (_shakes[i])
                    StopOne(i);
            }

            // A new effect has its own stop.
            if (!_isStopping || !_shakes.Contains(true))
                _comeBack.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }
    }

    public override void Dispose()
    {
        base.Dispose();
        _comeBack.Dispose();
    }
}

/// <summary>Gamepads that Windows knows through XInput, which is most of them. Elsewhere there are none.</summary>
internal sealed class XInputGamepads : IGamepads
{
    // XInput has four.
    public int Places => 4;

    public bool Rumble(int place, ushort strength)
    {
        if (!OperatingSystem.IsWindows())
            return false;

        var vibration = new Vibration { Left = strength, Right = strength };
        return XInputSetState((uint)place, ref vibration) == 0;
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
