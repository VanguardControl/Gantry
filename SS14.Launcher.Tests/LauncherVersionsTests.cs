// SPDX-License-Identifier: AGPL-3.0-or-later
#nullable enable

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using NUnit.Framework;
using SS14.Launcher.Errors;
using SS14.Launcher.Updates;

namespace SS14.Launcher.Tests;

[TestFixture]
[Parallelizable(ParallelScope.All)]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public class LauncherVersionsTests : IDisposable
{
    private const string Program = "bin/Gantry";

    private readonly string _root = Directory.CreateTempSubdirectory("gantry-versions-").FullName;
    private readonly string _starter = Path.GetTempFileName();

    public void Dispose()
    {
        Directory.Delete(_root, true);
        File.Delete(_starter);
    }

    private LauncherVersions Versions(string running, string builtIn = "0.1.0", string? wentBackFrom = null)
        => new(_root, running, _starter, builtIn, wentBackFrom);

    private void Install(string version, string? prefix = null)
    {
        var program = Path.Combine(_root, prefix + version, Program);
        Directory.CreateDirectory(Path.GetDirectoryName(program)!);
        File.WriteAllText(program, version);
    }

    private void Update(string from, string to)
    {
        var versions = Versions(from);
        using var held = versions.TryLock();
        Install(to, ".new-");
        versions.Activate(to);
    }

    /// <summary>A start that never got as far as a window.</summary>
    private string AddTry(string version, int secondsAgo = 60)
    {
        var name = new VersionFolder(_root).AddTry(version)!;
        File.SetLastWriteTimeUtc(Path.Combine(_root, name), DateTime.UtcNow.AddSeconds(-secondsAgo));
        return name;
    }

    private string? Choose(out string? wentBackFrom, string builtIn = "0.1.0")
        => new VersionFolder(_root).Choose(builtIn, Program, out wentBackFrom);

    private string[] Folders() => Directory.GetDirectories(_root).Select(d => Path.GetFileName(d)!).Order().ToArray();

    [TestCase("0.42.0", true)]
    [TestCase("10.0.999999", true)]
    [TestCase(null, false)]
    [TestCase("", false)]
    [TestCase("0.42", false)]
    [TestCase("0.42.0.0", false)]
    [TestCase("0.042.0", false)]
    [TestCase("0.42.-1", false)]
    [TestCase("0.42.0 ", false)]
    [TestCase("0.42.0/..", false)]
    [TestCase("../0.42.0", false)]
    [TestCase("0.42.1000000", false)]
    [TestCase("0.42.\u0661", false)]
    public void OnlyPlainVersionsAreAccepted(string? text, bool valid)
    {
        Assert.That(VersionFolder.IsVersion(text), Is.EqualTo(valid));
    }

    [Test]
    public void WithoutInstalledVersionsTheBuiltInOneStarts()
    {
        Assert.That(Choose(out var wentBackFrom), Is.Null);
        Assert.That(wentBackFrom, Is.Null);
    }

    [Test]
    public void AnUpdateStartsNextTime()
    {
        Update("0.1.0", "0.2.0");
        Assert.That(Choose(out _), Is.EqualTo("0.2.0"));

        Update("0.2.0", "0.10.0");
        Assert.That(Choose(out _), Is.EqualTo("0.10.0"));
        Assert.That(new VersionFolder(_root).ReadState().Previous, Is.EqualTo("0.2.0"));
    }

    [Test]
    public void ANewerDownloadByHandWins()
    {
        Update("0.1.0", "0.2.0");

        Assert.That(Choose(out _, builtIn: "0.2.0"), Is.Null);
        Assert.That(Choose(out _, builtIn: "0.3.0"), Is.Null);
    }

    [Test]
    public void OnlyNewerVersionsCanBeActivated()
    {
        Install("0.1.0", ".new-");

        Assert.Throws<ArgumentException>(() => Versions("0.2.0").Activate("0.1.0"));
        Assert.Throws<ArgumentException>(() => Versions("0.2.0").Activate("0.2.0"));
    }

    [Test]
    public void AfterTwoFailedStartsThePreviousVersionIsBack()
    {
        Update("0.1.0", "0.2.0");
        Update("0.2.0", "0.3.0");
        var folder = new VersionFolder(_root);

        AddTry("0.3.0");
        Assert.That(Choose(out _), Is.EqualTo("0.3.0"));

        AddTry("0.3.0");
        Assert.That(Choose(out var wentBackFrom), Is.EqualTo("0.2.0"));
        Assert.That(wentBackFrom, Is.EqualTo("0.3.0"));

        // The previous one opens its window and makes that permanent.
        Versions("0.2.0", wentBackFrom: "0.3.0").ReportStarted();
        var state = folder.ReadState();
        Assert.That((state.Current, state.Previous, state.Held), Is.EqualTo(("0.2.0", (string?)null, "0.3.0")));
        Assert.That(Choose(out wentBackFrom), Is.EqualTo("0.2.0"));
        Assert.That(wentBackFrom, Is.Null);
    }

    [Test]
    public void IfNoInstalledVersionStartsTheBuiltInOneDoes()
    {
        Update("0.1.0", "0.2.0");
        Update("0.2.0", "0.3.0");
        var folder = new VersionFolder(_root);
        foreach (var version in new[] { "0.2.0", "0.2.0", "0.3.0", "0.3.0" })
        {
            AddTry(version);
        }

        Assert.That(Choose(out var wentBackFrom), Is.Null);
        Assert.That(wentBackFrom, Is.EqualTo("0.3.0"));

        Versions("0.1.0", wentBackFrom: "0.3.0").ReportStarted();
        Assert.That(folder.ReadState().Current, Is.Null);
    }

    [Test]
    public void AVersionThatOpensItsWindowStartsOverWithCounting()
    {
        Update("0.1.0", "0.2.0");
        var folder = new VersionFolder(_root);
        AddTry("0.2.0");

        Versions("0.2.0").ReportStarted();

        Assert.That(folder.TriesOf("0.2.0"), Is.Zero);
    }

    [Test]
    public void AStartThatHandsOverTakesBackOnlyItsOwnTry()
    {
        Update("0.1.0", "0.2.0");
        var folder = new VersionFolder(_root);

        // The first one hangs. The others find it open and leave, in any order.
        AddTry("0.2.0");
        var second = AddTry("0.2.0");
        var third = AddTry("0.2.0");
        new StartTry(folder, third).TakeBack();
        new StartTry(folder, second).TakeBack();

        Assert.That(folder.TriesOf("0.2.0"), Is.EqualTo(1));
        Assert.That(Choose(out _), Is.EqualTo("0.2.0"));

        AddTry("0.2.0");
        Assert.That(Choose(out var wentBackFrom), Is.Null);
        Assert.That(wentBackFrom, Is.EqualTo("0.2.0"));
    }

    [Test]
    public void StartsFromJustNowAreNotCountedYet()
    {
        Update("0.1.0", "0.2.0");
        for (var i = 0; i < 5; i++)
        {
            AddTry("0.2.0", secondsAgo: 1);
        }

        Assert.That(Choose(out _), Is.EqualTo("0.2.0"));

        // A clock that was set back doesn't switch the counting off.
        AddTry("0.2.0", secondsAgo: -3600);
        AddTry("0.2.0", secondsAgo: -3600);
        Assert.That(Choose(out _), Is.Null);
    }

    [Test]
    public void TriesOfOtherVersionsAreLeftAlone()
    {
        AddTry("0.2.0");
        AddTry("10.2.0");
        var folder = new VersionFolder(_root);
        folder.ForgetTries("0.2.0");

        Assert.That(folder.TriesOf("10.2.0"), Is.EqualTo(1));
    }

    [TestCase("state")]
    [TestCase("../outside")]
    [TestCase("try-/../../outside")]
    [TestCase("")]
    [TestCase(null)]
    public void OnlyTriesCanBeTakenBack(string? name)
    {
        // Cases run side by side, so everything stays inside this test's own folder.
        var versions = Directory.CreateDirectory(Path.Combine(_root, "a", "b")).FullName;
        var outside = new[] { Path.Combine(_root, "a", "outside"), Path.Combine(_root, "outside") };
        var state = Path.Combine(versions, "state");
        foreach (var file in outside.Append(state))
        {
            File.WriteAllText(file, "");
        }

        new StartTry(new VersionFolder(versions), name).TakeBack();

        Assert.That(outside.Append(state).Where(File.Exists).Count(), Is.EqualTo(3));
    }

    // Going back wouldn't help, and would hide the real reason.
    [TestCase(nameof(ErrorCodes.IoDiskFull), false)]
    [TestCase(nameof(ErrorCodes.IoCreateDirs), false)]
    [TestCase(nameof(ErrorCodes.IoAccessDenied), false)]
    [TestCase(nameof(ErrorCodes.DbCorrupt), false)]
    [TestCase(nameof(ErrorCodes.DbBusy), false)]
    [TestCase(nameof(ErrorCodes.DbFull), false)]
    [TestCase(nameof(ErrorCodes.DbOpenSettings), false)]
    [TestCase(nameof(ErrorCodes.GenMissingRuntime), false)]
    // A new version can cause these, and the one before it can still work.
    [TestCase(nameof(ErrorCodes.DbMigrateSettings), true)]
    [TestCase(nameof(ErrorCodes.DbMigrateContent), true)]
    [TestCase(nameof(ErrorCodes.DbSettingsCorrupt), true)]
    [TestCase(nameof(ErrorCodes.GenCrash), true)]
    [TestCase(nameof(ErrorCodes.GenMissingLibrary), true)]
    [TestCase(nameof(ErrorCodes.GenNoGraphics), true)]
    public void OnlyWhatMayBeTheFaultOfTheVersionCounts(string error, bool counts)
    {
        var code = (ErrorCode)typeof(ErrorCodes).GetField(error)!.GetValue(null)!;

        Assert.That(StartTry.MayBeFaultOfVersion(code, hasDisplay: true), Is.EqualTo(counts));
    }

    [Test]
    public void WithoutADisplayNoVersionCanOpenAWindow()
    {
        Assert.That(StartTry.MayBeFaultOfVersion(ErrorCodes.GenNoGraphics, hasDisplay: false), Is.False);
    }

    [Test]
    public void AMissingFolderIsSkipped()
    {
        Update("0.1.0", "0.2.0");
        Update("0.2.0", "0.3.0");
        Directory.Delete(Path.Combine(_root, "0.3.0"), true);

        Assert.That(Choose(out _), Is.EqualTo("0.2.0"));
    }

    [TestCase("current=../../evil")]
    [TestCase("current=")]
    [TestCase("nonsense")]
    [TestCase("\0\0\0")]
    public void ADamagedStateMeansTheBuiltInVersion(string text)
    {
        Install("0.2.0");
        File.WriteAllText(Path.Combine(_root, "state"), text);

        Assert.That(Choose(out _), Is.Null);
    }

    [Test]
    public void ACrashBeforeTheLastStepChangesNothing()
    {
        Update("0.1.0", "0.2.0");

        // Unpacked, and once even renamed, but the state was never written.
        Install("0.3.0", ".new-");
        Install("0.4.0");
        File.WriteAllText(Path.Combine(_root, "state.new"), "current=0.4");

        Assert.That(Choose(out _), Is.EqualTo("0.2.0"));

        Versions("0.2.0").Clean();
        Assert.That(Folders(), Is.EqualTo(new[] { "0.2.0" }));

        Update("0.2.0", "0.4.0");
        Assert.That(Choose(out _), Is.EqualTo("0.4.0"));
    }

    [Test]
    public void GoingBackByHand()
    {
        Update("0.1.0", "0.2.0");
        Update("0.2.0", "0.3.0");

        Assert.That(Versions("0.3.0").GetPrevious(), Is.EqualTo("0.2.0"));
        Assert.That(Versions("0.3.0").GoBack(null), Is.EqualTo(GoBackResult.Done));
        Assert.That(Choose(out _), Is.EqualTo("0.2.0"));
        Assert.That(new VersionFolder(_root).ReadState().Held, Is.EqualTo("0.3.0"));

        // And from there to the one the starter came with.
        Assert.That(Versions("0.2.0").GoBack(null), Is.EqualTo(GoBackResult.Done));
        Assert.That(Choose(out _), Is.Null);
        Assert.That(Versions("0.1.0").GoBack(null), Is.EqualTo(GoBackResult.NoPrevious));
    }

    [TestCase("0.2.0", GoBackResult.Done)]
    [TestCase("0.2.1", GoBackResult.BelowMinimum)]
    public void GoingBackStopsAtTheMinimum(string minimum, GoBackResult expected)
    {
        Update("0.1.0", "0.2.0");
        Update("0.2.0", "0.3.0");

        Assert.That(Versions("0.3.0").GoBack(minimum), Is.EqualTo(expected));
        Assert.That(Choose(out _), Is.EqualTo(expected == GoBackResult.Done ? "0.2.0" : "0.3.0"));
    }

    [Test]
    public void TheMinimumAlsoCountsForTheBuiltInVersion()
    {
        Update("0.1.0", "0.2.0");

        Assert.That(Versions("0.2.0").GoBack("0.1.1"), Is.EqualTo(GoBackResult.BelowMinimum));
    }

    [Test]
    public void CleaningKeepsTheCurrentThePreviousAndTheRunningVersion()
    {
        foreach (var version in new[] { "0.2.0", "0.3.0", "0.4.0", "0.5.0", "0.6.0" })
        {
            Install(version);
        }

        Directory.CreateDirectory(Path.Combine(_root, ".old-0.1.9-x"));
        Directory.CreateDirectory(Path.Combine(_root, "something else"));
        new VersionFolder(_root).WriteState(new VersionState("0.6.0", "0.5.0", null));

        Versions("0.3.0").Clean();

        Assert.That(Folders(), Is.EquivalentTo(new[] { "0.3.0", "0.5.0", "0.6.0", "something else" }));
    }

    [Test]
    public void AVersionWhoseGameStillRunsIsLeftAlone()
    {
        // A program that waits, standing in for the game's loader.
        var (source, arguments) = OperatingSystem.IsWindows()
            ? (Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/c ping -n 60 127.0.0.1 > nul")
            : ("/bin/bash", "-c \"sleep 60; true\"");

        var folder = Path.Combine(_root, "0.2.0", "bin");
        var program = Path.Combine(folder, Path.GetFileName(source));
        Directory.CreateDirectory(folder);
        File.Copy(source, program);

        using var process = Process.Start(new ProcessStartInfo(program, arguments) { CreateNoWindow = true })!;
        try
        {
            Versions("0.3.0").Clean();
            Assert.That(process.HasExited, Is.False);
            Assert.That(File.Exists(program), Is.True);
        }
        finally
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
        }

        Assert.That(() =>
        {
            Versions("0.3.0").Clean();
            return Folders();
        }, Is.Empty.After(5000, 100));
    }

    [Test]
    public void OnlyOneGantryChangesVersions()
    {
        Update("0.1.0", "0.2.0");
        var first = Versions("0.2.0");
        var second = Versions("0.2.0");

        using (first.TryLock())
        {
            Install("0.3.0", ".new-");

            Assert.That(second.TryLock(), Is.Null);
            Assert.That(second.GoBack(null), Is.EqualTo(GoBackResult.Busy));

            second.Clean();
            Assert.That(Folders(), Does.Contain(".new-0.3.0"));
        }

        using var held = second.TryLock();
        Assert.That(held, Is.Not.Null);
    }
}
