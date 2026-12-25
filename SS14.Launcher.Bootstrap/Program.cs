using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using SS14.Launcher.Updates;

namespace SS14.Launcher.Bootstrap
{
    internal static partial class Program
    {
        public static void Main(string[] args)
        {
            var path = AppContext.BaseDirectory;
            var ourDir = Path.GetDirectoryName(path)!;
            Debug.Assert(ourDir != null);

            var architecture = "x64";
            if (RuntimeInformation.OSArchitecture == Architecture.Arm64
                && Directory.Exists(Path.Combine(ourDir, "dotnet_arm64")))
            {
                architecture = "arm64";
            }

            // Which version to start, see UPDATES.md. Whatever goes wrong here, the one next to us is always there.
            string versionDir = ourDir, version = null, builtIn = null, wentBackFrom = null;
            var versions = new VersionFolder(GetVersionsDir());
            try
            {
                builtIn = ReadBuiltInVersion(ourDir);
                version = versions.Choose(builtIn, Path.Combine($"bin_{architecture}", "Gantry.exe"), out wentBackFrom);
                if (version != null)
                    versionDir = versions.PathOf(version);
            }
            catch (Exception e)
            {
                Console.WriteLine($"Unable to look for installed versions: {e}");
            }

            if (args.Contains("--which"))
            {
                Console.WriteLine(version ?? "built-in");
                return;
            }

            var dotnetDir = Path.Combine(versionDir, $"dotnet_{architecture}");
            var exeDir = Path.Combine(versionDir, $"bin_{architecture}");

            Environment.SetEnvironmentVariable("DOTNET_ROOT", dotnetDir);
            Environment.SetEnvironmentVariable(StarterVariables.Path, Environment.ProcessPath);
            Environment.SetEnvironmentVariable(StarterVariables.BuiltIn, builtIn);
            Environment.SetEnvironmentVariable(StarterVariables.WentBackFrom, wentBackFrom);

            Environment.SetEnvironmentVariable(StarterVariables.Try, version == null ? null : versions.AddTry(version));

            if (Array.IndexOf(args, "--debug") == -1)
            {
                Process.Start(new ProcessStartInfo(Path.Combine(exeDir, "Gantry.exe"), args));
            }
            else
            {
                AllocConsole();

                Console.WriteLine("Console yourself some, uhhh");

                var process = Process.Start(
                    Path.Combine(dotnetDir, "dotnet.exe"),
                    [Path.Combine(exeDir, "SS14.Launcher.dll")]);

                process.WaitForExit();
                Console.WriteLine("Press enter to exit");
                Console.ReadLine();
            }
        }

        /// <summary>The same folder as LauncherPaths.DirLocalData, which this program can't use.</summary>
        private static string GetVersionsDir()
        {
            var name = Environment.GetEnvironmentVariable("GANTRY_APPDATA_NAME");
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Gantry",
                string.IsNullOrEmpty(name) ? "launcher" : name,
                "versions");
        }

        private static string ReadBuiltInVersion(string dir)
        {
            var file = Path.Combine(dir, "version");
            var text = File.Exists(file) ? File.ReadAllText(file).Trim() : null;
            return VersionFolder.IsVersion(text) ? text : null;
        }

        [LibraryImport("KERNEL32.dll")]
        private static partial int AllocConsole();
    }
}
