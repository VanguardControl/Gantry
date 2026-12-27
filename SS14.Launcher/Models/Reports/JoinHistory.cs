// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using Serilog;

namespace SS14.Launcher.Models.Reports;

[JsonConverter(typeof(JsonStringEnumConverter<JoinOutcome>))]
public enum JoinOutcome
{
    /// <summary>It got as far as a running game. What happened in there, only the game knows.</summary>
    Started,
    Ended,
    Crashed,
    Failed,
    Cancelled,

    /// <summary>No join, but a connection check that the player started.</summary>
    Checked
}

/// <summary>One try to join, or one connection check.</summary>
public sealed record JoinEntry
{
    public required string Number { get; init; }
    public required DateTimeOffset Time { get; init; }

    /// <summary>The address as it is, because this never leaves the PC.</summary>
    public required string Server { get; init; }

    public JoinOutcome Outcome { get; init; }

    /// <summary>The error code of a failed join.</summary>
    public string? Code { get; init; }

    public int PlayedSeconds { get; init; }

    /// <summary>What the player can read and copy about it: a crash report or a connection check.</summary>
    public string? Report { get; init; }
}

/// <summary>
/// The last tries to join, in one file on this PC. Nothing of it is ever sent.
/// </summary>
public sealed class JoinHistory(string path, Func<DateTimeOffset> now)
{
    internal const int MaxEntries = 100;
    internal static readonly TimeSpan MaxAge = TimeSpan.FromDays(30);

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault };

    private readonly Lock _lock = new();
    private List<JoinEntry>? _entries;

    public event Action? Changed;

    public static JoinHistory Create() => new(LauncherPaths.PathJoinHistory, () => DateTimeOffset.UtcNow);

    /// <summary>The newest first.</summary>
    public IReadOnlyList<JoinEntry> Entries
    {
        get
        {
            lock (_lock)
            {
                return Load().AsEnumerable().Reverse().ToList();
            }
        }
    }

    /// <summary>Adds an entry, or replaces the one with the same number.</summary>
    public void Note(JoinEntry entry)
    {
        lock (_lock)
        {
            var entries = Load();
            var index = entries.FindIndex(e => e.Number == entry.Number);
            if (index >= 0)
                entries[index] = entry;
            else
                entries.Add(entry);

            entries.RemoveAll(e => now() - e.Time > MaxAge);
            if (entries.Count > MaxEntries)
                entries.RemoveRange(0, entries.Count - MaxEntries);

            Save(entries);
        }

        Changed?.Invoke();
    }

    /// <summary>Changes an entry if it is still there.</summary>
    public void Update(string number, Func<JoinEntry, JoinEntry> change)
    {
        JoinEntry? entry;
        lock (_lock)
        {
            entry = Load().Find(e => e.Number == number);
        }

        if (entry != null)
            Note(change(entry));
    }

    public void Clear()
    {
        lock (_lock)
        {
            _entries = [];
            try
            {
                File.Delete(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Log.Warning(e, "Unable to delete the connection history");
                Save(_entries);
            }
        }

        Changed?.Invoke();
    }

    private List<JoinEntry> Load()
    {
        if (_entries != null)
            return _entries;

        try
        {
            _entries = JsonSerializer.Deserialize<List<JoinEntry>>(File.ReadAllBytes(path), Options)?.Where(e => e is { Number: not null, Server: not null }).ToList();
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            // It is only a convenience, so a damaged one starts over.
            Log.Warning(e, "Unable to read the connection history");
        }

        return _entries ??= [];
    }

    private void Save(List<JoinEntry> entries)
    {
        try
        {
            var temp = path + ".new";
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(entries, Options));
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Warning(e, "Unable to save the connection history");
        }
    }
}
