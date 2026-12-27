// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;

namespace SS14.Launcher.Models.Reports;

public enum GameEndKind
{
    /// <summary>The player closed it, or the game handed over to us.</summary>
    Normal,

    /// <summary>The system ended it, because the player logs off or shuts down.</summary>
    System,

    /// <summary>It ended by itself, or somebody ended it from outside. We can't tell these two apart.</summary>
    Crash
}

/// <summary>What we know about a game that isn't running any more.</summary>
/// <param name="ExitCode">What the process left behind.</param>
/// <param name="SaidGoodbye">Whether its log says that it shuts down.</param>
/// <param name="Played">From its start to its end.</param>
public sealed record GameEnd(int ExitCode, bool SaidGoodbye, DateTimeOffset EndedAt, TimeSpan Played, string? EngineVersion, string? GameVersion)
{
    // Whatever stops a game this early will most likely stop it again.
    private static readonly TimeSpan Early = TimeSpan.FromSeconds(30);

    public bool IsEarly => Played < Early;

    public GameEndKind Kind => Decide(ExitCode, SaidGoodbye, OperatingSystem.IsWindows());

    /// <summary>
    /// Real official clients showed on Windows and Linux that every normal end has the code 0 and says goodbye, and no crash does either. The codes for
    /// logging off weren't seen, they are what the systems document.
    /// </summary>
    internal static GameEndKind Decide(int exitCode, bool saidGoodbye, bool isWindows)
    {
        if (exitCode == 0 || saidGoodbye)
            return GameEndKind.Normal;

        var isSystem = isWindows
            // Logging off, and closing a console.
            ? unchecked((uint)exitCode) is 0x40010004 or 0xC000013A
            // SIGHUP, SIGINT and SIGTERM, which only ask a program to end.
            : exitCode is 128 + 1 or 128 + 2 or 128 + 15;

        return isSystem ? GameEndKind.System : GameEndKind.Crash;
    }

    /// <summary>The code with what it usually stands for. In English, because it goes into the report.</summary>
    public string Describe() => Describe(ExitCode, OperatingSystem.IsWindows());

    internal static string Describe(int exitCode, bool isWindows)
    {
        var known = isWindows ? WindowsCodes : UnixCodes;
        var meaning = known.TryGetValue(exitCode, out var text) ? $", {text}" : "";
        return exitCode < 0 ? $"0x{exitCode:X8}{meaning}" : $"{exitCode}{meaning}";
    }

    private static readonly Dictionary<int, string> WindowsCodes = new()
    {
        [1] = "ended from outside, such as by the Task Manager",
        [unchecked((int)0xC0000005)] = "access violation",
        [unchecked((int)0xC00000FD)] = "stack overflow",
        [unchecked((int)0xC0000374)] = "damaged memory",
        [unchecked((int)0xC0000409)] = "stopped itself",
        [unchecked((int)0xC0000017)] = "out of memory",
        [unchecked((int)0xE0434352)] = "error in the game's code",
        [unchecked((int)0x80131506)] = "error in .NET",
        [unchecked((int)0x80131623)] = "stopped itself"
    };

    private static readonly Dictionary<int, string> UnixCodes = new()
    {
        [128 + 6] = "SIGABRT, an error in the game's code",
        [128 + 9] = "SIGKILL, ended from outside, such as for want of memory",
        [128 + 11] = "SIGSEGV, access violation"
    };
}
