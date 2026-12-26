// SPDX-License-Identifier: AGPL-3.0-or-later
#nullable enable

using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Threading;
using Dapper;
using Microsoft.Data.Sqlite;
using NUnit.Framework;
using SS14.Launcher.Models;
using SS14.Launcher.Models.ContentManagement;
using SS14.Launcher.Models.Data;

namespace SS14.Launcher.Tests;

/// <summary>
/// A player can go back to an older version of the launcher. It has to work with databases that a newer one has added to.
/// </summary>
[TestFixture]
[NonParallelizable]
public class DatabaseCompatibilityTests
{
    private static readonly string SettingsPath = Path.Combine(LauncherPaths.DirUserData, "settings.db");

    // The last migrations from before going back was possible.
    [TestCase("Models/Data/Migrations", 7)]
    [TestCase("Models/ContentManagement/Migrations", 4)]
    [TestCase("Models/OverrideAssets/Migrations", 1)]
    public void NewMigrationsOnlyAdd(string folder, int lastOld)
    {
        foreach (var file in Directory.GetFiles(Path.Combine(LauncherSource(), folder)))
        {
            var name = Path.GetFileName(file);
            if (int.Parse(Regex.Match(name, @"^Script(\d+)_").Groups[1].Value) <= lastOld)
                continue;

            Assert.That(name, Does.EndWith(".sql"), $"{name} is code, which this test can't check");
            Assert.That(ProblemIn(File.ReadAllText(file)), Is.Null, name);
        }
    }

    [TestCase("CREATE TABLE A (B TEXT NOT NULL); CREATE INDEX C ON A(B);", true)]
    [TestCase("ALTER TABLE A ADD B TEXT;", true)]
    [TestCase("ALTER TABLE A ADD COLUMN B TEXT NOT NULL DEFAULT '';", true)]
    [TestCase("-- We don't DROP anything\nINSERT INTO NewOne (A) VALUES (1);", true)]
    [TestCase("ALTER TABLE A ADD COLUMN B TEXT NOT NULL;", false)]
    [TestCase("ALTER TABLE A RENAME TO B;", false)]
    [TestCase("ALTER TABLE A DROP COLUMN B;", false)]
    [TestCase("DROP TABLE A;", false)]
    [TestCase("DELETE FROM A;", false)]
    [TestCase("UPDATE A SET B = 1;", false)]
    [TestCase("CREATE UNIQUE INDEX C ON Login(UserName);", false)]
    [TestCase("CREATE TRIGGER T AFTER INSERT ON Login BEGIN SELECT 1; END;", false)]
    public void TheRuleTellsAddingFromChanging(string sql, bool allowed)
    {
        Assert.That(ProblemIn(sql) == null, Is.EqualTo(allowed));
    }

