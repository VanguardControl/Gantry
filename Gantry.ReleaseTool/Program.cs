// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.IO;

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

        The release workflow uses these. --public is SS14.Launcher/lupine_signing_key, --live is the current list, or
        --first yes if there is none yet. The private key comes from the variable LUPINE_SIGNING_KEY.
          add-build  --public F (--live F | --first yes) --out F --build NAME --protocol N --zips DIR [--fixes A,B]
          withdraw   --public F --live F --out F --build NAME [--replacement NAME]
          renew      --public F --live F --out F
          check      --public F --list F [--live F | --first yes] [--min-days N] [--build NAME --zips DIR]

        For versions of the launcher, on the PC of somebody who keeps the launcher key. They need GitHub's program gh.
          sign-launcher   --release v0.43.0 --key F [--minimum 0.42.0] [--first yes]
          renew-launcher  --key F [--minimum 0.43.0]
        And for the workflows that publish the result, without the key:
          set-ring        --list F --rings F --out F --version 0.43.0 --to stopped|staff|volunteers|everyone [--only-new yes]
          check-launcher  --list F [--live F | --first yes] [--rings F] [--min-days N] [--version 0.43.0 --packages DIR]
        """;

    public static int Main(string[] args)
    {
        return Run(args, Console.Out, Console.Error, Environment.GetEnvironmentVariable, Console.In);
    }

    public static int Run(
        string[] args,
        TextWriter output,
        TextWriter error,
        Func<string, string?> env,
        TextReader? input = null,
        IGitHub? github = null)
    {
        try
        {
            switch (args)
            {
                case ["new-key", var kind, var folder]:
                    KeyMaker.Run(kind, folder, output, env);
                    return 0;

                case ["add-build" or "withdraw" or "renew" or "check", .. var rest]:
                    ClientListCommands.Run(args[0], Options.Parse(rest), output, env);
                    return 0;

                case ["sign-launcher" or "renew-launcher" or "check-launcher" or "set-ring", .. var rest]:
                    // The variables are for rehearsals with a stand-in.
                    github ??= new GitHubCli(env("GANTRY_GH") ?? "gh", env("GANTRY_DOWNLOADS"));
                    new LauncherCommands(github, input ?? TextReader.Null, output, env).Run(args[0], Options.Parse(rest));
                    return 0;

                default:
                    error.WriteLine(Usage);
                    return 2;
            }
        }
        catch (ToolException e)
        {
            error.WriteLine($"STOPPED: {e.Message}");
            return 1;
        }
    }
}
