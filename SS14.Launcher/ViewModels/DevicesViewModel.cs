// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Threading;
using SS14.Launcher.Localization;
using SS14.Launcher.Models.Devices;

namespace SS14.Launcher.ViewModels;

/// <summary>The page for devices that react to the game. For now with the test device only.</summary>
public sealed class DevicesViewModel : ViewModelBase
{
    private const string Device = "test";

    private readonly LocalizationManager _loc = LocalizationManager.Instance;
    private readonly DeviceSettings _settings;
    private readonly Func<Action, StopKey?> _makeKey;
    private StopKey? _key;
    private DeviceAction _action;

    /// <param name="makeKey">Tests replace this, so that they don't take the key from the whole system.</param>
    public DevicesViewModel(DeviceSettings settings, Func<Action, StopKey?>? makeKey = null, Func<DateTimeOffset>? now = null)
    {
        _settings = settings;
        _makeKey = makeKey ?? (pressed => new StopKey(pressed));
        Control = new DeviceControl(settings, [new TestDevice()], () => _key?.Works == true, now);
        Control.Changed += () => Dispatcher.UIThread.Post(Refresh);
        Actions = Enum.GetValues<DeviceAction>().Select(a => new DeviceActionChoice(a, NameOf(a))).ToList();
    }

    public DeviceControl Control { get; }

    private void Refresh() => OnPropertyChanged(string.Empty);

    private string NameOf(DeviceAction action) => _loc.GetString($"gantry-devices-action-{action.ToString().ToLowerInvariant()}");

    // ---- On, off and stop ----

    public bool IsOn
    {
        get => _settings.IsOn;
        set
        {
            _settings.IsOn = value;
            if (value)
            {
                _key ??= _makeKey(Control.StopAll);
            }
            else
            {
                Control.StopAll();
                Control.Resume();
                _key?.Dispose();
                _key = null;
            }

            Refresh();
        }
    }

    public bool IsStopped => Control.IsStopped;
    public bool CanStop => IsOn && !IsStopped;
    public string StopKeyText => _loc.GetString(_key?.Works == true ? "gantry-devices-stop-key" : "gantry-devices-no-stop-key");

    public void Stop() => Control.StopAll();
    public void Resume() => Control.Resume();

    // ---- Limits ----

    public IReadOnlyList<DeviceActionChoice> Actions { get; }

    public DeviceActionChoice? Action
    {
        get => Actions.First(a => a.Action == _action);
        set
        {
            if (value == null)
                return;

            _action = value.Action;
            Refresh();
        }
    }

    public bool IsShock => _action == DeviceAction.Shock;

    public bool ShocksAllowed
    {
        get => _settings.ShocksAllowed;
        set
        {
            _settings.AllowShocks(value);
            Refresh();
        }
    }

    private DeviceLimits Limits
    {
        get => _settings.GetLimits(Device, _action);
        set
        {
            _settings.SetLimits(Device, _action, value);
            Refresh();
        }
    }

    public double Strength
    {
        get => Limits.Strength;
        set => Limits = Limits with { Strength = (int)Math.Round(value) };
    }

    // Two sliders, because one with a changing end would write its own value into the limit when the player picks another kind.
    public double Seconds
    {
        get => IsShock ? 0 : Limits.Seconds;
        set
        {
            if (!IsShock)
                Limits = Limits with { Seconds = Math.Round(value, 1) };
        }
    }

    public double ShockSeconds
    {
        get => IsShock ? Limits.Seconds : 0;
        set
        {
            if (IsShock)
                Limits = Limits with { Seconds = Math.Round(value, 1) };
        }
    }

    public double Pause
    {
        get => Limits.Pause;
        set => Limits = Limits with { Pause = Math.Round(value, 1) };
    }

    public double PerHour
    {
        get => Limits.SecondsPerHour;
        set => Limits = Limits with { SecondsPerHour = Math.Round(value) };
    }

    public string StrengthText => _loc.GetString("gantry-devices-strength", ("percent", Limits.Strength));
    public string SecondsText => _loc.GetString("gantry-devices-seconds", ("seconds", Limits.Seconds));
    public string PauseText => _loc.GetString("gantry-devices-pause", ("seconds", Limits.Pause));
    public string PerHourText => _loc.GetString("gantry-devices-per-hour", ("seconds", Limits.SecondsPerHour));

    // ---- Trying it ----

    /// <summary>Asks for the full strength, to show what the limits make of it.</summary>
    public void TryIt() => Control.Try(Device, _action, 100);

    public IReadOnlyList<string> Notes => Control.Notes.Take(20).Select(Describe).ToList();
    public bool HasNotes => Notes.Count > 0;

    private string Describe(DeviceNote note)
    {
        var what = $"{note.Time.ToLocalTime():T}  {NameOf(note.Action)}";
        return note.Answer == DeviceAnswer.Ran
            ? _loc.GetString("gantry-devices-note-ran", ("what", what), ("asked", note.Asked), ("strength", note.Strength), ("seconds", Math.Round(note.Seconds, 1)))
            : $"{what}: {_loc.GetString($"gantry-devices-note-{note.Answer.ToString().ToLowerInvariant()}")}";
    }
}

public sealed record DeviceActionChoice(DeviceAction Action, string Name)
{
    public override string ToString() => Name;
}
