// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.VisualTree;
using NUnit.Framework;
using Splat;
using SS14.Launcher.Models;
using SS14.Launcher.Models.Reports;
using SS14.Launcher.Utility;
using SS14.Launcher.ViewModels;
using static SS14.Launcher.ScreenTests.LauncherSession;
using static SS14.Launcher.ScreenTests.ScreenTests;

namespace SS14.Launcher.ScreenTests;

[TestFixture]
[NonParallelizable]
public sealed class CrashScreenTests
{
    private static readonly double[] TextScales = [1, 1.25];
    private const string Server = "ss14s://wolfgate.test";

    private static readonly GameEnd End = new(unchecked((int)0xC0000005), false, new DateTimeOffset(2026, 12, 27, 18, 4, 0, TimeSpan.Zero),
        TimeSpan.FromMinutes(83), "lupine-299.2.4-1", "3f9c21");

    private static string Report => CrashReport.Write("K7Q2-9XWM", End, new Uri(Server),
    [
        "[ERRO] res: Unable to load /Textures/_WG/example.rsi",
        "[FATL] unhandled: System.NullReferenceException: Object reference not set to an instance of an object.",
        "   at Content.Client.Example.ExampleSystem.FrameUpdate(Single frameTime) in ExampleSystem.cs:line 41"
    ], new Scrubber(["JunoMarsh"], [], "/home/juno"));

    private static JoinHistory History => Locator.Current.GetRequiredService<JoinHistory>();

    [Test]
    public Task AfterACrash([ValueSource(nameof(TextScales))] double scale) => Run(async () =>
    {
        SignIn();
        var (window, viewModel) = OpenWindow(scale);
        foreach (var plan in Enum.GetValues<RejoinPlan>())
        {
            var end = plan == RejoinPlan.TooEarly ? End with { Played = TimeSpan.FromSeconds(6) } : End;
            viewModel.Crashed = new CrashedViewModel(viewModel, end, plan, plan == RejoinPlan.None ? null : Server, Report);
            await Check(window, $"crash-{plan.ToString().ToLowerInvariant()}", scale);
            Assert.That(viewModel.ShowTab, Is.False);

            // A stray key must not start a game.
            Assert.That((window.FocusManager?.GetFocusedElement() as Button)?.Content, Is.EqualTo(plan switch
            {
                RejoinPlan.Countdown => "Stop",
                RejoinPlan.TooEarly => "Check the Connection",
                _ => "Back"
            }));
        }

        window.Height = 960;
        viewModel.Crashed!.ShowReport();
        await Check(window, "crash-report", scale);
        window.Close();
    });

    [Test]
    public Task TheCountdownJoinsAgainOnce() => Run(async () =>
    {
        SignIn();
        var (window, viewModel) = OpenWindow();
        var crashed = viewModel.Crashed = new CrashedViewModel(viewModel, End, RejoinPlan.Countdown, Server, Report);
        Assert.That(crashed.CountdownText, Is.EqualTo("Joining again in 10 s"));
        for (var i = 0; i < 9; i++)
        {
            crashed.Tick();
        }

        Assert.That(viewModel.ConnectingVM, Is.Null);
        Assert.That(crashed.CountdownText, Is.EqualTo("Joining again in 1 s"));
        crashed.Tick();
        Assert.That(viewModel.Crashed, Is.Null, "The page makes room for the join");
        Assert.That(viewModel.ConnectingVM != null || viewModel.FailedConnection != null, Is.True);
        crashed.Tick();
        await Finish(viewModel);
        window.Close();
    });

    [Test]
    public Task StoppingAndLeavingEndTheCountdown() => Run(async () =>
    {
        SignIn();
        var (window, viewModel) = OpenWindow();
        var crashed = viewModel.Crashed = new CrashedViewModel(viewModel, End, RejoinPlan.Countdown, Server, Report);
        await Settle();
        crashed.Stop();
        await Settle();
        Assert.That(crashed.IsWaiting, Is.True);
        Assert.That((window.FocusManager?.GetFocusedElement() as Button)?.Content, Is.EqualTo("Back"));
        crashed.Tick();
        Assert.That(viewModel.ConnectingVM, Is.Null);

        crashed = viewModel.Crashed = new CrashedViewModel(viewModel, End, RejoinPlan.Countdown, Server, Report);
        viewModel.SelectedIndex = 1;
        Assert.That(viewModel.Crashed, Is.Null);
        Assert.That(crashed.IsCounting, Is.False);
        crashed.Tick();
        Assert.That(viewModel.ConnectingVM, Is.Null);
        window.Close();
    });

