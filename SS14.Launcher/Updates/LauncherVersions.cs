// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Serilog;

namespace SS14.Launcher.Updates;

/// <summary>
/// Switches between the versions of the launcher and cleans up after them, see UPDATES.md.
/// </summary>
public sealed class LauncherVersions
{
    private const string UnfinishedPrefix = ".new-";
    private const string DeletedPrefix = ".old-";

    /// <summary>The start option for the first ring. Anybody may use it, it only means getting signed versions first.</summary>
    public const string StaffOption = "--staff";

    private readonly string? _starter;

    public bool IsStaff { get; init; }

    public VersionFolder Folder { get; }

    /// <summary>The version of this program, such as 0.42.0.</summary>
    public string Running { get; }

    /// <summary>The version the starter came with. Null if this program was started without one.</summary>
    public string? BuiltIn { get; }

    /// <summary>The version the starter gave up on before it started this one.</summary>
    public string? WentBackFrom { get; }

    public LauncherVersions(string root, string running, string? starter, string? builtIn, string? wentBackFrom)
    {
        Folder = new VersionFolder(root);
        Running = running;
        _starter = starter;
        BuiltIn = VersionFolder.IsVersion(builtIn) ? builtIn : null;
        WentBackFrom = VersionFolder.IsVersion(wentBackFrom) ? wentBackFrom : null;
    }

    public static LauncherVersions Create(bool isStaff)
    {
        var versions = new LauncherVersions(
            LauncherPaths.DirVersions,
            LauncherVersion.Version?.ToString(3) ?? "0.0.0",
            Environment.GetEnvironmentVariable(StarterVariables.Path),
            Environment.GetEnvironmentVariable(StarterVariables.BuiltIn),
            Environment.GetEnvironmentVariable(StarterVariables.WentBackFrom))
        {
            IsStaff = isStaff
        };

        // Only meant for this start. A game that starts the launcher again would pass it on.
        Environment.SetEnvironmentVariable(StarterVariables.WentBackFrom, null);
        return versions;
    }

    /// <summary>
    /// The program that starts the current version, or null if there is none (macOS, development builds).
    /// </summary>
    public string? Starter => _starter != null && BuiltIn != null && File.Exists(_starter) ? _starter : null;

    /// <summary>
    /// Whether this program is one of the installed versions, and not the one next to the starter.
    /// </summary>
    internal bool IsInstalled => Running != BuiltIn && Directory.Exists(Folder.PathOf(Running));

