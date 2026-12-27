// SPDX-License-Identifier: AGPL-3.0-or-later
#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using Microsoft.Data.Sqlite;
using NUnit.Framework;
using SpaceWizards.Sodium;
using SS14.Launcher.Errors;
using SS14.Launcher.Models;
using SS14.Launcher.Models.ContentManagement;
using SS14.Launcher.Models.Data;
using SS14.Launcher.Models.Guides;
using SS14.Launcher.Models.Reports;
using SS14.Launcher.Utility;

namespace SS14.Launcher.Tests;

/// <summary>The saved logins on disk.</summary>
[TestFixture]
public sealed class SavedLoginTests
{
    private static readonly string SettingsPath = Path.Combine(LauncherPaths.DirUserData, "settings.db");
    private static readonly string Connection = $"Data Source={SettingsPath};Pooling=False";
    private const string Token = "a-token-that-nobody-may-read-in-the-file";

    [SetUp]
    [TearDown]
    public void StartOver()
    {
        SqliteConnection.ClearAllPools();
        File.Delete(SettingsPath);
    }

    private static DataManager Load()
    {
        var cfg = new DataManager();
        cfg.Load();
        return cfg;
    }

    private static string ReadFile()
    {
        SqliteConnection.ClearAllPools();
        return Encoding.Latin1.GetString(File.ReadAllBytes(SettingsPath));
    }

    private static string ReadStored()
    {
        using var con = new SqliteConnection(Connection);
        return con.ExecuteScalar<string>("SELECT ProtectedToken FROM Login")!;
    }

    /// <summary>What a version from before this reads: only the columns it knows.</summary>
    private static (string Token, DateTimeOffset Expires) ReadAsBefore()
    {
        using var con = new SqliteConnection(Connection);
        return con.QuerySingle<(string, DateTimeOffset)>("SELECT Token, Expires FROM Login");
    }

    /// <summary>What a version from before this would have left: the token as it is, also in pages that nothing uses any more.</summary>
    private static Guid SaveAsBefore()
    {
        Load().Close();
        var id = Guid.NewGuid();
        using var con = new SqliteConnection(Connection);
        con.Open();
        con.Execute("DELETE FROM Config WHERE Key = 'OldLoginsErased'");
        con.Execute("PRAGMA secure_delete = OFF");
        con.Execute("INSERT INTO Login (UserId, UserName, Token, Expires) VALUES (@id, 'Before', @Token, @expires)",
            new { id, Token, expires = DateTimeOffset.UtcNow.AddDays(20) });
        con.Execute("CREATE TABLE Old (Text TEXT)");
        for (var i = 0; i < 50; i++)
        {
            con.Execute("INSERT INTO Old VALUES (@text)", new { text = $"{Token} {new string('x', 3000)}" });
        }

        con.Execute("DROP TABLE Old");
        con.Close();
        Assert.That(ReadFile(), Does.Contain(Token), "The test needs something to clean up");
        return id;
    }

    [Test]
    public void AnOldLoginMovesOverOnceAndLeavesNothingBehind()
    {
        var id = SaveAsBefore();
        var cfg = Load();
        Assert.That(cfg.Logins.Lookup(id).Value.Token.Token, Is.EqualTo(Token), "The player stays logged in");
        cfg.Close();

        if (!OperatingSystem.IsWindows())
        {
            Assert.That(File.GetUnixFileMode(SettingsPath), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));
            return;
        }

        Assert.That(ReadFile(), Does.Not.Contain(Token));
        var stored = ReadStored();
        Assert.That(stored, Does.StartWith("win1:"));

