// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.VisualTree;
using NUnit.Framework;
using Splat;
using SS14.Launcher.Api;
using SS14.Launcher.Models;
using SS14.Launcher.Models.Checks;
using SS14.Launcher.Models.Data;
using SS14.Launcher.Models.Logins;
using SS14.Launcher.Utility;
using SS14.Launcher.ViewModels;
using static SS14.Launcher.ScreenTests.LauncherSession;
using static SS14.Launcher.ScreenTests.ScreenTests;

namespace SS14.Launcher.ScreenTests;

[TestFixture]
[NonParallelizable]
public sealed class BasicsScreenTests
{
    private static readonly double[] TextScales = [1, 1.25];
    private const string Server = "ss14s://wolfgate.test";

    private static void OpenSettings(MainWindowViewModel viewModel) => viewModel.SelectedIndex = viewModel.Tabs.ToList().IndexOf(viewModel.OptionsTab);

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++)
        {
            await Settle();
        }

        Assert.That(condition(), Is.True, "It took too long");
    }

    [Test]
    public Task HomeWithDetails([ValueSource(nameof(TextScales))] double scale) => Run(async () =>
    {
        SignIn();
        var (window, viewModel) = OpenWindow(scale);
        var home = viewModel.HomeServer;
        home.Address = Server;
        home.Refresh();
        await Until(() => home.HasLinks);
        await Check(window, "home-details", scale);
        Assert.That(home.DetailsText, Is.EqualTo("Map: Caelestinus\nMode: Sandbox\nRound: 1204"));
        Assert.That(home.AnswerTimeText, Does.StartWith("The server answered in "));
        Assert.That(home.Links.Select(l => l.Name), Is.EqualTo(new[] { "Discord", "Wiki" }), "A file is no website");

        window.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Wiki").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await Settle();
        Assert.That(viewModel.OverlayViewModel, Is.InstanceOf<OpenLinkViewModel>());
        window.Close();
    });

    [Test]
    public Task JoiningWhenTheServerIsBack([ValueSource(nameof(TextScales))] double scale) => Run(async () =>
    {
        SignIn();
        var (window, viewModel) = OpenWindow(scale);
        var home = viewModel.HomeServer;
        home.Address = "ss14s://gone.test";
        home.NoteFailure(new WebResult(WebState.TimedOut));
        home.JoinWhenBack = true;
        await Check(window, "home-join-when-back", scale);

        home.NoteFailure(new WebResult(WebState.TimedOut));
        Assert.That(viewModel.ConnectingVM, Is.Null);
        home.NoteAnswer(new ServerApi.ServerStatus("Wolfgate", 3, 200, null, ServerApi.GameRunLevel.PreRoundLobby, null));
        Assert.That(home.JoinWhenBack, Is.False, "Only once");
        await Until(() => viewModel.FailedConnection != null);

        // Not over something that the player does.
        viewModel.FailedConnection = null;
        home.JoinWhenBack = true;
        viewModel.Ask("gantry-reset", () => { });
        home.NoteAnswer(new ServerApi.ServerStatus("Wolfgate", 3, 200, null, ServerApi.GameRunLevel.PreRoundLobby, null));
        Assert.That(viewModel.ConnectingVM, Is.Null);
        window.Close();
    });

    [Test]
    public Task Questions([ValueSource(nameof(TextScales))] double scale) => Run(async () =>
    {
        SignIn();
        var (window, viewModel) = OpenWindow(scale);
        foreach (var key in new[] { "gantry-second-game", "gantry-log-out", "gantry-reset" })
        {
            var yes = 0;
            viewModel.Ask(key, () => yes++);
            await Check(window, $"question-{key["gantry-".Length..]}", scale);
            Assert.That((window.FocusManager?.GetFocusedElement() as Button)?.Content, Is.EqualTo("Cancel"), "A stray key must not be a yes");
            viewModel.EscapePressed();
            Assert.That(yes, Is.Zero);

            viewModel.Ask(key, () => yes++);
            ((QuestionViewModel)viewModel.OverlayViewModel!).Yes();
            Assert.That((yes, viewModel.OverlayViewModel), Is.EqualTo((1, (object?)null)));
        }

        // Logging out asks first.
        viewModel.AccountDropDown.LogoutPressed();
        Assert.That(viewModel.LoggedIn, Is.True);
        viewModel.EscapePressed();
        window.Close();
    });

    [Test]
    public Task ABrokenDownload([ValueSource(nameof(TextScales))] double scale) => Run(async () =>
    {
        SignIn();
        var (window, viewModel) = OpenWindow(scale);
        var updater = Locator.Current.GetRequiredService<Updater>();
        var connector = new Connector();
        viewModel.ConnectingVM = new ConnectingViewModel(connector, viewModel, null, ConnectingViewModel.ConnectionType.Server);
        connector.Status = Connector.ConnectionStatus.Updating;
        updater.Status = Updater.UpdateStatus.DownloadingClientUpdate;
        updater.Retry = 1;
        await Check(window, "updating-retry", scale);
        Assert.That(viewModel.ConnectingVM.RetryText, Does.Contain("try 2 of 4"));
        updater.Retry = 0;
        Assert.That(viewModel.ConnectingVM.RetryText, Is.Empty);
        viewModel.ConnectingVM = null;
        window.Close();
    });

    [Test]
    public Task FilesAndLogsInSettings([ValueSource(nameof(TextScales))] double scale) => Run(async () =>
    {
        SignIn();
        var (window, viewModel) = OpenWindow(scale);
        window.Height = 1500;
        var settings = viewModel.OptionsTab;
        string? opened = null;
        settings.OpenStaffLogs = folder => opened = folder;
        OpenSettings(viewModel);
        await Until(() => settings.GameFilesSize.Length > 0);
        await Check(window, "settings-files", scale);

        settings.CheckFiles();
        await Until(() => settings.IsIdle);
        Assert.That(settings.CheckFilesText, Is.EqualTo("All 0 files are fine."));

        settings.SaveStaffLogs();
        await Until(() => opened != null && settings.IsIdle);
        Assert.That(settings.LogsForStaffText, Does.StartWith("gantry-logs-").And.Contain(".zip is saved."));
        Assert.That(Directory.GetFiles(opened!), Is.Not.Empty);
        await Check(window, "settings-files-done", scale);
        window.Close();
    });

    [Test]
    public Task ResettingTheSettings() => Run(async () =>
    {
        SignIn();
        var (window, viewModel) = OpenWindow();
        var settings = viewModel.OptionsTab;
        OpenSettings(viewModel);
        settings.ReducedMotion = true;
        settings.RejoinAfterCrash = false;
        settings.FasterStart = false;

        // What the game gets. Off at first, and then it isn't told anything.
        Assert.That((settings.NightMode, settings.SaveInBackground), Is.EqualTo((false, false)));
        Assert.That(GameSettings.GetArguments(Config), Is.Empty);
        settings.NightMode = true;
        Assert.That(GameSettings.GetArguments(Config), Is.EqualTo(new[] { "--cvar", "lupine.night_mode=true" }));
        settings.SaveInBackground = true;
        Assert.That(GameSettings.GetArguments(Config), Is.EqualTo(new[] { "--cvar", "lupine.night_mode=true", "--cvar", "lupine.background_max_fps=30" }));
        settings.DownloadLimit = settings.DownloadLimits.Single(l => l.Megabytes == 5);
        settings.Alerts!.Update = true;
        Assert.That(DownloadPace.Limit, Is.EqualTo(5_000_000));

        settings.ResetPressed();
        Assert.That(settings.ReducedMotion, Is.True, "Not before the yes");
        ((QuestionViewModel)viewModel.OverlayViewModel!).Yes();
        await Settle();
        Assert.That((settings.ReducedMotion, settings.RejoinAfterCrash, settings.FasterStart, settings.Alerts.Update), Is.EqualTo((false, true, true, false)));
        Assert.That((settings.NightMode, settings.SaveInBackground), Is.EqualTo((false, false)));
        Assert.That(settings.DownloadLimit!.Megabytes, Is.Zero);
        Assert.That(DownloadPace.Limit, Is.Zero);
        Assert.That(Locator.Current.GetRequiredService<LoginManager>().ActiveAccount, Is.Not.Null, "The account stays");
        Assert.That(Config.GetCVar(CVars.Fingerprint), Is.Not.Empty);
        window.Close();
    });
}