    /// <summary>
    /// Everything that changes the folder needs this. Null if another Gantry has it, which then does the work.
    /// </summary>
    public IDisposable? TryLock()
    {
        try
        {
            Directory.CreateDirectory(Folder.Root);
            return new FileStream(Path.Combine(Folder.Root, "lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Debug(e, "The versions folder is locked or can't be written to");
            return null;
        }
    }

    /// <summary>
    /// Reports to the starter that this version works. Call it once the window is open.
    /// </summary>
    public void ReportStarted()
    {
        try
        {
            Folder.ForgetTries(Running);

            if (WentBackFrom == null)
                return;

            using var held = TryLock();
            if (held == null)
                return;

            var state = Folder.ReadState();
            if (state.Current == WentBackFrom)
                Folder.WriteState(state with { Current = IsInstalled ? Running : null, Previous = null, Held = WentBackFrom });

            Folder.ForgetTries(WentBackFrom);
            Log.Warning("Version {Broken} didn't start, so {Running} is the current one again", WentBackFrom, Running);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Warning(e, "Unable to update the versions folder");
        }
    }

    /// <summary>A folder for unpacking a version. It only becomes one with <see cref="Activate"/>.</summary>
    public string UnfinishedPath(string version) => Path.Combine(Folder.Root, UnfinishedPrefix + version);

    /// <summary>
    /// Makes an unpacked version the one that the next start uses. The caller holds the lock.
    /// </summary>
    public void Activate(string version)
    {
        if (!VersionFolder.IsNewer(version, Running))
            throw new ArgumentException($"{version} is not newer than {Running}");

        // Left over from an earlier try that got as far as the folder but not as far as the state.
        var target = Folder.PathOf(version);
        if (Directory.Exists(target))
            DeleteFolder(target);

        Directory.Move(UnfinishedPath(version), target);
        Folder.ForgetTries(version);

        var current = IsInstalled ? Running : null;
        Folder.WriteState(Folder.ReadState() with { Current = version, Previous = current, Held = null });
        Log.Information("Version {Version} is ready for the next start", version);
    }

    /// <summary>
    /// Notes that a version was installed without asking, so that it doesn't happen again and again. The caller holds the lock.
    /// </summary>
    public void SetAutomatic(string version) => Folder.WriteState(Folder.ReadState() with { Automatic = version });

    /// <summary>
    /// The version that <see cref="GoBack"/> leads to, or null if there is none.
    /// </summary>
    public string? GetPrevious()
    {
        var state = Folder.ReadState();
        if (Starter == null || !IsInstalled || state.Current != Running)
            return null;

        var previous = state.Previous;
        if (previous != null && VersionFolder.IsNewer(previous, BuiltIn) && Directory.Exists(Folder.PathOf(previous)))
            return previous;

        return BuiltIn;
    }

    /// <summary>
    /// Makes the previous version the one that the next start uses.
    /// </summary>
    /// <param name="minimum">The lowest version that may still join servers. Null if none is known.</param>
    public GoBackResult GoBack(string? minimum)
    {
        using var held = TryLock();
        if (held == null)
            return GoBackResult.Busy;

        if (GetPrevious() is not { } previous)
            return GoBackResult.NoPrevious;

        if (VersionFolder.IsNewer(minimum, previous))
            return GoBackResult.BelowMinimum;

        Folder.WriteState(Folder.ReadState() with { Current = previous == BuiltIn ? null : previous, Previous = null, Held = Running });
        return GoBackResult.Done;
    }

    /// <summary>
    /// Deletes half-finished versions, and all others except the current, the previous and running ones.
    /// </summary>
    public void Clean()
    {
        // Don't make a folder for somebody who never updated.
        if (!Directory.Exists(Folder.Root))
            return;

        using var held = TryLock();
        if (held != null)
            CleanLocked();
    }

    /// <inheritdoc cref="Clean"/>
    /// <remarks>The caller holds the lock.</remarks>
    public void CleanLocked()
    {
        var state = Folder.ReadState();
        var inUse = GetRunningPrograms();

        foreach (var file in Directory.GetFiles(Folder.Root, UnfinishedPrefix + "*"))
        {
            try
            {
                File.Delete(file);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Log.Debug(e, "Unable to delete {File} now", file);
            }
        }

        foreach (var path in Directory.GetDirectories(Folder.Root))
        {
            var name = Path.GetFileName(path);
            var isLeftover = name.StartsWith(UnfinishedPrefix, StringComparison.Ordinal) || name.StartsWith(DeletedPrefix, StringComparison.Ordinal);
            if (!isLeftover && !VersionFolder.IsVersion(name))
                continue;

            if (name == state.Current || name == state.Previous || name == Running)
                continue;

            if (inUse.Any(program => program.StartsWith(path + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
            {
                Log.Debug("Not deleting {Folder}, something in it still runs", name);
                continue;
            }

            try
            {
                DeleteFolder(path);
                Log.Information("Deleted {Folder} from the versions folder", name);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Log.Debug(e, "Unable to delete {Folder} now", name);
            }
        }
    }

    private void DeleteFolder(string path)
    {
        // Renaming comes first, so that a folder with a version as its name is always complete.
        var name = Path.GetFileName(path);
        if (!name.StartsWith(DeletedPrefix, StringComparison.Ordinal))
        {
            var renamed = Path.Combine(Folder.Root, $"{DeletedPrefix}{name}-{Guid.NewGuid():N}");
            Directory.Move(path, renamed);
            path = renamed;
        }

        Directory.Delete(path, true);
    }

    /// <summary>
    /// The programs of all processes we may look at. Neither system stops us from moving or deleting files that are in use.
    /// </summary>
    private static List<string> GetRunningPrograms()
    {
        var programs = new List<string>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (process.MainModule?.FileName is { } file)
                        programs.Add(file);
                }
                catch (Exception e) when (e is Win32Exception or InvalidOperationException or NotSupportedException)
                {
                    // Somebody else's process, or it just ended.
                }
            }
        }

        return programs;
    }

    /// <summary>
    /// Set to start the current version again once this one has closed everything, see <see cref="StartAgain"/>.
    /// </summary>
    public bool RestartWanted { get; set; }

    /// <summary>
    /// Runs the starter. Only call it at the very end: while our pipe is open, the next one would just hand over to us.
    /// </summary>
    public void StartAgain()
    {
        if (!RestartWanted || Starter is not { } starter)
            return;

        var start = new ProcessStartInfo(starter) { UseShellExecute = false };
        if (IsStaff)
            start.ArgumentList.Add(StaffOption);

        Process.Start(start);
    }
}

public enum GoBackResult
{
    Done,

    /// <summary>There is no version to go back to.</summary>
    NoPrevious,

    /// <summary>The previous version is too old to join servers.</summary>
    BelowMinimum,

    /// <summary>The previous version was stopped too.</summary>
    Stopped,

    /// <summary>Another Gantry is changing versions right now.</summary>
    Busy
}
