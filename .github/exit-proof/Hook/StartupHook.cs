// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

/// <summary>
/// .NET loads this into the real game (DOTNET_STARTUP_HOOKS), where it waits for a file and then crashes the game in the way the file says.
/// </summary>
internal static class StartupHook
{
    public static void Initialize()
    {
        if (Environment.GetEnvironmentVariable("EXIT_PROOF_TRIGGER") is not { } path)
            return;

        Console.WriteLine("exit proof: the hook is in");
        new Thread(() =>
        {
            while (!File.Exists(path))
            {
                Thread.Sleep(100);
            }

            var how = File.ReadAllText(path).Trim();
            Console.WriteLine($"exit proof: crashing now, {how}");
            switch (how)
            {
                case "managed":
                    throw new InvalidOperationException("Crash on purpose");

                case "native":
                    // An address that can't be read, as a faulty driver would do it.
                    Marshal.ReadInt32(unchecked((IntPtr)0x7fff_ffff_0000));
                    break;

                case "failfast":
                    Environment.FailFast("Crash on purpose");
                    break;

                case "stack":
                    Overflow(0);
                    break;
            }
        })
        {
            // Or the game would never end by itself.
            IsBackground = true
        }.Start();
    }

    private static int Overflow(int depth) => Overflow(depth + 1) + 1;
}
