// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Dapper;
using Microsoft.Data.Sqlite;
using SS14.Launcher.Models.ContentManagement;
using SS14.Launcher.Utility;

namespace SS14.Launcher.Models.Guides;

/// <summary>The files of one version of a game, only for reading.</summary>
public interface IGameFiles
{
    /// <summary>The text files in a folder that end like this. Files that are too large to be a page are left out.</summary>
    IEnumerable<(string Path, byte[] Data)> ReadAll(string folder, string end, int maxSize);

    /// <returns>Null if there is no such file, or it is too large.</returns>
    byte[]? Read(string path, int maxSize);
}

/// <summary>A game version that is on this PC.</summary>
/// <param name="Hash">Of all its files together, in hex. Worked out here, not by the server.</param>
/// <param name="ZipHash">Of the archive it came in. Empty if it came file by file.</param>
public sealed record InstalledGame(long Id, string ForkId, string Version, DateTime LastUsed, string Hash = "", string ZipHash = "");

/// <summary>Reads out of the database that the game itself starts from.</summary>
public sealed class InstalledGameFiles(long version) : IGameFiles
{
    /// <summary>The versions on this PC, the last used one first.</summary>
    public static IReadOnlyList<InstalledGame> List()
    {
        using var con = ContentManager.GetSqliteConnection();
        return con.Query<ContentVersion>("SELECT Id, Hash, ForkId, ForkVersion, LastUsed, ZipHash FROM ContentVersion ORDER BY LastUsed DESC, Id DESC")
            .Select(v => new InstalledGame(v.Id, v.ForkId ?? "", v.ForkVersion ?? "", v.LastUsed, Convert.ToHexString(v.Hash ?? []), Convert.ToHexString(v.ZipHash ?? [])))
            .ToList();
    }

    private const string Query = "SELECT cm.Path, c.Compression, c.Data FROM ContentManifest cm JOIN Content c ON c.Id = cm.ContentId "
                                 + "WHERE cm.VersionId = @version AND c.Size <= @maxSize AND ";

    public IEnumerable<(string Path, byte[] Data)> ReadAll(string folder, string end, int maxSize)
    {
        using var con = ContentManager.GetSqliteConnection();
        var from = folder + "/";
        var files = con.Query<(string Path, ContentCompressionScheme Scheme, byte[] Data)>(
            // Compared like this, the index on the path helps. '0' comes right after '/'.
            Query + "cm.Path >= @from AND cm.Path < @to", new { version, maxSize, from, to = folder + "0" }, buffered: false);

        foreach (var (path, scheme, data) in files)
        {
            if (path.EndsWith(end, StringComparison.OrdinalIgnoreCase))
                yield return (path, Unpack(scheme, data, maxSize));
        }
    }

    public byte[]? Read(string path, int maxSize)
    {
        using var con = ContentManager.GetSqliteConnection();
        var file = con.QueryFirstOrDefault<(string Path, ContentCompressionScheme Scheme, byte[] Data)>(
            Query + "cm.Path = @path", new { version, maxSize, path });
        return file.Path == null ? null : Unpack(file.Scheme, file.Data, maxSize);
    }

    private static byte[] Unpack(ContentCompressionScheme scheme, byte[] data, int maxSize)
    {
        using var packed = new MemoryStream(data);
        using Stream stream = scheme switch
        {
            ContentCompressionScheme.None => packed,
            ContentCompressionScheme.Deflate => new DeflateStream(packed, CompressionMode.Decompress),
            ContentCompressionScheme.ZStd => new ZStdDecompressStream(packed),
            _ => throw new InvalidDataException("Unknown compression")
        };

        // The size in the database is what the server said, so it isn't trusted.
        using var result = new MemoryStream();
        var buffer = new byte[16 * 1024];
        int read;
        while ((read = stream.Read(buffer)) > 0)
        {
            if (result.Length + read > maxSize)
                throw new InvalidDataException("The file is larger than it says");
            result.Write(buffer, 0, read);
        }

        return result.ToArray();
    }
}
