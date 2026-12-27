// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using Dapper;
using Microsoft.Data.Sqlite;
using Serilog;
using SpaceWizards.Sodium;
using SS14.Launcher.Utility;

namespace SS14.Launcher.Models.ContentManagement;

/// <param name="Damaged">Files that weren't what they should be. They are deleted.</param>
/// <param name="IsGameRunning">Then nothing was checked.</param>
/// <param name="IsBeyondRepair">Whether the whole database is damaged, so that only deleting everything helps.</param>
public sealed record ContentCheckResult(int Checked, int Damaged, bool IsGameRunning = false, bool IsBeyondRepair = false);

/// <summary>Looks after the files of the game that are on this PC.</summary>
public static class ContentCare
{
    /// <summary>
    /// Compares every file with its hash. A damaged one is deleted together with the versions that need it, so the next join gets it again.
    /// </summary>
    public static ContentCheckResult Check(Action<double>? progress, CancellationToken cancel)
    {
        using var con = ContentManager.GetSqliteConnection();
        if (ContentManager.GetRunningClientVersions(con).Count > 0)
            return new ContentCheckResult(0, 0, IsGameRunning: true);

        if (con.ExecuteScalar<string>("PRAGMA quick_check(1)") != "ok")
            return new ContentCheckResult(0, 0, IsBeyondRepair: true);

        var ids = con.Query<long>("SELECT Id FROM Content").ToList();
        var damaged = new List<long>();
        for (var i = 0; i < ids.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            if (!IsGood(con, ids[i]))
                damaged.Add(ids[i]);

            if (i % 200 == 0)
                progress?.Invoke((double)i / ids.Count);
        }

        if (damaged.Count > 0)
        {
            Log.Warning("{Count} damaged game files are deleted", damaged.Count);
            using var transaction = con.BeginTransaction();
            foreach (var id in damaged)
            {
                con.Execute("DELETE FROM ContentVersion WHERE Id IN (SELECT VersionId FROM ContentManifest WHERE ContentId = @id)", new { id }, transaction);
                con.Execute("DELETE FROM Content WHERE Id = @id", new { id }, transaction);
            }

            transaction.Commit();
        }

        return new ContentCheckResult(ids.Count, damaged.Count);
    }

    private static bool IsGood(SqliteConnection con, long id)
    {
        var (hash, size, scheme, data) = con.QuerySingle<(byte[], long, ContentCompressionScheme, byte[])>(
            "SELECT Hash, Size, Compression, Data FROM Content WHERE Id = @id", new { id });
        try
        {
            using var packed = new MemoryStream(data);
            using Stream stream = scheme switch
            {
                ContentCompressionScheme.None => packed,
                ContentCompressionScheme.Deflate => new DeflateStream(packed, CompressionMode.Decompress),
                ContentCompressionScheme.ZStd => new ZStdDecompressStream(packed),
                _ => throw new InvalidDataException("Unknown compression")
            };

            // One byte more, to notice a file that goes on.
            var content = new byte[size + 1];
            if (stream.ReadAtLeast(content, content.Length, throwOnEndOfStream: false) != size)
                return false;

            var actual = new byte[hash.Length];
            CryptoGenericHashBlake2B.Hash(actual, content.AsSpan(0, (int)size), ReadOnlySpan<byte>.Empty);
            return actual.AsSpan().SequenceEqual(hash);
        }
        catch (Exception e) when (e is InvalidDataException or IOException or ZStdException)
        {
            return false;
        }
    }
}
