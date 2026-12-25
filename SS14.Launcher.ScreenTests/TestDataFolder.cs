// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.IO;
using NUnit.Framework;

namespace SS14.Launcher.ScreenTests;

/// <summary>
/// Keeps the tests away from the data of a launcher on the same PC.
/// </summary>
[SetUpFixture]
public sealed class TestDataFolder
{
    private const string Variable = "GANTRY_APPDATA_NAME";

    [OneTimeSetUp]
    public void Create()
    {
        // Has to happen before anything touches LauncherPaths, which reads it only once.
        Environment.SetEnvironmentVariable(Variable, $"tests-{Environment.ProcessId}");
        LauncherPaths.CreateDirs();
    }

    [OneTimeTearDown]
    public void Delete()
    {
        foreach (var folder in new[] { LauncherPaths.DirUserData, LauncherPaths.DirLocalData })
        {
            try
            {
                if (Directory.Exists(folder))
                    Directory.Delete(folder, true);
            }
            catch (IOException)
            {
                // A database can still be open.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