        // Not once more at the next start.
        Load().Close();
        Assert.That(ReadStored(), Is.EqualTo(stored));
    }

    [Test]
    public void ANewLoginAndANewTokenAreNeverPlain()
    {
        var cfg = Load();
        var login = new LoginInfo { UserId = Guid.NewGuid(), Username = "New", Token = new LoginToken(Token, DateTimeOffset.UtcNow.AddDays(20)) };
        cfg.AddLogin(login);
        cfg.CommitConfig();
        login.Token = new LoginToken(Token + "2", DateTimeOffset.UtcNow.AddDays(30));
        cfg.Close();
        if (OperatingSystem.IsWindows())
            Assert.That(ReadFile(), Does.Not.Contain(Token));

        cfg = Load();
        Assert.That(cfg.Logins.Lookup(login.UserId).Value.Token.Token, Is.EqualTo(Token + "2"));
        cfg.RemoveLogin(cfg.Logins.Lookup(login.UserId).Value);
        cfg.Close();
        Assert.That(ReadFile(), Does.Not.Contain(Token));
    }

    /// <summary>The files on another PC, or opened by another user of this one.</summary>
    [TestCase("win1:AAAA")]
    [TestCase("win1:not base64!")]
    [TestCase("win1:")]
    public void ALoginThatCannotBeReadAsksToLogInAgain(string stored)
    {
        var id = SaveAsBefore();
        using (var con = new SqliteConnection(Connection))
        {
            con.Execute("UPDATE Login SET Token = '', ProtectedToken = @stored, ProtectedExpires = Expires", new { stored });
        }

        var cfg = Load();
        var login = cfg.Logins.Lookup(id).Value;
        Assert.That(login.Username, Is.EqualTo("Before"), "The name stays, to log in again with it");
        Assert.That(login.Token.IsTimeExpired(), Is.True);
        cfg.Close();
    }

    [Test]
    public void OtherThingsThatWindowsEncryptedAreNotTakenForALogin()
    {
        Assert.That(ProtectedText.Unprotect("plain"), Is.Null);
        if (!OperatingSystem.IsWindows())
            Assert.Ignore("Only on Windows");

        var one = ProtectedText.Protect("Grüße 🚀")!;
        Assert.That(ProtectedText.Protect("Grüße 🚀"), Is.Not.EqualTo(one), "Equal texts must not look equal");
        Assert.That(ProtectedText.Unprotect(one), Is.EqualTo("Grüße 🚀"));
        var changed = Convert.FromBase64String(one[5..]);
        changed[^1] ^= 1;
        Assert.That(ProtectedText.Unprotect("win1:" + Convert.ToBase64String(changed)), Is.Null);
    }

    /// <summary>We write account numbers in capitals. Something else that wrote one must not leave a login readable.</summary>
    [Test]
    public void AnAccountNumberInSmallLettersIsTheSame()
    {
        SaveAsBefore();
        using (var con = new SqliteConnection(Connection))
        {
            con.Execute("UPDATE Login SET UserId = LOWER(UserId)");
        }

        var cfg = Load();
        Assert.That(cfg.Logins.Items.Single().Token.Token, Is.EqualTo(Token));
        cfg.Close();
        if (OperatingSystem.IsWindows())
            Assert.That(ReadFile(), Does.Not.Contain(Token));
    }

    /// <summary>It must not send something it can't read to the account service.</summary>
    [Test]
    public void AnOlderVersionOnlySeesALoginThatHasExpired()
    {
        if (!OperatingSystem.IsWindows())
            Assert.Ignore("Only on Windows");

        SaveAsBefore();
        Load().Close();
        var (token, expires) = ReadAsBefore();
        Assert.That(token, Is.Empty);
        Assert.That(new LoginToken(token, expires).IsTimeExpired(), Is.True);

        // The player logs in there, and comes back to this one.
        using (var con = new SqliteConnection(Connection))
        {
            con.Execute("UPDATE Login SET Token = 'from-before', Expires = @expires", new { expires = DateTimeOffset.UtcNow.AddDays(3) });
        }

        var cfg = Load();
        Assert.That(cfg.Logins.Items.Single().Token.Token, Is.EqualTo("from-before"), "The newer of the two");
        cfg.Close();
        Assert.That(ReadAsBefore().Token, Is.Empty);
        Assert.That(ReadFile(), Does.Not.Contain("from-before"));
    }

    [Test]
    public void OldLoginsAreErasedAlsoWithoutAnyAccount()
    {
        SaveAsBefore();
        using (var con = new SqliteConnection(Connection))
        {
            con.Open();
            con.Execute("PRAGMA secure_delete = OFF");
            con.Execute("DELETE FROM Login");
        }

        Assert.That(ReadFile(), Does.Contain(Token));
        Load().Close();
        Assert.That(ReadFile(), Does.Not.Contain(Token));
    }

    [Test]
    public void ErasingIsTriedAgainUntilItWorkedOnce()
    {
        SaveAsBefore();
        var real = DataManager.WriteAnew;
        var tries = 0;
        try
        {
            DataManager.WriteAnew = _ =>
            {
                tries++;
                throw new SqliteException("The file is in use", 5);
            };
            var cfg = Load();
            Assert.That(cfg.Logins.Items.Single().Token.Token, Is.EqualTo(Token), "Gantry starts anyway");
            cfg.Close();
            Assert.That(ReadFile(), Does.Contain(Token));

            DataManager.WriteAnew = con =>
            {
                tries++;
                real(con);
            };
            Load().Close();
            Assert.That(ReadFile().Contains(Token), Is.EqualTo(!OperatingSystem.IsWindows()), "On Linux the login itself is still in there");
            Load().Close();
            Assert.That(tries, Is.EqualTo(2), "Not at every start");
        }
        finally
        {
            DataManager.WriteAnew = real;
        }
    }

    /// <summary>A guard for the source: nobody writes a login into a log.</summary>
    [Test]
    public void NoLogLineNamesASecret()
    {
        var found = Directory.GetFiles(Source(), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), @"\bLog\.\w+\((?:[^;""]|""[^""]*"")*;").Select(m => (File: Path.GetFileName(f), Text: m.Value)))
            // The words in quotes are only the message.
            .Where(l => Regex.IsMatch(Regex.Replace(l.Text, "\"[^\"]*\"", ""), @"(?i)password|\.Token\b|authorization|\bkeyText\b|privateKey|\bUsername\b|\.UserId\b"))
            .Select(l => $"{l.File}: {l.Text}");
        Assert.That(found, Is.Empty);
    }

    [Test]
    public void NoNameGetsIntoTheLog()
    {
        Assert.That(new LoginInfo { UserId = Guid.NewGuid(), Username = "JunoMarsh", Token = new LoginToken("t", default) }.ToString(), Does.Not.Contain("Juno"));
        var command = new ProcessStartInfo("game") { ArgumentList = { "--username", "JunoMarsh", "--connect-address", "udp://x.test:1212" } };
        Assert.That(Connector.DescribeCommand(command), Is.EqualTo("game [0] --username [1] [name] [2] --connect-address [3] udp://x.test:1212"));
    }

    private static string Source([CallerFilePath] string thisFile = "") => Path.Combine(Path.GetDirectoryName(thisFile)!, "..", "SS14.Launcher");
}

