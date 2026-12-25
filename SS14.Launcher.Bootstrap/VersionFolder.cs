// SPDX-License-Identifier: AGPL-3.0-or-later

#nullable enable
using System;
using System.IO;

namespace SS14.Launcher.Updates
{
    /// <summary>
    /// The folder with the versions of Gantry that it installed itself, see UPDATES.md.
    /// </summary>
    /// <remarks>
    /// Compiled into both the starter and the launcher, so that they agree on the files. The starter can't be updated, so what
    /// is written here must stay readable for it. PublishFiles/SS14.Launcher does the same as a shell script for Linux.
    /// </remarks>
    public sealed class VersionFolder
    {
        /// <summary>After this many starts without a window, a version counts as broken.</summary>
        public const int MaxTries = 2;

        private const string StateFile = "state";

        public string Root { get; }

        public VersionFolder(string root)
        {
            Root = root;
        }

        public string PathOf(string version) => Path.Combine(Root, version);

        private string TriesPath(string version) => Path.Combine(Root, $"tries-{version}");

        /// <summary>
        /// Exactly three numbers without leading zeros, such as 0.42.0. The names become paths, so nothing else gets through.
        /// </summary>
        public static bool IsVersion(string? text)
        {
            if (text == null)
                return false;

            var parts = text.Split('.');
            if (parts.Length != 3)
                return false;

            foreach (var part in parts)
            {
                if (part.Length is 0 or > 6 || (part[0] == '0' && part.Length > 1))
                    return false;

                foreach (var c in part)
                {
                    if (c is < '0' or > '9')
                        return false;
                }
            }

            return true;
        }

        /// <summary>Whether the first version is higher. False if one of them is none.</summary>
        public static bool IsNewer(string? version, string? than)
        {
            return IsVersion(version) && IsVersion(than) && Version.Parse(version!) > Version.Parse(than!);
        }

        /// <summary>
        /// Picks the version to start. Null means the one the starter came with.
        /// </summary>
        /// <param name="builtIn">The version the starter came with.</param>
        /// <param name="program">The path of the launcher inside a version, such as bin_x64/Gantry.exe.</param>
        /// <param name="wentBackFrom">The version that should have been started, but failed too often.</param>
        public string? Choose(string? builtIn, string program, out string? wentBackFrom)
        {
            wentBackFrom = null;
            var state = ReadState();

            foreach (var version in new[] { state.Current, state.Previous })
            {
                // Somebody who downloads a newer Gantry by hand gets that one.
                if (version == null || (IsVersion(builtIn) && !IsNewer(version, builtIn)))
                    continue;

                if (!File.Exists(Path.Combine(PathOf(version), program)))
                    continue;

                if (TriesOf(version) < MaxTries)
                    return version;

                wentBackFrom ??= version;
            }

            return null;
        }

        public VersionState ReadState()
        {
            string? current = null, previous = null, held = null;
            try
            {
                foreach (var line in File.ReadAllLines(Path.Combine(Root, StateFile)))
                {
                    var split = line.IndexOf('=');
                    if (split < 0 || !IsVersion(line.Substring(split + 1)))
                        continue;

                    var value = line.Substring(split + 1);
                    switch (line.Substring(0, split))
                    {
                        case "current": current = value; break;
                        case "previous": previous = value; break;
                        case "held": held = value; break;
                    }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Nothing was ever installed, or we can't tell. The version the starter came with always works.
            }

            return new VersionState(current, previous, held);
        }

        /// <summary>Replaces the state in one step, so that a crash leaves either the old or the new one.</summary>
        public void WriteState(VersionState state)
        {
            var temp = Path.Combine(Root, StateFile + ".new");
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write))
            {
                using var writer = new StreamWriter(stream) { NewLine = "\n" };
                if (state.Current != null)
                    writer.WriteLine("current=" + state.Current);
                if (state.Previous != null)
                    writer.WriteLine("previous=" + state.Previous);
                if (state.Held != null)
                    writer.WriteLine("held=" + state.Held);

                writer.Flush();
                stream.Flush(true);
            }

            File.Move(temp, Path.Combine(Root, StateFile), true);
        }

        /// <summary>Each start adds one byte to a file, which also works when two starts happen at once.</summary>
        public void CountTry(string version)
        {
            try
            {
                using var stream = new FileStream(TriesPath(version), FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                stream.WriteByte((byte)'.');
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Better to start without counting than not at all.
            }
        }

        public long TriesOf(string version)
        {
            var file = new FileInfo(TriesPath(version));
            return file.Exists ? file.Length : 0;
        }

        public void ForgetTries(string version)
        {
            if (File.Exists(TriesPath(version)))
                File.Delete(TriesPath(version));
        }
    }

    /// <summary>
    /// Null as <see cref="Current"/> or <see cref="Previous"/> stands for the version the starter came with.
    /// </summary>
    public sealed class VersionState
    {
        public string? Current { get; }
        public string? Previous { get; }

        /// <summary>Somebody went back from this version, so it isn't installed again by itself.</summary>
        public string? Held { get; }

        public VersionState(string? current, string? previous, string? held)
        {
            Current = current;
            Previous = previous;
            Held = held;
        }
    }

    /// <summary>What the starter tells the launcher.</summary>
    public static class StarterVariables
    {
        /// <summary>The full path of the starter.</summary>
        public const string Path = "GANTRY_STARTER";

        /// <summary>The version the starter came with.</summary>
        public const string BuiltIn = "GANTRY_BUILT_IN";

        /// <summary>The version that failed to start, if the starter went back.</summary>
        public const string WentBackFrom = "GANTRY_WENT_BACK_FROM";
    }
}
