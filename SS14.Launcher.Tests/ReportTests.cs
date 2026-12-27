// SPDX-License-Identifier: AGPL-3.0-or-later
#nullable enable

using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using SS14.Launcher.Models.Data;
using SS14.Launcher.Models.Reports;

namespace SS14.Launcher.Tests;

[TestFixture]
[Parallelizable(ParallelScope.All)]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public sealed class ReportTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gantry-reports-").FullName;
    private DateTimeOffset _now = new(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);

    public void Dispose() => Directory.Delete(_folder, true);

    // ---- What is taken out ----

    private static readonly Scrubber Scrubber = new(
        ["JunoMarsh", "juno", "MARSH-PC", "al"], ["s3cr3tT0ken", "9e4b31a2-0d24-4f0b-9d5c-0a4f6b8f2f11"], @"C:\Users\Juno M");

    [TestCase("JunoMarsh joined as junomarsh", "[name] joined as [name]")]
    [TestCase("host marsh-pc is up", "host [name] is up")]
    [TestCase("the journal is all fine", "the journal is all fine")]
    [TestCase(@"at C:\Users\Juno M\source\Game.cs:line 12", @"at [home]\source\Game.cs:line 12")]
    [TestCase("at c:/users/juno m/AppData/x", "at [home]/AppData/x")]
    [TestCase(@"D:\Users\Some One\file.txt", @"D:\Users\[user]\file.txt")]
    [TestCase("/home/somebody/.local/share", "/home/[user]/.local/share")]
    [TestCase("/home/somebody", "/home/[user]")]
    [TestCase("key s3cr3tt0ken!", "key [removed]!")]
    [TestCase("Authorization: SS14Auth abc.def", "Authorization: [removed] [removed]")]
    [TestCase("ROBUST_AUTH_TOKEN=abc123", "ROBUST_AUTH_TOKEN=[removed]")]
    [TestCase("\"password\": \"hunter2\"", "\"password\": \"[removed]\"")]
    [TestCase("mail juno.marsh+x@example.org", "mail [mail]")]
    [TestCase("user 9E4B31A2-0d24-4f0b-9d5c-0a4f6b8f2f11", "user [removed]")]
    [TestCase("user 11111111-2222-3333-4444-555555555555", "user [id]")]
    [TestCase("from 203.0.113.7:1212", "from [address]:1212")]
    [TestCase("from [2001:db8::1]:1212", "from [[address]]:1212")]
    [TestCase("from 2001:db8:0:1:2:3:4:5", "from [address]")]
    [TestCase("hash 0123456789abcdef0123456789abcdef01234567", "hash [removed]")]
    public void WhatPointsToThePlayerIsTakenOut(string text, string expected)
    {
        Assert.That(Scrubber.Clean(text), Is.EqualTo(expected));
    }

    [TestCase("System.NullReferenceException: Object reference not set to an instance of an object.")]
    [TestCase("   at Robust.Client.GameController.MainLoop(GameLoop loop) in GameController.cs:line 412")]
    [TestCase("   at System.Runtime.CompilerServices.TaskAwaiter.HandleNonSuccessAndDebuggerNotification(Task task)")]
    [TestCase("Engine: lupine-299.2.4-1")]
    [TestCase("Ran for: 1:02:03")]
    [TestCase("12:34:56 std::vector")]
    [TestCase("Exit code: 0xC0000005, access violation")]
    public void WhatExplainsTheCrashStays(string text)
    {
        Assert.That(Scrubber.Clean(text), Is.EqualTo(text));
    }

    [Test]
    public void TheReportHoldsWhatItSaysAndNothingOfThePlayer()
    {
        var end = new GameEnd(unchecked((int)0xE0434352), false, _now, TimeSpan.FromMinutes(83), "lupine-299.2.4-1", "abc");
        var report = CrashReport.Write("K7Q2-9XWM", end, new Uri("ss14s://wolfgate.test"),
            ["[FATL] unhandled: System.Exception: JunoMarsh broke it", @"   at X in C:\Users\Juno M\x.cs:line 1"], Scrubber);

        Assert.That(report, Does.Contain("Number: K7Q2-9XWM"));
        Assert.That(report, Does.Contain("Server: ss14s://wolfgate.test"));
        Assert.That(report, Does.Contain("Engine: lupine-299.2.4-1"));
        Assert.That(report, Does.Contain("Ran for: 1:23:00"));
        Assert.That(report, Does.Contain("[name] broke it"));
        Assert.That(report, Does.Not.Contain("Juno"));
    }

    // ---- How a game ended. The codes of quits and crashes were measured with real clients on both systems. ----

    [TestCase(0, true, GameEndKind.Normal)]
    [TestCase(0, false, GameEndKind.Normal, Description = "hardquit, and an error while starting")]
    [TestCase(3, true, GameEndKind.Normal)]
    [TestCase(134, false, GameEndKind.Crash)]
    [TestCase(137, false, GameEndKind.Crash)]
    [TestCase(139, false, GameEndKind.Crash)]
    [TestCase(1, false, GameEndKind.Crash)]
    [TestCase(143, false, GameEndKind.System)]
    [TestCase(130, false, GameEndKind.System)]
    public void EndsOnLinux(int code, bool saidGoodbye, GameEndKind expected)
    {
        Assert.That(GameEnd.Decide(code, saidGoodbye, isWindows: false), Is.EqualTo(expected));
    }

    [TestCase(0u, true, GameEndKind.Normal)]
    [TestCase(0xC0000005, false, GameEndKind.Crash)]
    [TestCase(0xE0434352, false, GameEndKind.Crash)]
    [TestCase(0x80131623, false, GameEndKind.Crash)]
    [TestCase(0xC00000FD, false, GameEndKind.Crash)]
    [TestCase(1u, false, GameEndKind.Crash)]
    [TestCase(0x40010004u, false, GameEndKind.System)]
    [TestCase(0xC000013A, false, GameEndKind.System)]
    public void EndsOnWindows(uint code, bool saidGoodbye, GameEndKind expected)
    {
        Assert.That(GameEnd.Decide(unchecked((int)code), saidGoodbye, isWindows: true), Is.EqualTo(expected));
    }

    [Test]
    public void TheCodeIsExplained()
    {
        Assert.That(GameEnd.Describe(unchecked((int)0xC0000005), isWindows: true), Is.EqualTo("0xC0000005, access violation"));
        Assert.That(GameEnd.Describe(42, isWindows: true), Is.EqualTo("42"));
        Assert.That(GameEnd.Describe(139, isWindows: false), Is.EqualTo("139, SIGSEGV, access violation"));
    }

    // ---- The game's log ----

    [Test]
    public void OnlyErrorsAreRead()
    {
        const string log = "[INFO] chat: Juno says hello\n[ERRO] res: broken\n   at A.B()\n[INFO] go on\n[FATL] unhandled: X\n   at C.D()\n";
        Assert.That(GameLog.FindErrors(log, "Unhandled exception. X\n"),
            Is.EqualTo(new[] { "[ERRO] res: broken", "   at A.B()", "[FATL] unhandled: X", "   at C.D()", "Unhandled exception. X" }));
    }

    [Test]
    public void ALogWithoutEndIsCutShort()
    {
        var errors = GameLog.FindErrors(string.Join('\n', Enumerable.Range(0, 500).Select(i => $"[ERRO] {i} {new string('x', 1000)}")), "");
        Assert.That(errors, Has.Count.EqualTo(60));
        var end = new GameEnd(1, false, _now, TimeSpan.Zero, null, null);
        Assert.That(CrashReport.Write("K7Q2-9XWM", end, null, errors, Scrubber).Split('\n')[^1], Does.StartWith("[ERRO] 499 ").And.Length.EqualTo(401));
    }

    [Test]
    public void TheGoodbyeIsFoundThroughTheColors()
    {
        var output = Path.Combine(_folder, "out.log");
        File.WriteAllText(output, new string('x', 600_000) + "\n[\u001b[32mINFO\u001b[0m] game: Shutting down! Reason: x\n");
        Assert.That(GameLog.Read(output, Path.Combine(_folder, "none.log")).SaidGoodbye, Is.True);
        File.WriteAllText(output, "[\u001b[31mERRO\u001b[0m] game: no\n");
        var (goodbye, errors) = GameLog.Read(output, Path.Combine(_folder, "none.log"));
        Assert.That(goodbye, Is.False);
        Assert.That(errors, Is.EqualTo(new[] { "[ERRO] game: no" }));
    }

    // ---- What happens after a crash ----

    private GameEnd Crash(int minutes) => new(1, false, _now, TimeSpan.FromMinutes(minutes), null, null);

    [Test]
    public void TheSecondCrashInTenMinutesOnlyOffersAButton()
    {
        var pacing = new CrashPacing(() => _now);
        Assert.That(pacing.Note(Crash(5), hasServer: true), Is.EqualTo(RejoinPlan.Countdown));
        _now += TimeSpan.FromMinutes(9);
        Assert.That(pacing.Note(Crash(5), hasServer: true), Is.EqualTo(RejoinPlan.OnlyButton));
        _now += TimeSpan.FromMinutes(9);
        Assert.That(pacing.Note(Crash(5), hasServer: true), Is.EqualTo(RejoinPlan.OnlyButton), "Counted from the last one");
        _now += TimeSpan.FromMinutes(11);
        Assert.That(pacing.Note(Crash(5), hasServer: true), Is.EqualTo(RejoinPlan.Countdown));
    }

    [Test]
    public void ACrashRightAfterTheStartIsNotRepeated()
    {
        var pacing = new CrashPacing(() => _now);
        Assert.That(pacing.Note(Crash(0), hasServer: true), Is.EqualTo(RejoinPlan.TooEarly));
        Assert.That(new CrashPacing(() => _now).Note(Crash(5), hasServer: false), Is.EqualTo(RejoinPlan.None));
        Assert.That(new CrashPacing(() => _now).Note(Crash(5), hasServer: true, isWanted: false), Is.EqualTo(RejoinPlan.SwitchedOff));
        Assert.That(CVars.RejoinAfterCrash.DefaultValue, Is.True);
    }

    // ---- The history ----

    private JoinHistory History() => new(Path.Combine(_folder, "history.json"), () => _now);

    private JoinEntry Entry(string number) => new() { Number = number, Time = _now, Server = "ss14s://wolfgate.test", Outcome = JoinOutcome.Failed, Code = "SS14L-NET-006" };

    [Test]
    public void TheHistoryIsKeptAndDeleted()
    {
        var history = History();
        history.Note(Entry("A"));
        history.Note(Entry("B"));
        history.Update("A", e => e with { Report = "text" });
        history.Update("gone", e => e with { Report = "text" });

        Assert.That(History().Entries, Is.EqualTo(new[] { Entry("B"), Entry("A") with { Report = "text" } }));
        history.Clear();
        Assert.That(history.Entries, Is.Empty);
        Assert.That(Directory.GetFiles(_folder), Is.Empty);
    }

    [Test]
    public void TheHistoryEndsAfterAHundredEntriesOrThirtyDays()
    {
        var history = History();
        for (var i = 0; i < 105; i++)
        {
            history.Note(Entry($"{i}"));
        }

        Assert.That(history.Entries, Has.Count.EqualTo(100));
        Assert.That(history.Entries[0].Number, Is.EqualTo("104"));
        _now += TimeSpan.FromDays(31);
        history.Note(Entry("new"));
        Assert.That(history.Entries.Single().Number, Is.EqualTo("new"));
    }

    [TestCase("")]
    [TestCase("not json")]
    [TestCase("[null, {}]")]
    [TestCase("null")]
    public void ADamagedHistoryStartsOver(string text)
    {
        File.WriteAllText(Path.Combine(_folder, "history.json"), text);
        var history = History();
        Assert.That(history.Entries, Is.Empty);
        history.Note(Entry("A"));
        Assert.That(History().Entries, Has.Count.EqualTo(1));
    }

    [Test]
    public void NumbersAreShortAndClear()
    {
        var numbers = Enumerable.Range(0, 200).Select(_ => JoinNumber.Create()).ToList();
        Assert.That(numbers, Is.All.Matches($"^[{JoinNumber.Letters}]{{4}}-[{JoinNumber.Letters}]{{4}}$"));
        Assert.That(numbers, Is.Unique);
    }

    [Test]
    public void ANumberFitsWhereTheServerReadsIt()
    {
        Assert.That(JoinNumber.ToIdentifier("K7Q2-9XWM"), Is.EqualTo("K7Q29XWM"u8.ToArray()));
        Assert.That(JoinNumber.ToIdentifier(JoinNumber.Create()), Has.Length.EqualTo(8));
        Assert.That(() => JoinNumber.ToIdentifier("K7Q2"), Throws.ArgumentException);
    }
}
