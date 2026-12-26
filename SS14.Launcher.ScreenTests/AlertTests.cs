// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.VisualTree;
using NUnit.Framework;
using SS14.Launcher.Models.Alerts;
using SS14.Launcher.Models.Data;
using SS14.Launcher.Models.ServerStatus;
using SS14.Launcher.ViewModels;
using static SS14.Launcher.ScreenTests.LauncherSession;
using static SS14.Launcher.ScreenTests.ScreenTests;

namespace SS14.Launcher.ScreenTests;

[TestFixture]
[NonParallelizable]
public sealed class AlertTests
{
    private static readonly double[] TextScales = [1, 1.25];

    private sealed class FakeDesktop : IDesktopAlerts
    {
        public readonly List<(string Title, string Text)> Shown = [];
        public bool IsSupported { get; set; } = true;
        public bool IsScreenTaken { get; set; }
        public void Show(IntPtr window, string title, string text) => Shown.Add((title, text));
    }

    private static Task Try(Action<AlertsViewModel, FakeDesktop, State> action) => Run(() =>
    {
        try
        {
            var desktop = new FakeDesktop();
            var state = new State();
            action(new AlertsViewModel(Config, desktop, () => state.IsPlaying, () => state.IsInFront, () => IntPtr.Zero), desktop, state);
        }
        finally
        {
            foreach (var setting in new[] { CVars.AlertNewShift, CVars.AlertServerBack, CVars.AlertUpdate })
            {
                Config.SetCVar(setting, false);
            }
        }

        return Task.CompletedTask;
    });

    private sealed class State
    {
        public bool IsPlaying;
        public bool IsInFront;
    }

    [Test]
    public Task WithoutASwitchThereIsNothing() => Try((alerts, desktop, _) =>
    {
        foreach (var news in Enum.GetValues<WatchNews>())
        {
            alerts.OnServerNews("Wolfgate", news);
        }

        alerts.OnNewVersion("0.99.0");
        Assert.That(desktop.Shown, Is.Empty);
        Assert.That(alerts.WaitsForServer, Is.False);
    });

    [Test]
    public Task EachSwitchBringsItsOwn() => Try((alerts, desktop, _) =>
    {
        alerts.NewShift = true;
        alerts.OnServerNews("Wolfgate", WatchNews.Back);
        Assert.That(desktop.Shown, Is.Empty);
        alerts.OnServerNews("Wolfgate", WatchNews.NewRound);
        alerts.OnServerNews("Wolfgate", WatchNews.BackWithNewRound);
        Assert.That(desktop.Shown, Is.EqualTo(new[] { ("Wolfgate", "A new shift begins."), ("Wolfgate", "The server is back, with a new shift.") }));

        desktop.Shown.Clear();
        alerts.NewShift = false;
        alerts.ServerBack = true;
        alerts.OnServerNews("Wolfgate", WatchNews.NewRound);
        alerts.OnServerNews("Wolfgate", WatchNews.Back);
        Assert.That(desktop.Shown, Is.EqualTo(new[] { ("Wolfgate", "The server is back.") }));

        desktop.Shown.Clear();
        alerts.Update = true;
        alerts.OnNewVersion("0.99.0");
        alerts.OnNewVersion("0.99.0");
        Assert.That(desktop.Shown, Is.EqualTo(new[] { ("Gantry 0.99.0 Is Out", "Open Gantry to install it.") }), "Once for each version");
    });

    [Test]
    public Task DuringAGameTheyAreDroppedAndNotShownLater() => Try((alerts, desktop, state) =>
    {
        alerts.NewShift = alerts.Update = true;
        Assert.That(alerts.WaitsForServer, Is.True);

        state.IsPlaying = true;
        Assert.That(alerts.WaitsForServer, Is.False, "The server isn't even asked for it");
        alerts.OnServerNews("Wolfgate", WatchNews.NewRound);
        alerts.OnNewVersion("0.99.0");

        state.IsPlaying = false;
        alerts.OnNewVersion("0.99.0");
        Assert.That(desktop.Shown, Is.Empty);
    });

    [Test]
    public Task NothingIsShownOverAFullScreenOrToSomebodyWhoIsLooking() => Try((alerts, desktop, state) =>
    {
        alerts.NewShift = true;
        desktop.IsScreenTaken = true;
        alerts.OnServerNews("Wolfgate", WatchNews.NewRound);

        desktop.IsScreenTaken = false;
        state.IsInFront = true;
        alerts.OnServerNews("Wolfgate", WatchNews.NewRound);
        Assert.That(desktop.Shown, Is.Empty);
    });

    [Test]
    public Task Settings([ValueSource(nameof(TextScales))] double scale) => Run(async () =>
    {
        SignIn();
        var (window, viewModel) = OpenWindow(scale);
        viewModel.OptionsTab.Alerts = new AlertsViewModel(Config, new FakeDesktop(), () => false, () => false, () => IntPtr.Zero) { NewShift = true };
        window.Height = 960;
        viewModel.SelectedIndex = viewModel.Tabs.ToList().IndexOf(viewModel.OptionsTab);
        await Settle();
        window.GetVisualDescendants().OfType<ScrollViewer>()
            .Last(s => s.IsEffectivelyVisible && s.Extent.Height > s.Viewport.Height + 50).ScrollToEnd();
        await Check(window, "settings-alerts", scale);

        // On a system without them the switches aren't there.
        viewModel.OptionsTab.Alerts = new AlertsViewModel(Config, new FakeDesktop { IsSupported = false }, () => false, () => false, () => IntPtr.Zero);
        await Settle();
        Assert.That(window.GetVisualDescendants().OfType<TextBlock>().Any(b => b.IsEffectivelyVisible && b.Text == "Alert for a New Shift"), Is.False);
        Config.SetCVar(CVars.AlertNewShift, false);
        window.Close();
    });
}
