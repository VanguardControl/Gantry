// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace SS14.Launcher.Models.Devices;

/// <summary>
/// What the player set, in a file on this PC. Only the page changes it. There is no way from the game or a server to here.
/// </summary>
public sealed class DeviceSettings(string path)
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    private sealed record Saved(bool ShocksAllowed, IReadOnlyDictionary<string, DeviceLimits?>? Limits, IReadOnlyList<DeviceConnection?>? Connections, StopKeyChoice? StopKey = null, bool AdultDevices = false,
        IReadOnlyDictionary<string, string?>? Addresses = null);

    // Never changed, only replaced, because the page and the messages of the game use them at the same time.
    private volatile ImmutableDictionary<string, DeviceLimits> _limits = ImmutableDictionary<string, DeviceLimits>.Empty;
    private volatile ImmutableList<DeviceConnection> _connections = [];
    private volatile ImmutableDictionary<string, string> _addresses = ImmutableDictionary<string, string>.Empty;

    private readonly string _usedPath = path + ".used";
    private readonly Lock _usedLock = new();
    private Task _usedSaved = Task.CompletedTask;
    private volatile bool _isOn;

    /// <summary>The player changed something, or switched devices on or off. On the thread that did it.</summary>
    public event Action? Changed;

    /// <summary>Whether the last change couldn't be written to the file. It counts all the same, until Gantry is started again.</summary>
    public bool IsUnsaved { get; private set; }

    /// <summary>Off at every start of Gantry, so that nothing reacts before the player has thought of it.</summary>
    public bool IsOn
    {
        get => _isOn;
        set
        {
            _isOn = value;
            Changed?.Invoke();
        }
    }

    public bool ShocksAllowed { get; private set; }

    /// <summary>Whether devices that are only for adults can be used.</summary>
    public bool AdultDevices { get; private set; }
    public StopKeyChoice StopKey { get; private set; } = StopKeyChoice.Pause;
    public IReadOnlyList<DeviceConnection> Connections => _connections;

    /// <summary>A file that is damaged or missing means that everything is off.</summary>
    public void Load()
    {
        Saved? saved = null;
        try
        {
            saved = JsonSerializer.Deserialize<Saved>(File.ReadAllBytes(path), Options);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
        }

        ShocksAllowed = saved?.ShocksAllowed == true;
        AdultDevices = saved?.AdultDevices == true;
        StopKey = saved?.StopKey is { } key && Enum.IsDefined(key) ? key : StopKeyChoice.Pause;
        _limits = (saved?.Limits ?? ImmutableDictionary<string, DeviceLimits?>.Empty).Where(l => l.Value != null).ToImmutableDictionary(l => l.Key, l => l.Value!);
        _addresses = (saved?.Addresses ?? ImmutableDictionary<string, string?>.Empty).Where(a => a.Value != null).ToImmutableDictionary(a => a.Key, a => a.Value!);
        _connections = [.. (saved?.Connections ?? []).OfType<DeviceConnection>().Where(c => c is { Kind: not null, Device: not null }).Distinct()];
    }

    private void Save()
    {
        try
        {
            Write(path, new Saved(ShocksAllowed, _limits!, _connections, StopKey, AdultDevices, _addresses!));
            IsUnsaved = false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            IsUnsaved = true;
        }

        Changed?.Invoke();
    }

    private static void Write<T>(string target, T content)
    {
        var temp = target + ".new";
        File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(content, Options));
        File.Move(temp, target, overwrite: true);
    }

    // ---- The last hour ----

    /// <summary>What the devices did before the last restart. Null if the file is there and can't be read, so nobody knows.</summary>
    public IReadOnlyList<DeviceUse>? LoadUsed()
    {
        try
        {
            if (!File.Exists(_usedPath))
                return [];

            return JsonSerializer.Deserialize<List<DeviceUse?>>(File.ReadAllBytes(_usedPath), Options) is { } used && used.All(u => u is { Device: not null })
                ? used.OfType<DeviceUse>().ToList()
                : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>Writes it on another thread, because the one that stops devices must not wait for a disk.</summary>
    public void SaveUsed(IReadOnlyList<DeviceUse> used)
    {
        lock (_usedLock)
        {
            _usedSaved = _usedSaved.ContinueWith(_ =>
            {
                try
                {
                    // Nothing in the last hour, so no file says that there ever was a device.
                    if (used.Count == 0)
                        File.Delete(_usedPath);
                    else
                        Write(_usedPath, used);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    IsUnsaved = true;
                }
            }, TaskScheduler.Default);
        }
    }

    public void WaitUntilSaved(TimeSpan limit)
    {
        Task saved;
        lock (_usedLock)
        {
            saved = _usedSaved;
        }

        saved.Wait(limit);
    }

    private static string Key(string device, DeviceAction action) => $"{device}/{action}";

    public DeviceLimits GetLimits(string device, DeviceAction action) => _limits.GetValueOrDefault(Key(device, action), new DeviceLimits()).Sane(action);

    public void SetLimits(string device, DeviceAction action, DeviceLimits limits)
    {
        _limits = _limits.SetItem(Key(device, action), limits.Sane(action));
        Save();
    }

    /// <summary>Where the program is that drives a device, as the player typed it in. Null if nothing was typed in.</summary>
    public string? GetAddress(string device) => _addresses.GetValueOrDefault(device);

    public void SetAddress(string device, string address)
    {
        _addresses = _addresses.SetItem(device, address);
        Save();
    }

    public void SetStopKey(StopKeyChoice key)
    {
        StopKey = key;
        Save();
    }

    public void AllowShocks(bool allowed)
    {
        ShocksAllowed = allowed;
        Save();
    }

    public void AllowAdultDevices(bool allowed)
    {
        AdultDevices = allowed;
        Save();
    }

    public void Connect(DeviceConnection connection, bool isConnected)
    {
        var others = _connections.Remove(connection);
        _connections = isConnected ? others.Add(connection) : others;
        Save();
    }
}
