// SPDX-License-Identifier: AGPL-3.0-or-later

using System;

namespace Gantry.ReleaseTool;

/// <summary>
/// Tools for the people who release Gantry's client builds, see RELEASING.md. Not part of the launcher.
/// </summary>
public static class Program
{
    private const string Usage = """
        Usage:
          new-key client <folder>      Make the key pair for client builds and their list.
          new-key launcher <folder>    Make the key pair for launcher updates.
        """;

    public static int Main(string[] args)
    {
        try
        {
            switch (args)
            {
                case ["new-key", var kind, var folder]:
                    KeyMaker.Run(kind, folder, Console.Out, Environment.GetEnvironmentVariable);
                    return 0;

                default:
                    Console.Error.WriteLine(Usage);
                    return 2;
            }
        }
        catch (ToolException e)
        {
            Console.Error.WriteLine($"STOPPED: {e.Message}");
            return 1;
        }
    }
}
