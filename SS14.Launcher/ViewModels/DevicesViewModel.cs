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
    private readonly Func<Action, StopKeyChoice, StopKey?> _makeKey;
    private StopKey? _key;
    private DeviceAction _action;

    /// <param name="makeKey">Tests replace this, so that they don't take the key from the whole system.</param>
    public DevicesViewModel(DeviceSettings settings, Func<Action, StopKeyChoice, StopKey?>? makeKey = null, Func<DateTimeOffset>? now = null)
    {
        _settings = settings;
        _makeKey = makeKey ?? ((pressed, key) => new StopKey(pressed, key));
        Control = new DeviceControl(settings, [new TestDevice()], () => _key?.Works == true, now);
        Control.Changed += () => Dispatcher.UIThread.Post(Refresh);
        Actions = Enum.GetValues<DeviceAction>().Select(a => new DeviceActionChoice(a, NameOf(a))).ToList();
        StopKeys = Enum.GetValues<StopKeyChoice>().Select(k => new StopKeyOption(k, NameOf(k))).ToList();
        Events = DeviceEvents.All.Select(e => new DeviceEventChoice(e, NameOf(e))).ToList();
        _event = Events[0];
        _effect = Actions[0];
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
                _key ??= _makeKey(Control.StopAll, _settings.StopKey);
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
    public string StopKeyText => _loc.GetString(
        _key?.Works == true ? "gantry-devices-stop-key" : "gantry-devices-no-stop-key", ("key", NameOf(_settings.StopKey)));

    public IReadOnlyList<StopKeyOption> StopKeys { get; }

    public StopKeyOption? ChosenStopKey
    {
        get => StopKeys.First(k => k.Key == _settings.StopKey);
        set
        {
            if (value == null || value.Key == _settings.StopKey)
                return;

            // For a moment no key works, so nothing may be running.
            Control.StopAll();
            _settings.SetStopKey(value.Key);
            if (IsOn)
            {
                _key?.Dispose();
                _key = _makeKey(Control.StopAll, value.Key);
            }

            Refresh();
        }
    }

    private string NameOf(StopKeyChoice key) => _loc.GetString($"gantry-devices-key-{key.ToString().ToLowerInvariant()}");

    // ---- What drives what ----

    private DeviceEventChoice _event;
    private DeviceActionChoice _effect;

    public IReadOnlyList<DeviceEventChoice> Events { get; }

    /// <summary>Only the test device for now.</summary>
    public IReadOnlyList<string> DeviceNames => [_loc.GetString("gantry-devices-test-device")];

    public string? ChosenDevice
    {
        get => DeviceNames[0];
        set { }
    }

    public DeviceEventChoice? ChosenEvent
    {
        get => _event;
        set => _event = value ?? _event;
    }

    public DeviceActionChoice? ChosenEffect
    {
        get => _effect;
        set => _effect = value ?? _effect;
    }

    public void Connect()
    {
        _settings.Connect(new DeviceConnection(_event.Kind, Device, _effect.Action), true);
        Refresh();
    }

    internal void Disconnect(DeviceConnection connection)
    {
        _settings.Connect(connection, false);
        Refresh();
    }

    public IReadOnlyList<DeviceConnectionRow> Connections => _settings.Connections.Select(c =>
    {
        var text = _loc.GetString("gantry-devices-connection", ("event", NameOf(c.Kind)), ("device", DeviceNames[0]), ("effect", NameOf(c.Action)));
        return new DeviceConnectionRow(this, c, text, _loc.GetString("gantry-devices-disconnect-name", ("connection", text)));
    }).ToList();

    public bool HasConnections => _settings.Connections.Count > 0;

    // The file can have one of a newer version.
    private string NameOf(string kind) => _loc.TryGetString($"gantry-devices-event-{kind.Replace('_', '-')}") ?? kind;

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

public sealed record StopKeyOption(StopKeyChoice Key, string Name)
{
    public override string ToString() => Name;
}

public sealed record DeviceEventChoice(string Kind, string Name)
{
    public override string ToString() => Name;
}

/// <param name="ButtonName">For screen readers, because every row has the same button.</param>
public sealed record DeviceConnectionRow(DevicesViewModel Page, DeviceConnection Connection, string Text, string ButtonName)
{
    public void Disconnect() => Page.Disconnect(Connection);
}

public sealed record DeviceActionChoice(DeviceAction Action, string Name)
{
    public override string ToString() => Name;
}
