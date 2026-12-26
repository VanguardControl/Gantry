// SPDX-License-Identifier: AGPL-3.0-or-later
#nullable enable

using System;
using System.IO;
using NUnit.Framework;

namespace SS14.Launcher.Tests;

/// <summary>
/// Keeps the tests out of the data folder of an installed launcher.
/// </summary>
[SetUpFixture]
public class TestDataFolder
{
    [OneTimeSetUp]
    public void Create()
    {
        // Has to happen before anything touches LauncherPaths.
        Environment.SetEnvironmentVariable("GANTRY_APPDATA_NAME", $"tests-{Guid.NewGuid():N}");
        LauncherPaths.CreateDirs();
    }

    [OneTimeTearDown]
    public void Delete()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        foreach (var dir in new[] { LauncherPaths.DirUserData, LauncherPaths.DirLocalData })
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, true);
        }
    }
}
