// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Avalonia.Threading;
using SS14.Launcher.Localization;
using SS14.Launcher.Models.Devices;

namespace SS14.Launcher.ViewModels;

/// <summary>The page for devices that react to the game.</summary>
public sealed class DevicesViewModel : ViewModelBase
{
    // Intiface usually runs next to Gantry.
    private const string ThisPc = "127.0.0.1";

    // Some look over the air for what is switched on.
    private static readonly TimeSpan LookTime = TimeSpan.FromSeconds(12);

    private readonly LocalizationManager _loc = LocalizationManager.Instance;
    private readonly DeviceSettings _settings;
    private readonly Func<Action, StopKeyChoice, StopKey?> _makeKey;
    private StopKey? _key;
    private StopKeyChoice _keyInUse;
    private DeviceAction _action;
    private DeviceChoice _device;

    /// <param name="makeKey">Tests replace this, so that they don't take the key from the whole system.</param>
    /// <param name="devices">Tests replace this, so that nothing on the desk begins to shake.</param>
    public DevicesViewModel(
        DeviceSettings settings, Func<Action, StopKeyChoice, StopKey?>? makeKey = null, Func<DateTimeOffset>? now = null, IReadOnlyList<IDevice>? devices = null)
    {
        devices ??= [new TestDevice(), new GamepadDevice(), new LovenseDevice(() => settings.GetAddress("lovense")),
            new IntifaceDevice(() => settings.GetAddress("intiface") ?? ThisPc)];
        _settings = settings;
        _makeKey = makeKey ?? ((pressed, key) => new StopKey(pressed, key));
        Control = new DeviceControl(settings, devices, () => _key?.Works == true, now);
        Control.Changed += () => Dispatcher.UIThread.Post(Refresh);
        _allDevices = devices.Select(d => new DeviceChoice(
            d, _loc.GetString($"gantry-devices-device-{d.Id}"), d.Actions.Select(a => new DeviceActionChoice(a, NameOf(a))).ToList())).ToList();
        _device = _allDevices[0];
        StopKeys = Enum.GetValues<StopKeyChoice>().Select(k => new StopKeyOption(k, NameOf(k))).ToList();
        Events = DeviceEvents.All.Select(e => new DeviceEventChoice(e, NameOf(e))).ToList();
        _event = Events[0];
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
                if (_key == null)
                    TakeKey();
            }
            else
            {
                Control.StopAll();
                Control.Resume();
                LetGo(_ => true);
                _key?.Dispose();
                _key = null;
            }