[TestFixture]
public sealed class GameMemoryTests
{
    private const long Gigabyte = 1024L * 1024 * 1024;

    [TestCase(true, 12, 32, true)]
    [TestCase(true, 8, 12, true)]
    [TestCase(true, 4, 32, false)]
    [TestCase(true, 12, 8, false)]
    [TestCase(false, 12, 32, false)]
    public void OnlyAPcWithRoomForItUsesSeveralCores(bool isWanted, int processors, int gigabytes, bool expected)
    {
        Assert.That(GameMemory.UseSeveralCores(isWanted, processors, gigabytes * Gigabyte), Is.EqualTo(expected));
    }
}

/// <summary>Downloads that stall, break off or have a limit. The settings are for all downloads, so these don't run next to others.</summary>
[TestFixture]
[NonParallelizable]
public sealed class DownloadPaceTests
{
    [TearDown]
    public void StartOver()
    {
        DownloadPace.StallTime = TimeSpan.FromSeconds(60);
        DownloadPace.Limit = 0;
    }

    private sealed class Silent : Stream
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => 0; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Test]
    public async Task SilenceIsNoticed()
    {
        DownloadPace.StallTime = TimeSpan.FromMilliseconds(100);
        var error = await Assert.CatchAsync<LauncherException>(() => Read(CancellationToken.None));
        Assert.That(error!.Code, Is.EqualTo(ErrorCodes.NetDownloadInterrupted));
        Assert.That(Updater.IsWorthAnotherTry(error), Is.True);
    }

    private static Task Read(CancellationToken cancel) => new BandwidthStream(new Silent()).ReadExactlyAsync(new byte[10], cancel).AsTask();

    /// <summary>What the list of game files reads through. The game is downloaded that way from most servers.</summary>
    [Test]
    public async Task AResetConnectionIsNotADiskProblem()
    {
        using var http = new TestHttp { Files = { ["https://x.test/a"] = new byte[100] }, BreaksOff = { ["https://x.test/a"] = 1 } };
        using var client = new HttpClient(http);
        using var response = await client.GetAsync("https://x.test/a", HttpCompletionOption.ResponseHeadersRead);
        await using var stream = new BandwidthStream(await response.Content.ReadAsStreamAsync());
        var error = await Assert.CatchAsync<LauncherException>(() => stream.CopyToAsync(Stream.Null));
        Assert.That(Updater.IsWorthAnotherTry(error!), Is.True);
        Assert.That(Updater.IsWorthAnotherTry(new IOException("The disk")), Is.False);
    }

    [Test]
    public async Task CancellingIsNotSilence()
    {
        using var cancel = new CancellationTokenSource(50);
        await Assert.CatchAsync<OperationCanceledException>(() => Read(cancel.Token));
    }

    [Test]
    public async Task TheLimitIsKeptByAllDownloadsTogether()
    {
        DownloadPace.Limit = 400_000;
        var start = Stopwatch.GetTimestamp();
        await Task.WhenAll(Read(), Read());
        Assert.That(Stopwatch.GetElapsedTime(start).TotalSeconds, Is.InRange(0.9, 10), "400 kB at 400 kB/s");

        static async Task Read()
        {
            using var source = new BandwidthStream(new MemoryStream(new byte[200_000]));
            using var target = new MemoryStream();
            await source.CopyToAsync(target);
            Assert.That(target.Length, Is.EqualTo(200_000));
        }
    }

    [Test]
    public void OnlyABrokenConnectionIsWorthAnotherTry()
    {
        Assert.That(Updater.IsWorthAnotherTry(new HttpRequestException("reset")), Is.True);
        Assert.That(Updater.IsWorthAnotherTry(new EndOfStreamException()), Is.True);
        Assert.That(Updater.IsWorthAnotherTry(new HttpRequestException("busy", null, HttpStatusCode.ServiceUnavailable)), Is.True);
        Assert.That(Updater.IsWorthAnotherTry(new HttpRequestException("gone", null, HttpStatusCode.NotFound)), Is.False);
        Assert.That(Updater.IsWorthAnotherTry(new LauncherException("full", ErrorCodes.IoDiskFull)), Is.False);
        Assert.That(Updater.IsWorthAnotherTry(new UpdateException("hash", ErrorCodes.UpdBlobHash)), Is.False);
        Assert.That(Updater.IsWorthAnotherTry(new InvalidOperationException()), Is.False);
    }
}

