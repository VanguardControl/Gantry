// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using NUnit.Framework;
using Splat;
using SS14.Launcher.Errors;
using SS14.Launcher.Models.Data;
using SS14.Launcher.Updates;
using SS14.Launcher.Utility;
using SS14.Launcher.ViewModels;
using SS14.Launcher.Views;
using static SS14.Launcher.ScreenTests.LauncherSession;
using static SS14.Launcher.ScreenTests.ScreenTests;

namespace SS14.Launcher.ScreenTests;

/// <summary>
/// Everything the player sees of new versions of Gantry, in every state.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class UpdateScreenTests
{
    private static readonly double[] TextScales = [1, 1.25];
    private const string New = UpdateScenario.New;

    private static readonly Dictionary<string, string> NewIsOut = new() { [New] = "everyone" };
    private static readonly Dictionary<string, string> Stopped = new() { [UpdateScenario.Running] = "stopped" };

    /// <summary>Opens the window for a player in this situation, and puts everything back afterwards.</summary>
    private static Task Show(UpdateScenario scenario, double scale, Func<MainWindow, MainWindowViewModel, LauncherUpdater, Task> action) => Run(async () =>
    {
        SignIn();
        var usual = Locator.Current.GetRequiredService<LauncherUpdater>();
        var updater = scenario.CreateUpdater();
        Locator.CurrentMutable.RegisterConstant(updater);
        try
        {
            var (window, viewModel) = OpenWindow(scale);
            await updater.CheckAsync();
            await Settle();
            Assert.That(scenario.HasDownloaded, Is.False, "Nothing is downloaded before a press");
            await action(window, viewModel, updater);
            updater.PutOff();
            await Settle();
            window.Close();
        }
        finally
        {
            Locator.CurrentMutable.RegisterConstant(usual);
            Config.SetCVar(CVars.NewVersionsEarly, false);
            SignIn();
            scenario.Dispose();
        }
    });

    private static Button FindButton(Window window, string text)
    {
        return window.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && b.Content as string == text);
    }

    private static void Press(Window window, string text) => FindButton(window, text).Command!.Execute(null);

    private static bool HasButton(Window window, string text)
        => window.GetVisualDescendants().OfType<Button>().Any(b => b.IsEffectivelyVisible && b.Content as string == text);

    // ---- The notice ----

    [Test]
    public Task NoticeOfANewVersion([ValueSource(nameof(TextScales))] double scale) => Show(
        new UpdateScenario { Rings = NewIsOut }, scale, async (window, viewModel, updater) =>
        {
            await Check(window, "update-notice-new", scale);
            Assert.That(viewModel.Updates.NoticeTitle, Is.EqualTo($"Gantry {New} Is Out"));
            AssertPlayIsFree(window);

            // Also on the smallest window, and before somebody has logged in.
            window.Width = window.MinWidth;
            window.Height = window.MinHeight;
            await Check(window, "update-notice-new-small", scale);
            AssertPlayIsFree(window);
            SignIn(false);
            await Check(window, "update-notice-new-login-small", scale);
            window.Width = 1100;
            window.Height = 720;
            await Check(window, "update-notice-new-login", scale);
            SignIn();

            Press(window, "Later");
            await Check(window, "update-notice-later", scale);
            Assert.That(viewModel.Updates.HasNotice, Is.False);
            await updater.CheckAsync();
            await Settle();
            Assert.That(viewModel.Updates.HasNotice, Is.False, "It came back in the same session");
        });

    [Test]
    public Task NoticeOfAnotherVersionThanTheChosenOne([ValueSource(nameof(TextScales))] double scale)
    {
        var scenario = new UpdateScenario { Rings = new Dictionary<string, string> { [New] = "everyone" } };
        return Show(scenario, scale, async (window, viewModel, updater) =>
        {
            scenario.Rings[New] = "stopped";
            scenario.Rings[UpdateScenario.Second] = "everyone";
            Press(window, "Update Now");
            for (var i = 0; i < 50 && !updater.HasChanged; i++)
            {
                await Settle();
            }

            await Check(window, "update-notice-changed", scale);
            Assert.That(viewModel.Updates.NoticeTitle, Is.EqualTo($"Gantry {UpdateScenario.Second} Is Out"));
            Assert.That(viewModel.Updates.NoticeText, Does.StartWith("It took the place of the version you chose."));
            Assert.That(scenario.HasDownloaded, Is.False);
        });
    }

    [Test]
    public Task NoticeWithALink([ValueSource(nameof(TextScales))] double scale) => Show(
        new UpdateScenario { Rings = NewIsOut, CanInstall = false }, scale, async (window, _, _) =>
        {
            await Check(window, "update-notice-link", scale);
            Assert.That(HasButton(window, "Download"), Is.True);
            Assert.That(HasButton(window, "Update Now"), Is.False);
        });

    [Test]
    public Task NoticeWhileDownloading([ValueSource(nameof(TextScales))] double scale) => Show(
        new UpdateScenario { Rings = NewIsOut, HangsAtHalf = true }, scale, async (window, viewModel, _) =>
        {
            Press(window, "Update Now");
            await Check(window, "update-notice-downloading", scale);
            Assert.That(viewModel.Updates.NoticeText, Does.StartWith("50%").Or.StartWith("49%"));
            AssertPlayIsFree(window);
        });

    [Test]
    public Task NoticeOfAFinishedDownload([ValueSource(nameof(TextScales))] double scale) => Show(
        new UpdateScenario { Rings = NewIsOut }, scale, async (window, viewModel, updater) =>
        {
            await updater.InstallAsync();
            await Check(window, "update-notice-ready", scale);
            Assert.That(viewModel.Updates.NoticeText, Is.EqualTo("It runs from the next start."));
            Assert.That(HasButton(window, "Later"), Is.False);
        });

    [Test]
    public Task NoticeOfAStoppedVersion([ValueSource(nameof(TextScales))] double scale) => Show(
        new UpdateScenario { Rings = Stopped }, scale, async (window, viewModel, _) =>
        {
            await Check(window, "update-notice-stopped", scale);
            Assert.That(HasButton(window, $"Go Back to {UpdateScenario.Previous}"), Is.True);
            window.Width = window.MinWidth;
            window.Height = window.MinHeight;
            SignIn(false);
            await Check(window, "update-notice-stopped-login-small", scale);
            SignIn();

            Press(window, "Later");
            Assert.That(viewModel.Updates.HasNotice, Is.False);
        });

    [Test]
    public Task NoticeOfAStoppedVersionWithANewerOne([ValueSource(nameof(TextScales))] double scale) => Show(
        new UpdateScenario { Rings = new(Stopped) { [New] = "everyone" } }, scale,
        (window, _, _) => Check(window, "update-notice-stopped-newer", scale));

    [Test]
    public Task NoticeOfAStoppedVersionWithoutAWayBack([ValueSource(nameof(TextScales))] double scale) => Show(
        new UpdateScenario { Rings = Stopped, WasUpdated = false }, scale, async (window, _, _) =>
        {
            await Check(window, "update-notice-stopped-link", scale);
            Assert.That(HasButton(window, "Download"), Is.True);
        });

    [Test]
    public Task TheWayBackNeverLeadsBelowTheMinimum() => Show(
        new UpdateScenario { Rings = Stopped, Minimum = UpdateScenario.Running }, 1, (_, viewModel, _) =>
        {
            Assert.That(viewModel.Updates.HasNotice, Is.False);
            Assert.That(viewModel.Updates.CanGoBack, Is.False);
            return Task.CompletedTask;
        });

    [Test]
    public Task TheNoticeWorksWithTheKeyboard() => Show(new UpdateScenario { Rings = NewIsOut }, 1, async (window, viewModel, _) =>
    {
        viewModel.HomeServer.Address = "ss14s://wolfgate.test";
        await Settle();
        var reached = new HashSet<object?>();
        for (var i = 0; i < 40; i++)
        {
            window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
            reached.Add(window.FocusManager?.GetFocusedElement());
        }

        var missed = window.GetVisualDescendants().OfType<Control>().Where(c => IsStop(c) && c is not TabItem && !reached.Contains(c)).Select(Describe);
        Assert.That(missed, Is.Empty);

        FindButton(window, "Later").Focus(NavigationMethod.Tab);
        await Check(window, "update-notice-focus", 1);
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        await Settle();
        Assert.That(viewModel.Updates.HasNotice, Is.False);
    });

    private static void AssertPlayIsFree(Window window)
    {
        var play = window.GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("Play"));
        var notice = window.GetVisualDescendants().OfType<UpdateNotice>().Single(n => n.IsEffectivelyVisible);
        var bottom = play.TranslatePoint(new Point(0, play.Bounds.Height), window)!.Value.Y;
        Assert.That(notice.TranslatePoint(default, window)!.Value.Y, Is.GreaterThan(bottom));
    }

    // ---- Settings ----

    private static async Task CheckSettings(MainWindow window, MainWindowViewModel viewModel, string name, double scale)
    {
        // Higher than usual, so all rows about updates are in one picture.
        window.Height = 960;
        viewModel.SelectedIndex = viewModel.Tabs.ToList().IndexOf(viewModel.OptionsTab);
        await Settle();
        window.GetVisualDescendants().OfType<ScrollViewer>()
            .Last(s => s.IsEffectivelyVisible && s.Extent.Height > s.Viewport.Height + 50).ScrollToEnd();
        await Check(window, $"update-settings-{name}", scale);
    }

    private static Task ShowSettings(UpdateScenario scenario, string name, double scale, string expected) => Show(
        scenario, scale, async (window, viewModel, _) =>
        {
            await CheckSettings(window, viewModel, name, scale);
            Assert.That(viewModel.Updates.StatusText, Does.Contain(expected));
        });

    [Test]
    public Task SettingsWithTheNewestVersion([ValueSource(nameof(TextScales))] double scale)
        => ShowSettings(new UpdateScenario(), "newest", scale, "You have the newest version.\nLast Check: ");

    [Test]
    public Task SettingsWithANewVersion([ValueSource(nameof(TextScales))] double scale)
        => ShowSettings(new UpdateScenario { Rings = NewIsOut }, "new", scale, $"Gantry {New} is out.");

    [Test]
    public Task SettingsWithAnInstalledVersion([ValueSource(nameof(TextScales))] double scale) => Show(
        new UpdateScenario { Rings = NewIsOut }, scale, async (window, viewModel, updater) =>
        {
            await updater.InstallAsync();
            await CheckSettings(window, viewModel, "ready", scale);
            Assert.That(HasButton(window, "Restart Now"), Is.True);
        });

    [Test]
    public Task SettingsWhileDownloading([ValueSource(nameof(TextScales))] double scale) => Show(
        new UpdateScenario { Rings = NewIsOut, HangsAtHalf = true }, scale, async (window, viewModel, _) =>
        {
            viewModel.Updates.StatusActionPressed();
            await CheckSettings(window, viewModel, "downloading", scale);
            Assert.That(viewModel.Updates.StatusText, Does.Contain($"Downloading Gantry {New}: "));
        });

    [Test]
    public Task SettingsAfterGoingBack([ValueSource(nameof(TextScales))] double scale) => Show(
        new UpdateScenario { Rings = NewIsOut, Held = New }, scale, async (window, viewModel, _) =>
        {
            await CheckSettings(window, viewModel, "went-back", scale);
            Assert.That(viewModel.Updates.HasNotice, Is.False);
            Assert.That(HasButton(window, "Update Now"), Is.True);
        });

    [Test]
    public Task SettingsWithAStoppedVersion([ValueSource(nameof(TextScales))] double scale)
        => ShowSettings(new UpdateScenario { Rings = Stopped }, "stopped", scale, "it was stopped");

    [Test]
    public Task SettingsWithoutAConnection([ValueSource(nameof(TextScales))] double scale)
        => ShowSettings(new UpdateScenario { IsOffline = true }, "offline", scale, "The last check failed. GitHub couldn't be reached. Error code: SS14L-NET-");

    [Test]
    public Task SettingsWithExpiredInformation([ValueSource(nameof(TextScales))] double scale)
        => ShowSettings(new UpdateScenario { ExpiresInDays = -1 }, "expired", scale, "has expired. We have to renew it. Error code: SS14L-UPG-005");

    [Test]
    public Task SettingsAfterADamagedDownload([ValueSource(nameof(TextScales))] double scale) => Show(
        new UpdateScenario { Rings = NewIsOut, IsPackageDamaged = true }, scale, async (window, viewModel, updater) =>
        {
            await updater.InstallAsync();
            await CheckSettings(window, viewModel, "install-failed", scale);
            Assert.That(viewModel.Updates.StatusText, Does.Contain("couldn't be installed. The download was damaged. Error code: SS14L-UPG-007"));
            Assert.That(viewModel.Updates.HasNotice, Is.True, "The player can try again");
        });

    [Test]
    public Task SettingsWhereGantryCantInstall([ValueSource(nameof(TextScales))] double scale) => Show(
        new UpdateScenario { Rings = NewIsOut, CanInstall = false }, scale, async (window, viewModel, _) =>
        {
            await CheckSettings(window, viewModel, "link", scale);
            Assert.That(viewModel.Updates.CanEverInstall, Is.False);
        });

    [Test]
    public Task SettingsWithoutAWayBack([ValueSource(nameof(TextScales))] double scale)
        => ShowSettings(new UpdateScenario { WasUpdated = false }, "no-way-back", scale, "newest");

    [Test]
    public Task SettingsWithoutAKey([ValueSource(nameof(TextScales))] double scale)
        => ShowSettings(new UpdateScenario { HasKey = false }, "off", scale, "doesn't look for new versions");

    // ---- The window for a version that is too old ----

    [Test]
    public Task OutOfDate([ValueSource(nameof(TextScales))] double scale) => Show(
        new UpdateScenario { Rings = NewIsOut, Minimum = New }, scale, async (window, viewModel, _) =>
        {
            viewModel.OutOfDate = true;
            await Check(window, "out-of-date-update", scale);
            Assert.That(GreenButtons(window), Is.EqualTo(new[] { "Update Now" }));
            Assert.That(HasButton(window, "Download"), Is.False);
        });

    [Test]
    public Task OutOfDateWithoutAnUpdate([ValueSource(nameof(TextScales))] double scale) => Show(
        new UpdateScenario { Rings = NewIsOut, Minimum = New, CanInstall = false }, scale, async (window, viewModel, _) =>
        {
            viewModel.OutOfDate = true;
            await Check(window, "out-of-date-download", scale);
            Assert.That(GreenButtons(window), Is.EqualTo(new[] { "Download" }));
        });

    [Test]
    public Task OutOfDateAfterAFailedUpdate([ValueSource(nameof(TextScales))] double scale) => Show(
        new UpdateScenario { Rings = NewIsOut, Minimum = New, IsPackageDamaged = true }, scale, async (window, viewModel, updater) =>
        {
            await updater.InstallAsync();
            viewModel.OutOfDate = true;
            await Check(window, "out-of-date-failed", scale);
            Assert.That(GreenButtons(window), Is.EqualTo(new[] { "Update Now" }));
            Assert.That(HasButton(window, "Download"), Is.True);
        });

    private static string?[] GreenButtons(Window window)
    {
        var overlays = window.GetVisualDescendants().OfType<Panel>().Single(p => p.Name == "Overlays");
        return overlays.GetVisualDescendants().OfType<Button>()
            .Where(b => b.IsEffectivelyVisible && b.Classes.Contains("Go")).Select(b => b.Content as string).ToArray();
    }

    // ---- What the settings and buttons do ----

    private static Task Try(UpdateScenario scenario, Func<UpdatesViewModel, LauncherUpdater, FakeHost, Task> action) => Run(async () =>
    {
        try
        {
            var updater = scenario.CreateUpdater();
            var host = new FakeHost();
            await action(new UpdatesViewModel(updater, Config, host), updater, host);
            updater.PutOff();
            await Settle();
        }
        finally
        {
            Config.SetCVar(CVars.NewVersionsEarly, false);
            scenario.Dispose();
        }
    });

    private static async Task WaitFor(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++)
        {
            await Settle();
        }

        Assert.That(condition(), Is.True, "It took too long");
    }

    [Test]
    public Task NothingHappensUntilThePlayerAsks()
    {
        var scenario = new UpdateScenario { Rings = NewIsOut };
        return Try(scenario, async (updates, updater, host) =>
        {
            updates.OnTimer();
            await WaitFor(() => updater.State == UpdateState.Available);
            updates.OnTimer();
            await Settle();
            Assert.That(updater.State, Is.EqualTo(UpdateState.Available));
            Assert.That(scenario.HasDownloaded, Is.False);

            updates.NoticeActionPressed();
            await WaitFor(() => host.Restarts == 1);
            Assert.That(scenario.NextStart, Is.EqualTo(New));
        });
    }

    [Test]
    public Task AVersionThatIsTooOldAlsoWaitsForThePlayer()
    {
        // The whole start of the launcher, with the window that says it is out of date.
        var scenario = new UpdateScenario { Rings = NewIsOut, Minimum = New };
        return Show(scenario, 1, async (_, viewModel, updater) =>
        {
            viewModel.OnWindowInitialized();
            await WaitFor(() => viewModel.OutOfDate && viewModel.BusyTask == null);
            Assert.That(updater.State, Is.EqualTo(UpdateState.Available));
            Assert.That(viewModel.Updates.CanUpdateNow, Is.True);
            Assert.That(viewModel.Updates.OutOfDateText, Does.Contain(New));
            Assert.That(scenario.HasDownloaded, Is.False);
            Assert.That(scenario.NextStart, Is.EqualTo(UpdateScenario.Running));
        });
    }

    [Test]
    public Task NothingHappensDuringAGame()
    {
        var scenario = new UpdateScenario { Rings = NewIsOut };
        return Try(scenario, async (updates, updater, host) =>
        {
            await updater.CheckAsync();
            scenario.GameRuns = true;
            updates.OnTimer();
            updates.StatusActionPressed();
            updates.GoBackPressed();
            await Settle();
            Assert.That(updater.State, Is.EqualTo(UpdateState.Available));
            Assert.That(host.GameMessages, Is.EqualTo(2));
            Assert.That(scenario.HasDownloaded, Is.False);
            Assert.That(scenario.NextStart, Is.EqualTo(UpdateScenario.Running));
        });
    }

    [Test]
    public Task AfterAGameInterruptedTheDownloadThePlayerIsAskedAgain() => Try(
        new UpdateScenario { Rings = NewIsOut, HangsAtHalf = true }, async (updates, updater, host) =>
        {
            await updater.CheckAsync();
            updates.NoticeActionPressed();
            await WaitFor(() => updater.State == UpdateState.Installing);

            host.IsConnecting = true;
            updater.PutOff();
            await WaitFor(() => updater.State == UpdateState.Available);
            host.IsConnecting = false;
            updates.OnTimer();
            await Settle();
            Assert.That(updater.State, Is.EqualTo(UpdateState.Available));
            Assert.That(updates.HasNotice, Is.True);
        });

    [Test]
    public Task GettingVersionsEarlyChecksAgain()
    {
        var scenario = new UpdateScenario { Rings = new() { [New] = "volunteers" } };
        return Try(scenario, async (updates, updater, _) =>
        {
            await updater.CheckAsync();
            Assert.That(updater.NewVersion, Is.Null);

            scenario.Ring = UpdateRing.Volunteers;
            updates.GetVersionsEarly = true;
            await WaitFor(() => updater.NewVersion == New);
            Assert.That(Config.GetCVar(CVars.NewVersionsEarly), Is.True);
        });
    }

    [Test]
    public Task GoingBackRestarts()
    {
        var scenario = new UpdateScenario { Rings = Stopped };
        return Try(scenario, async (updates, updater, host) =>
        {
            await updater.CheckAsync();
            updates.NoticeActionPressed();
            Assert.That(host.Restarts, Is.EqualTo(1));
            Assert.That(scenario.NextStart, Is.EqualTo(UpdateScenario.Previous));
        });
    }

    [Test]
    public Task TheLinkLeadsToTheVersion() => Try(new UpdateScenario { Rings = NewIsOut, CanInstall = false }, async (updates, updater, host) =>
    {
        await updater.CheckAsync();
        updates.NoticeActionPressed();
        Assert.That(host.Links, Is.EqualTo(new[] { $"https://github.com/VanguardControl/Gantry/releases/tag/v{New}" }));
    });

    [Test]
    public Task LaterForANewVersionDoesNotHideThatThisOneWasStopped()
    {
        var rings = new Dictionary<string, string>(NewIsOut);
        return Try(new UpdateScenario { Rings = rings }, async (updates, updater, _) =>
        {
            await updater.CheckAsync();
            updates.LaterPressed();
            Assert.That(updates.HasNotice, Is.False);

            rings[New] = "stopped";
            rings[UpdateScenario.Running] = "stopped";
            await updater.CheckAsync();
            Assert.That(updates.HasNotice, Is.True);
        });
    }

    private sealed class FakeHost : IUpdateHost
    {
        public readonly List<string> Links = [];
        public int Restarts;
        public int GameMessages;

        public bool IsConnecting { get; set; }
        public void Restart() => Restarts++;
        public void OpenLink(string url) => Links.Add(url);
        public void ShowUpdateFailed(ErrorCode code) => Assert.Fail($"The update failed with {code}");
        public void ShowGameIsRunning() => GameMessages++;
    }
}