    [Test]
    public void SettingsFromANewerVersionStillWork()
    {
        var old = new LoginInfo { UserId = Guid.NewGuid(), Username = "Before", Token = new LoginToken("a", DateTimeOffset.UtcNow.AddDays(9)) };
        Edit(cfg =>
        {
            cfg.AddLogin(old);
            cfg.AddFavoriteServer(new FavoriteServer("Before", $"ss14://{Guid.NewGuid()}.test"));
        }, "SELECT COUNT(*) FROM Login WHERE UserName = 'Before'");

        using (var con = Open())
        {
            foreach (var table in new[] { "Login", "Config", "FavoriteServer", "EngineInstallation", "EngineModule", "ServerFilter", "Hub" })
            {
                con.Execute($"ALTER TABLE {table} ADD COLUMN Future TEXT NOT NULL DEFAULT 'new'");
            }

            con.Execute("UPDATE Login SET Future = 'kept' WHERE UserName = 'Before'");
            con.Execute("CREATE TABLE FutureThing (Id INTEGER PRIMARY KEY, Text TEXT); INSERT INTO FutureThing (Text) VALUES ('kept')");
            con.Execute("INSERT INTO SchemaVersions (ScriptName, Applied) VALUES ('9999_Future', datetime('now'))");
        }

        var address = $"ss14://{Guid.NewGuid()}.test";
        Edit(cfg =>
        {
            Assert.That(cfg.Logins.Lookup(old.UserId).HasValue, Is.True);

            cfg.AddLogin(new LoginInfo { UserId = Guid.NewGuid(), Username = "After", Token = new LoginToken("b", DateTimeOffset.UtcNow.AddDays(9)) });
            cfg.AddFavoriteServer(new FavoriteServer("After", address));
            cfg.AddEngineInstallation(new InstalledEngineVersion("0.0.1-test", "00"));
            cfg.AddEngineModule(new InstalledEngineModule("Test", "0.0.1"));
            cfg.SetCVar(CVars.Language, "eo");
        }, "SELECT COUNT(*) FROM Login WHERE UserName = 'After'");

        var again = new DataManager();
        again.Load();
        Assert.That(again.FavoriteServers.Lookup(address).HasValue, Is.True);
        Assert.That(again.EngineInstallations.Lookup("0.0.1-test").HasValue, Is.True);
        Assert.That(again.EngineModules.Any(m => m.Name == "Test"), Is.True);
        Assert.That(again.GetCVar(CVars.Language), Is.EqualTo("eo"));

        using (var con = Open())
        {
            Assert.That(con.ExecuteScalar<string>("SELECT Future FROM Login WHERE UserName = 'Before'"), Is.EqualTo("kept"));
            Assert.That(con.ExecuteScalar<string>("SELECT Text FROM FutureThing"), Is.EqualTo("kept"));
        }
    }

    [Test]
    public void ContentFromANewerVersionStillOpens()
    {
        new ContentManager().Initialize();
        using (var con = ContentManager.GetSqliteConnection())
        {
            con.Execute("INSERT INTO SchemaVersions (ScriptName, Applied) VALUES ('9999_Future', datetime('now'))");
        }

        Assert.DoesNotThrow(() => new ContentManager().Initialize());
    }

    [TearDown]
    public void StartOver()
    {
        // The other tests share this folder.
        SqliteConnection.ClearAllPools();
        File.Delete(SettingsPath);
        File.Delete(LauncherPaths.PathContentDb);
    }

    /// <summary>Changes the settings and waits until they are on disk, which happens in the background.</summary>
    private static void Edit(Action<DataManager> change, string untilNotZero)
    {
        var cfg = new DataManager();
        cfg.Load();
        change(cfg);
        cfg.CommitConfig();

        using var con = Open();
        Assert.That(
            () => con.ExecuteScalar<long>(untilNotZero),
            Is.Not.Zero.After(10_000, 50),
            "The settings were not saved");
        cfg.Close();
    }

    private static SqliteConnection Open()
    {
        var con = new SqliteConnection($"Data Source={SettingsPath}");
        con.Open();
        return con;
    }

    private static string? ProblemIn(string sql)
    {
        sql = Regex.Replace(sql, @"--[^\n]*|/\*.*?\*/", "", RegexOptions.Singleline);

        foreach (var statement in sql.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (Is(statement, @"^CREATE\s+(TABLE|INDEX)\b") || Is(statement, @"^INSERT\s+INTO\b"))
                continue;

            if (Is(statement, @"^ALTER\s+TABLE\s+\w+\s+ADD\b") && (!Is(statement, @"\bNOT\s+NULL\b") || Is(statement, @"\bDEFAULT\b")))
                continue;

            return $"This could break an older version: {statement}";
        }

        return null;

        static bool Is(string text, string pattern) => Regex.IsMatch(text, pattern, RegexOptions.IgnoreCase);
    }

    private static string LauncherSource([CallerFilePath] string thisFile = "")
    {
        return Path.Combine(Path.GetDirectoryName(thisFile)!, "..", "SS14.Launcher");
    }
}