    [Test]
    public Task ACrashNeverInterruptsAnotherJoin() => Run(async () =>
    {
        SignIn();
        var (window, viewModel) = OpenWindow();
        viewModel.ConnectingVM = new ConnectingViewModel(new Connector(), viewModel, null, ConnectingViewModel.ConnectionType.Server);
        viewModel.ShowCrash(End, Server, Report);
        Assert.That(viewModel.Crashed, Is.Null);
        viewModel.ConnectingVM = null;
        await Settle();
        window.Close();
    });

    [Test]
    public Task TheHistory([ValueSource(nameof(TextScales))] double scale) => Run(async () =>
    {
        SignIn();
        History.Clear();
        var (window, viewModel) = OpenWindow(scale);
        viewModel.SelectedIndex = viewModel.Tabs.ToList().IndexOf(viewModel.OptionsTab);
        viewModel.OptionsTab.OpenHistory();
        await Check(window, "history-empty", scale);

        // Old entries are thrown out, so these are from today.
        var time = new DateTimeOffset(DateTime.Today);
        var number = 0;
        foreach (var entry in new[]
                 {
                     new JoinEntry { Number = "", Time = time, Server = Server, Outcome = JoinOutcome.Ended, PlayedSeconds = 7300 },
                     new JoinEntry { Number = "", Time = time, Server = Server, Outcome = JoinOutcome.Cancelled },
                     new JoinEntry { Number = "", Time = time, Server = "ss14s://another.test", Outcome = JoinOutcome.Failed, Code = "SS14L-NET-006", Report = "text" },
                     new JoinEntry { Number = "", Time = time, Server = Server, Outcome = JoinOutcome.Crashed, PlayedSeconds = 4980, Report = Report }
                 })
        {
            History.Note(entry with { Number = $"K7Q{++number}-9XWM" });
        }

        viewModel.OptionsTab.OpenHistory();
        await Check(window, "history", scale);
        Assert.That(viewModel.OptionsTab.History.Rows.Select(r => r.OutcomeText), Is.EqualTo(new[]
        {
            "The game crashed after 83 min.", "The join failed. SS14L-NET-006", "Cancelled.", "Played for 121 min."
        }));

        viewModel.OptionsTab.History.Rows[0].ToggleReport();
        window.Height = 960;
        await Check(window, "history-report", scale);

        viewModel.OptionsTab.History.Clear();
        Assert.That(viewModel.OptionsTab.History.IsEmpty, Is.True);
        window.Close();
    });

    [Test]
    public Task AFailedJoinIsInTheHistoryWithTheNumberOnThePage() => Run(async () =>
    {
        SignIn();
        History.Clear();
        var (window, viewModel) = OpenWindow();
        ConnectingViewModel.StartConnect(viewModel, "ss14s://gone.test");
        await Finish(viewModel);

        var entry = History.Entries.Single();
        Assert.That(entry.Outcome, Is.EqualTo(JoinOutcome.Failed));
        Assert.That(entry.Code, Does.StartWith("SS14L-NET-"));
        Assert.That(viewModel.FailedConnection!.CodeText, Does.EndWith($"Number of this try: {entry.Number}"));

        // The check of a failed join belongs to that join.
        viewModel.FailedConnection.Check!.Stop();
        for (var i = 0; i < 50 && viewModel.FailedConnection.Check.IsRunning; i++)
        {
            await Settle();
        }

        viewModel.FailedConnection.Check.Show(new Models.Checks.CheckResult { IsFinished = true });
        Assert.That(History.Entries.Single().Report, Does.Contain($"Number: {entry.Number}"));
        History.Clear();
        window.Close();
    });

    private static async Task Finish(MainWindowViewModel viewModel)
    {
        for (var i = 0; i < 50 && viewModel.ConnectingVM != null; i++)
        {
            await Settle();
        }

        Assert.That(viewModel.FailedConnection, Is.Not.Null, "There is no such server in these tests");
    }
}
