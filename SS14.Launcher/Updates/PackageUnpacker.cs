// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using SS14.Launcher.Errors;

namespace SS14.Launcher.Updates;

/// <summary>
/// Unpacks a package of the launcher. Even a signed one may not write outside of its folder.
/// </summary>
public static class PackageUnpacker
{
    private const int MaxEntries = 5000;
    private const int MaxNameLength = 200;

    // The file type in the Unix mode, which zip files keep in the upper half of the attributes.
    private const int TypeMask = 0xF000;
    private const int TypeFile = 0x8000;
    private const int TypeFolder = 0x4000;

    private static readonly string[] DeviceNames = ["CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$"];

    /// <param name="zip">The package.</param>
    /// <param name="target">A folder that doesn't exist yet.</param>
    /// <param name="expectedSize">The exact size of all files together.</param>
    /// <exception cref="LauncherException">The package contains something that a launcher package doesn't.</exception>
    public static void Unpack(Stream zip, string target, long expectedSize)
    {
        using var archive = new ZipArchive(zip, ZipArchiveMode.Read, leaveOpen: true);
        if (archive.Entries.Count > MaxEntries)
            throw Unusable($"it has {archive.Entries.Count} entries");

        // Look at everything before the first file is written.
        foreach (var entry in archive.Entries)
        {
            if (!IsSafeName(entry.FullName))
                throw Unusable($"of the name {entry.FullName}");

            var type = (entry.ExternalAttributes >> 16) & TypeMask;
            if (type is not (0 or TypeFile or TypeFolder) || (type == TypeFolder && !entry.FullName.EndsWith('/')))
                throw Unusable($"{entry.FullName} is a link or something else that isn't a file");
        }

        Directory.CreateDirectory(target);
        var root = Path.GetFullPath(target) + Path.DirectorySeparatorChar;
        var left = expectedSize;
        var buffer = new byte[81920];

        foreach (var entry in archive.Entries)
        {
            var path = Path.GetFullPath(Path.Combine(root, entry.FullName));
            if (!path.StartsWith(root, StringComparison.Ordinal))
                throw Unusable($"{entry.FullName} leads out of the folder");

            if (entry.FullName.EndsWith('/'))
            {
                Directory.CreateDirectory(path);
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);

            using var source = entry.Open();
            // CreateNew also refuses two entries with the same name.
            using var file = new FileStream(path, CreateOptions(entry));

            // Count what really comes out. The size in the zip is only a claim.
            int read;
            while ((read = source.Read(buffer)) > 0)
            {
                left -= read;
                if (left < 0)
                    throw Unusable("it is larger than the signed size");

                file.Write(buffer, 0, read);
            }

            // The version counts as complete once its folder is renamed, so the files have to be on the disk by then.
            file.Flush(flushToDisk: true);
        }

        if (left != 0)
            throw Unusable("it is smaller than the signed size");
    }

    private static FileStreamOptions CreateOptions(ZipArchiveEntry entry)
    {
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            // Only "may run" is taken from the package.
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead;
            if (((entry.ExternalAttributes >> 16) & 0x49) != 0)
                options.UnixCreateMode |= UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
        }

        return options;
    }

    /// <summary>
    /// The same rules on every system, so that a package can be checked on another one than it is for.
    /// </summary>
    public static bool IsSafeName(string name)
    {
        if (name.Length is 0 or > MaxNameLength || name.Any(c => c < ' ' || "\\:*?\"<>|".Contains(c)))
            return false;

        var path = name.EndsWith('/') ? name[..^1] : name;
        return path.Split('/').All(part =>
            part.Length > 0
            && !part.EndsWith('.')
            && !part.EndsWith(' ')
            && !IsDevice(part.Split('.')[0]));
    }

    // Windows opens a device for these names, whatever folder and extension they have.
    private static bool IsDevice(string name)
    {
        return DeviceNames.Contains(name, StringComparer.OrdinalIgnoreCase)
               || (name.Length == 4
                   && (name.StartsWith("COM", StringComparison.OrdinalIgnoreCase) || name.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)));
    }

    private static LauncherException Unusable(string reason)
    {
        return new LauncherException($"The package can't be used because {reason}", ErrorCodes.UpgPackageUnusable);
    }
}