[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public sealed class LogFileTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gantry-logs-").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    private string At(string name) => Path.Combine(_folder, name);

    [Test]
    public void TheLogsOfTheLastTwentyGamesStay()
    {
        var path = At("client.stdout.log");
        for (var i = 0; i < 25; i++)
        {
            GameLogFiles.Rotate(path);
            File.WriteAllText(path, $"game {i}");
            File.SetLastWriteTime(path, new DateTime(2026, 12, 27, 18, 0, i));
        }

        Assert.That(File.ReadAllText(path), Is.EqualTo("game 24"));
        var older = GameLogFiles.Older(path).ToList();
        Assert.That(older, Has.Count.EqualTo(GameLogFiles.Kept - 1));
        Assert.That(File.ReadAllText(older[0]), Is.EqualTo("game 23"));
        Assert.That(Path.GetFileName(older[0]), Is.EqualTo("client.stdout.2026-12-27_18-00-23.log"));

        // An empty one says nothing.
        File.WriteAllText(path, "");
        GameLogFiles.Rotate(path);
        Assert.That(GameLogFiles.Older(path).Count(), Is.EqualTo(older.Count));
    }

    [Test]
    public void TheFileForStaffHoldsNothingOfThePlayer()
    {
        File.WriteAllText(At("launcher-20261225.log"), "too old");
        File.WriteAllText(At("launcher-20261226.log"), "yesterday");
        File.WriteAllText(At("launcher-20261227.log"), "JunoMarsh logged in from 203.0.113.7\nToken: abc\n");
        File.WriteAllText(At("client.stdout.log"), string.Join('\n', Enumerable.Range(0, 9000).Select(i => $"line {i}")));
        File.WriteAllText(At("client.stderr.log"), @"at C:\Users\Juno\x.cs");
        File.WriteAllText(At("settings.db"), "never this one");

        // Gantry writes to its own log at the same time.
        using var open = new FileStream(At("launcher-20261227.log"), FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
        var file = StaffLogs.Create(_folder, At("for staff"), new Scrubber(["JunoMarsh"], [], @"C:\Users\Juno"), DateTimeOffset.UtcNow);

        using var zip = ZipFile.OpenRead(file);
        Assert.That(zip.Entries.Select(e => e.Name), Is.EquivalentTo(new[]
        {
            "about.txt", "launcher-20261227.log", "launcher-20261226.log", "client.stdout.log", "client.stderr.log"
        }));
        Assert.That(Read("launcher-20261227.log"), Does.Contain("[name] logged in from [address]").And.Contain("Token: [removed]"));
        Assert.That(Read("client.stderr.log"), Does.Contain("[home]").And.Not.Contain("Juno"));
        Assert.That(Read("client.stdout.log"), Does.Contain("line 8999").And.Not.Contain("line 3999\n"));

        string Read(string name) => ReadEntry(zip, name);
    }

    private static string ReadEntry(ZipArchive zip, string name)
    {
        using var reader = new StreamReader(zip.GetEntry(name)!.Open());
        return reader.ReadToEnd();
    }

    [Test]
    public void AccountsThatWereRemovedAreTakenOutOfOlderLogs()
    {
        File.WriteAllText(At("launcher-20261227.log"), string.Join('\n',
            "[DBG] Launch command: loader [0] a [1] --username [2] LongGone [3] --cvar",
            "[DBG] Token for \"AlsoGone/9e4b31a2-0d24-4f0b-9d5c-0a4f6b8f2f11\" still valid? True",
            "[DBG] Refreshing token for Third_1/9e4b31a2-0d24-4f0b-9d5c-0a4f6b8f2f12"));
        File.WriteAllText(At("client.stdout.log"), "[INFO] LongGone joined, and AlsoGone too");
        var file = StaffLogs.Create(_folder, At("for staff"), new Scrubber([], [], ""), DateTimeOffset.UtcNow);

        using var zip = ZipFile.OpenRead(file);
        var launcher = ReadEntry(zip, "launcher-20261227.log");
        Assert.That(launcher, Does.Not.Contain("Gone").And.Not.Contain("Third").And.Contain("[2] [name] [3] --cvar").And.Contain("still valid?"));
        Assert.That(ReadEntry(zip, "client.stdout.log"), Is.EqualTo("[INFO] [name] joined, and [name] too\n"));
    }

    /// <summary>Half of a secret isn't recognized any more, so nothing is cut before it was cleaned.</summary>
    [Test]
    public void ASecretAcrossTheCutIsTakenOut([Range(1, 12)] int before)
    {
        const string secret = "JunoMarshSecret";
        var scrubber = new Scrubber([], [secret], "");
        File.WriteAllText(At("launcher-20261227.log"), new string('x', 2000 - before) + " " + secret + " end");
        using (var zip = ZipFile.OpenRead(StaffLogs.Create(_folder, At("for staff"), scrubber, DateTimeOffset.UtcNow)))
        {
            Assert.That(ReadEntry(zip, "launcher-20261227.log"), Does.Not.Contain("J"));
        }

        var errors = GameLog.FindErrors("[ERRO] " + new string('x', 393 - before) + " " + secret + " end", "");
        var report = CrashReport.Write("K7Q2-9XWM", new GameEnd(1, false, DateTimeOffset.UtcNow, TimeSpan.Zero, null, null), null, errors, scrubber);
        Assert.That(report.Split('\n')[^1], Does.StartWith("[ERRO] xxx").And.Not.Contain("J"));
    }

    [Test]
    public void ReadingTheEndOfALogBeginsWithAWholeLine()
    {
        File.WriteAllText(At("a.log"), "one JunoMarsh\ntwo\nthree");
        Assert.That(LogEnd.Read(At("a.log"), 14), Is.EqualTo(new[] { "two", "three" }));
        Assert.That(LogEnd.Read(At("a.log"), 1000), Has.Count.EqualTo(3));
    }
}

[TestFixture]
public sealed class ContentCareTests
{
    [Test]
    public void OnlyDamagedFilesAndTheirVersionsAreDeleted()
    {
        new ContentManager().Initialize();
        using var con = ContentManager.GetSqliteConnection();
        con.Execute("DELETE FROM ContentVersion; DELETE FROM Content; DELETE FROM RunningClient");
        con.Execute("INSERT INTO ContentVersion (Id, Hash, LastUsed) VALUES (801, x'01', '2026-01-01'), (802, x'02', '2026-01-02')");
        Add(801, 8011, "a", "fine"u8.ToArray(), "fine"u8.ToArray());
        Add(801, 8012, "b", "good"u8.ToArray(), "evil"u8.ToArray());
        Add(802, 8013, "a", "also fine"u8.ToArray(), "also fine"u8.ToArray());
        Add(802, 8014, "z", Encoding.UTF8.GetBytes(new string('x', 5000)), Deflate(Encoding.UTF8.GetBytes(new string('x', 5000))), 1);
        try
        {
            Assert.That(ContentCare.Check(null, CancellationToken.None), Is.EqualTo(new ContentCheckResult(4, 1)));
            Assert.That(con.Query<long>("SELECT Id FROM ContentVersion"), Is.EqualTo(new long[] { 802 }));
            Assert.That(con.Query<long>("SELECT Id FROM Content ORDER BY Id"), Is.EqualTo(new long[] { 8011, 8013, 8014 }));
            Assert.That(ContentCare.Check(null, CancellationToken.None), Is.EqualTo(new ContentCheckResult(3, 0)));

            // This process stands for a game that runs.
            var self = Process.GetCurrentProcess();
            con.Execute("INSERT INTO RunningClient (ProcessId, MainModule, UsedVersion) VALUES (@Id, @FileName, 802)", new { self.Id, self.MainModule!.FileName });
            Assert.That(ContentCare.Check(null, CancellationToken.None).IsGameRunning, Is.True);
        }
        finally
        {
            con.Execute("DELETE FROM RunningClient; DELETE FROM ContentVersion; DELETE FROM Content");
        }

        void Add(int version, int id, string path, byte[] expected, byte[] data, int compression = 0)
        {
            var hash = new byte[32];
            CryptoGenericHashBlake2B.Hash(hash, expected, ReadOnlySpan<byte>.Empty);
            con.Execute("INSERT INTO Content (Id, Hash, Size, Compression, Data) VALUES (@id, @hash, @size, @compression, @data)",
                new { id, hash, size = expected.Length, compression, data });
            con.Execute("INSERT INTO ContentManifest (VersionId, Path, ContentId) VALUES (@version, @path, @id)", new { version, path, id });
        }
    }

    private static byte[] Deflate(byte[] data)
    {
        using var result = new MemoryStream();
        using (var deflate = new DeflateStream(result, CompressionMode.Compress))
        {
            deflate.Write(data);
        }

        return result.ToArray();
    }
}

[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class GameChangesTests
{
    private const string Changes = """
        Name: Test
        Order: 1
        Entries:
        - author: Juno
          changes:
          - message: Doors
              open again.
            type: Fix
          - { message: More ships, type: Add }
          id: 1
          time: '2026-12-20T10:00:00.0000000+00:00'
          url: https://x.test/1
        - author: Marsh
          changes:
          - message: Less noise
            type: Tweak
          id: 2
          time: '2026-12-22T10:00:00.0000000+00:00'
        - author: Nobody
          changes: []
          id: 3
          time: '2026-12-23T10:00:00.0000000+00:00'
        """;

    [Test]
    public void TheNewestComeFirst()
    {
        var changes = GameChanges.Read(Changes, "test");
        Assert.That(changes.Select(c => c.Author), Is.EqualTo(new[] { "Marsh", "Juno" }));
        Assert.That(changes[1].Changes, Is.EqualTo(new[] { ("Fix", "Doors open again."), ("Add", "More ships") }));

        var page = GameChanges.ToPage(changes, k => k);
        Assert.That(page.Blocks.OfType<GuideHeading>().Count(), Is.EqualTo(2));
        Assert.That(page.Blocks.OfType<GuideParagraph>().First().Texts.Select(t => t.Text), Is.EqualTo(new[] { "Tweak: ", "Less noise" }));
    }

    [TestCase("AdminOnly: true\n")]
    [TestCase("[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[")]
    [TestCase("Entries: &a [*a, *a]\nx: ")]
    [TestCase("Entries:\n- changes: 5\n  time: nonsense\ny: ")]
    public void WhatIsForStaffOrBrokenIsLeftOut(string before)
    {
        Assert.That(GameChanges.Read(before + (before.StartsWith("AdminOnly") ? Changes : "z"), "test"), Is.Empty);
    }

    [Test]
    public void AnEntryWithEndlessChangesIsCutShort()
    {
        var yaml = new StringBuilder("Entries:\n- author: A\n  time: '2026-12-22T10:00:00+00:00'\n  changes:\n");
        for (var i = 0; i < 20_000; i++)
        {
            yaml.Append("  - { type: Add, message: ").Append('x', 2000).Append(" }\n");
        }

        yaml.Append("- { author: B, time: '2026-12-21T10:00:00+00:00', changes: [ { type: Fix, message: y } ] }\n");
        var changes = GameChanges.Read(yaml.ToString(), "test");
        Assert.That(changes.Sum(c => c.Changes.Count), Is.EqualTo(GameChanges.MaxChanges));
        Assert.That(changes.SelectMany(c => c.Changes).Max(c => c.Text.Length), Is.LessThan(1010));
    }

    private sealed class Lists(Dictionary<string, string> files) : IGameFiles
    {
        public IEnumerable<(string Path, byte[] Data)> ReadAll(string folder, string end, int maxSize) => files.Select(f => (f.Key, Encoding.UTF8.GetBytes(f.Value)));
        public byte[]? Read(string path, int maxSize) => null;
    }

    [Test]
    public void TheListThatIsStillWrittenToIsTaken()
    {
        var found = GameChanges.Load(new Lists(new Dictionary<string, string>
        {
            ["Changelog/Old.yml"] = Changes.Replace("2026-", "2024-"),
            ["Changelog/Ours.yml"] = Changes.Replace("Marsh", "Ours"),
            ["Changelog/Admin.yml"] = "AdminOnly: true\n" + Changes.Replace("2026-", "2027-"),
            ["Changelog/Parts/x.yml"] = Changes.Replace("2026-", "2028-")
        }));
        Assert.That(found[0].Author, Is.EqualTo("Ours"));
    }
}
