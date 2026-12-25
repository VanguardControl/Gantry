// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Linq;
using NUnit.Framework;
using SS14.Launcher.Models.Checks;
using SS14.Launcher.Models.ServerStatus;

namespace SS14.Launcher.Tests;

[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public class ServerWatchTests
{
    private static readonly WebResult TimedOut = new(WebState.TimedOut);

    private readonly ServerWatch _watch;
    private DateTimeOffset _now = new(2026, 12, 25, 20, 0, 0, TimeSpan.Zero);
    private double _roll;

    public ServerWatchTests()
    {
        _watch = new ServerWatch(() => _now, () => _roll);
    }

    private void Later(double minutes) => _now += TimeSpan.FromMinutes(minutes);

    private double Pause(bool isMinimized = false) => _watch.GetPause(isMinimized).TotalSeconds;

    [Test]
    public void OneLostQuestionIsNotOffline()
    {
        _watch.NoteAnswer(7);
        Later(1);
        _watch.NoteFailure(TimedOut);
        Assert.That(_watch.State, Is.EqualTo(WatchState.Online));
        Assert.That(Pause(), Is.EqualTo(5), "The next question decides, so it comes soon");

        Later(0.1);
        _watch.NoteAnswer(7);
        Assert.That(_watch.SilentSince, Is.Null);
        Assert.That(_watch.BackSince, Is.Null, "It was never away");
    }

    [Test]
    public void ASilenceStartsWithTheFirstLostQuestion()
    {
        _watch.NoteAnswer(7);
        var last = _now;
        Later(1);
        var first = _now;
        _watch.NoteFailure(TimedOut);
        Later(0.1);
        _watch.NoteFailure(new WebResult(WebState.Refused));

        Assert.That(_watch.State, Is.EqualTo(WatchState.Silent));
        Assert.That(_watch.SilentSince, Is.EqualTo(first));
        Assert.That(_watch.LastAnswer, Is.EqualTo(last));
        Assert.That(_watch.Reason!.State, Is.EqualTo(WebState.Refused), "The newest reason counts");
    }

    [Test]
    public void AServerThatNeverAnsweredIsOfflineAtOnce()
    {
        _watch.NoteFailure(TimedOut);
        Assert.That(_watch.State, Is.EqualTo(WatchState.Silent));
        Assert.That(_watch.LastAnswer, Is.Null);

        // We don't know what was before, so this is no comeback.
        _watch.NoteAnswer(7);
        Assert.That(_watch.BackSince, Is.Null);
    }

    [TestCase(7, 8, true)]
    [TestCase(7, 7, false)]
    [TestCase(null, 8, null)]
    [TestCase(7, null, null)]
    public void TheRoundTellsWhatIsNewAfterwards(int? before, int? after, bool? expected)
    {
        _watch.NoteAnswer(before);
        _watch.NoteFailure(TimedOut);
        _watch.NoteFailure(TimedOut);
        Later(5);
        _watch.NoteAnswer(after);

        Assert.That(_watch.BackSince, Is.EqualTo(_now));
        Assert.That(_watch.HasNewRound, Is.EqualTo(expected));
        Later(31);
        Assert.That(_watch.BackSince, Is.Null, "After a while it is no news any more");
    }

    [Test]
    public void TheQuestionsGetRarer()
    {
        _watch.NoteFailure(TimedOut);
        Assert.That(Pause(), Is.EqualTo(30));
        Later(11);
        Assert.That(Pause(), Is.EqualTo(60));
        Later(60);
        Assert.That(Pause(), Is.EqualTo(300));
        Assert.That(Pause(isMinimized: true), Is.EqualTo(300));

        _watch.NoteAnswer(1);
        Assert.That(Pause(), Is.EqualTo(60));
        Assert.That(Pause(isMinimized: true), Is.EqualTo(300));
    }

    [Test]
    public void LaunchersThatStartTogetherDriftApart()
    {
        _watch.NoteFailure(TimedOut);
        var pauses = Enumerable.Range(0, 11).Select(i =>
        {
            _roll = i / 10.0;
            return Pause();
        }).ToArray();

        Assert.That(pauses, Is.Unique.And.Ordered);
        Assert.That(pauses, Has.All.InRange(30, 45));
    }
}
