// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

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

    /// <summary>Off at every start of Gantry, so that nothing reacts before the player has thought of it.</summary>
    public bool IsOn { get; set; }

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
        var temp = path + ".new";
        File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(new Saved(ShocksAllowed, _limits!, _connections, StopKey, AdultDevices, _addresses!), Options));
        File.Move(temp, path, overwrite: true);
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
