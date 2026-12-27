// SPDX-License-Identifier: AGPL-3.0-or-later

using System;

namespace SS14.Launcher.Models;

/// <summary>
/// .NET can clean up a program's memory with one processor core or with several. With several, the game starts a few seconds sooner, because it
/// stands still for less time while it loads. It costs some hundred megabytes, and does nothing for a PC with few cores.
/// </summary>
public static class GameMemory
{
    // Only measured on a PC with 12 threads and 32 GB, so this stays well away from small ones.
    internal const int MinProcessors = 8;
    internal const long MinMemory = 12L * 1024 * 1024 * 1024;

    public static bool UseSeveralCores(bool isWanted) => UseSeveralCores(isWanted, Environment.ProcessorCount, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes);

    internal static bool UseSeveralCores(bool isWanted, int processors, long memory) => isWanted && processors >= MinProcessors && memory >= MinMemory;
}