            Refresh();
        }
    }

    public bool IsStopped => Control.IsStopped;
    public bool CanStop => IsOn && !IsStopped;
    public string StopKeyText => _loc.GetString(
        _key?.Works == true ? "gantry-devices-stop-key" : "gantry-devices-no-stop-key", ("key", NameOf(_key == null ? _settings.StopKey : _keyInUse)));

    // The one that Gantry has asked Windows for, which is what the page has to name.
    private void TakeKey()
    {
        _keyInUse = _settings.StopKey;
        _key = _makeKey(Control.StopAll, _keyInUse);
    }

    /// <summary>Another copy of Gantry uses the devices, so this one can only use the test device.</summary>
    public bool IsOtherCopy => IsOn && !_settings.IsClaimed;

    /// <summary>The file couldn't be written, so the last change is gone after a restart.</summary>
    public bool IsUnsaved => _settings.IsUnsaved;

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
                TakeKey();
            }

            Refresh();
        }
    }

    private string NameOf(StopKeyChoice key) => _loc.GetString($"gantry-devices-key-{key.ToString().ToLowerInvariant()}");

    // ---- What drives what ----

    private DeviceEventChoice _event;

    public IReadOnlyList<DeviceEventChoice> Events { get; }

    private readonly IReadOnlyList<DeviceChoice> _allDevices;
    private IReadOnlyList<DeviceChoice>? _shown;

    /// <summary>The same list until the switch changes, or the box would lose what is chosen.</summary>
    public IReadOnlyList<DeviceChoice> Devices => _shown ??= _allDevices.Where(d => !d.Device.IsAdult || AdultDevices).ToList();

    public bool AdultDevices
    {
        get => _settings.AdultDevices;
        set
        {
            _settings.AllowAdultDevices(value);
            if (!value)
                LetGo(d => d.IsAdult);
            _shown = null;
            if (!value && _device.Device.IsAdult)
                ChosenDevice = _allDevices[0];
            Refresh();
        }
    }

    private void LetGo(Func<IDevice, bool> which)
    {
        foreach (var device in _allDevices.Select(d => d.Device).Where(which).OfType<VibratingDevice>())
        {
            device.LetGo();
        }
    }

    public bool HasAddress => _device.Device.IsAdult;

    public string Address
    {
        get => _settings.GetAddress(_device.Device.Id) ?? (_device.Device is IntifaceDevice ? ThisPc : "");
        set
        {
            // The box asks when it loses focus, so half of an address never gets here.
            if (HasAddress && value != Address)
            {
                // What runs was started at the old address and has to be stopped there.
                Control.StopDevice(_device.Device.Id);
                (_device.Device as VibratingDevice)?.LetGo();
                _settings.SetAddress(_device.Device.Id, value);
                _found = "";
            }

            Refresh();
        }
    }

    public string AddressHint => HasAddress ? _loc.GetString($"gantry-devices-device-{_device.Device.Id}-address") : "";
    public bool IsAddressWrong => HasAddress && Address.Length > 0 && HomeAddress.Read(Address, 1) == null;

    /// <summary>The device that the rest of the page is about.</summary>
    public DeviceChoice? ChosenDevice
    {
        get => _device;
        set
        {
            if (value == null || value == _device)
                return;

            _device = value;
            _found = "";
            if (_device.Actions.All(a => a.Action != _action))
                _action = _device.Actions[0].Action;
            Refresh();
        }
    }

    public string DeviceDescription => _loc.GetString($"gantry-devices-device-{_device.Device.Id}-desc");

    // ---- Looking for it ----

    private string _found = "";
    private bool _isLooking;

    public bool CanLook => _device.Device is VibratingDevice && !_isLooking && !IsOtherCopy;
    public bool HasFound => _found.Length > 0;
    public string FoundText => _found;

    public async void Look()
    {
        if (_device.Device is not VibratingDevice device || _isLooking || IsOtherCopy)
            return;

        _isLooking = true;
        _found = _loc.GetString("gantry-devices-looking");
        Refresh();
        string found;
        try
        {
            using var limit = new CancellationTokenSource(LookTime);
            var names = await device.LookAsync(limit.Token);
            found = names.Count == 0 ? _loc.GetString("gantry-devices-found-none") : _loc.GetString("gantry-devices-found", ("names", string.Join(", ", names)));
        }
        catch (DeviceNotSafeException)
        {
            found = _loc.GetString("gantry-devices-note-notsafe");
        }
        catch (Exception)
        {
            // A driver can throw anything, and the log has nothing to do with it.
            found = _loc.GetString($"gantry-devices-device-{device.Id}-missing");
        }

        _isLooking = false;
        if (_device.Device == device)
            _found = found;
        Refresh();
    }

    public DeviceEventChoice? ChosenEvent
    {
        get => _event;
        set => _event = value ?? _event;
    }

    public void Connect()
    {
        _settings.Connect(new DeviceConnection(_event.Kind, _device.Device.Id, _action), true);
        Refresh();
    }

    internal void Disconnect(DeviceConnection connection)
    {
        _settings.Connect(connection, false);
        Refresh();
    }

    public IReadOnlyList<DeviceConnectionRow> Connections => _settings.Connections.Select(c =>
    {
        var text = _loc.GetString("gantry-devices-connection", ("event", NameOf(c.Kind)), ("device", NameOfDevice(c.Device)), ("effect", NameOf(c.Action)));
        return new DeviceConnectionRow(this, c, text, _loc.GetString("gantry-devices-disconnect-name", ("connection", text)));
    }).ToList();

    private string NameOfDevice(string id) => _allDevices.FirstOrDefault(d => d.Device.Id == id)?.Name ?? id;

    public bool HasConnections => _settings.Connections.Count > 0;

    // The file can have one of a newer version.
    private string NameOf(string kind) => _loc.TryGetString($"gantry-devices-event-{kind.Replace('_', '-')}") ?? kind;

    public void Stop() => Control.StopAll();
    public void Resume() => Control.Resume();

    // ---- Limits ----

    public IReadOnlyList<DeviceActionChoice> Actions => _device.Actions;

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
        get => _settings.GetLimits(_device.Device.Id, _action);
        set
        {
            _settings.SetLimits(_device.Device.Id, _action, value);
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
    public void TryIt() => Control.Try(_device.Device.Id, _action, 100);

    public IReadOnlyList<string> Notes => Control.Notes.Take(20).Select(Describe).ToList();
    public bool HasNotes => Notes.Count > 0;

    private string Describe(DeviceNote note)
    {
        var what = $"{note.Time.ToLocalTime():T}  {NameOfDevice(note.Device)}, {NameOf(note.Action)}";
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

/// <summary>A device with the effects that it has.</summary>
public sealed record DeviceChoice(IDevice Device, string Name, IReadOnlyList<DeviceActionChoice> Actions)
{
    public override string ToString() => Name;
}

public sealed record DeviceActionChoice(DeviceAction Action, string Name)
{
    public override string ToString() => Name;
}
