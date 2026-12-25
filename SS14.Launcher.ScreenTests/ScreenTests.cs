// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using NUnit.Framework;
using Splat;
using SS14.Launcher.Api;
using SS14.Launcher.Errors;
using SS14.Launcher.Models;
using SS14.Launcher.Models.Data;
using SS14.Launcher.Updates;
using SS14.Launcher.Utility;
using SS14.Launcher.ViewModels;
using SS14.Launcher.Views;
using static SS14.Launcher.ScreenTests.LauncherSession;

namespace SS14.Launcher.ScreenTests;

/// <summary>
/// Draws the launcher's screens into pictures, which CI keeps as "screens". They are there to be looked at.
/// The tests fail if a screen can't be shown, or if a screen reader would find a control without a name.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class ScreenTests
{
    private static readonly double[] TextScales = [1, 1.25];
    private const string Server = "ss14s://wolfgate.test";

    private static async Task Check(Window window, string name, double scale)
    {
        await Save(window, $"{name}-{scale * 100:0}");
        AssertNames(window, name);
    }

    [Test]
    public Task Home([ValueSource(nameof(TextScales))] double scale) => Run(async () =>
    {
        SignIn();
        var (window, viewModel) = OpenWindow(scale);
        await Check(window, "home-no-server", scale);

        viewModel.HomeServer.Address = Server;
        viewModel.HomeServer.Refresh();
        await Check(window, "home", scale);
        Assert.That(viewModel.HomeServer.PlayersText, Is.EqualTo("128 of 200 players"));
        Assert.That(viewModel.HomeServer.ShiftText, Is.EqualTo("Shift Time: 2 h 10 min"));

        window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
        await Check(window, "home-focus", scale);

        viewModel.HomeServer.Address = "ss14s://gone.test";
        viewModel.HomeServer.Refresh();
        await Check(window, "home-offline", scale);
        window.Close();
    });

    [Test]
    public Task Servers([ValueSource(nameof(TextScales))] double scale) => Run(async () =>
    {
        SignIn();
        var (window, viewModel) = OpenWindow(scale);
        viewModel.SelectTabServers();
        await Check(window, "servers", scale);
        Assert.That(viewModel.ServersTab.SearchedServers.Select(s => (s.CanConnect, s.ConnectOffReason == null)),
            Is.EqualTo(new[] { (true, true), (true, true), (false, false) }), "Only the last sample server doesn't run Lupine");

        var favorite = new FavoriteServer(null, Server);
        Config.AddFavoriteServer(favorite);
        try
        {
            viewModel.HomeTab.Favorites[0].IsExpanded = true;
            await Check(window, "servers-favorite", scale);
        }
        finally
        {
            Config.RemoveFavoriteServer(favorite);
        }

        window.Close();
    });

    [Test]
    public Task Settings([ValueSource(nameof(TextScales))] double scale) => Run(async () =>
    {
        SignIn();
        var (window, viewModel) = OpenWindow(scale);
        viewModel.SelectedIndex = viewModel.Tabs.ToList().IndexOf(viewModel.OptionsTab);
        await Check(window, "settings", scale);

        window.GetVisualDescendants().OfType<ScrollViewer>().Last(s => s.IsEffectivelyVisible && s.Extent.Height > s.Viewport.Height + 50).ScrollToEnd();
        await Check(window, "settings-end", scale);

        viewModel.OptionsTab.OpenCredits();
        await Check(window, "credits", scale);
        window.Close();
    });

    [Test]
    public Task Connecting([ValueSource(nameof(TextScales))] double scale) => Run(async () =>
    {
        SignIn();
        var (window, viewModel) = OpenWindow(scale);
        var updater = Locator.Current.GetRequiredService<Updater>();
        var connector = new Connector();
        viewModel.ConnectingVM = new ConnectingViewModel(connector, viewModel, null, ConnectingViewModel.ConnectionType.Server);

        connector.Status = Connector.ConnectionStatus.Connecting;
        await Check(window, "connecting", scale);

        connector.Status = Connector.ConnectionStatus.Updating;
        updater.Status = Updater.UpdateStatus.DownloadingClientUpdate;
        updater.Progress = (118 << 20, 184 << 20, Updater.ProgressUnit.Bytes);
        updater.Speed = 6_500_000;
        await Check(window, "updating", scale);
        Assert.That(viewModel.ConnectingVM.TimeLeftText, Is.EqualTo("About 11 s"));

        connector.Status = Connector.ConnectionStatus.AwaitingPrivacyPolicyAcceptance;
        await Check(window, "privacy-policy", scale);

        updater.Progress = null;
        updater.Speed = null;
        viewModel.ConnectingVM = null;
        viewModel.ShowFailedConnection("Connection Failed", "", ErrorCodes.NetConnectFailed,
            "Error code: SS14L-NET-008\nInclude this code when asking for help. You can select the text to copy it.", () => { });
        await Check(window, "failed", scale);

        viewModel.ShowFailedConnection("Connection Failed", "", ErrorCodes.LupNotLupine, "Error code: SS14L-LUP-001", () => { });
        Assert.That(viewModel.FailedConnection!.CanRetry, Is.False);
        await Check(window, "failed-not-lupine", scale);
        window.Close();
    });

    [Test]
    public Task LogIn([ValueSource(nameof(TextScales))] double scale) => Run(async () =>
    {
        SignIn(false);
        var (window, viewModel) = OpenWindow(scale);
        await Check(window, "login", scale);

        viewModel.LoginViewModel.SwitchToAuthTfa(new AuthApi.AuthenticateRequest("JunoMarsh", "not a password"));
        await Check(window, "login-code", scale);

        SignIn();
        var account = Locator.Current.GetRequiredService<Models.Logins.LoginManager>().ActiveAccount!;
        SignIn(false);
        viewModel.LoginViewModel.SwitchToExpiredLogin(account);
        await Check(window, "login-expired", scale);
        window.Close();
    });

    [Test]
    public Task Messages([ValueSource(nameof(TextScales))] double scale) => Run(async () =>
    {
        SignIn();
        var (window, viewModel) = OpenWindow(scale, dismissed: "EarlyAccess");
        await Check(window, "warning", scale);

        viewModel.WarningAcceptPressed();
        viewModel.ShowErrorOverlay("error-overlay-title-offline", "error-overlay-desc-offline", ErrorCodes.NetNoConnection);
        await Check(window, "error", scale);
        viewModel.OverlayOk();

        viewModel.AccountDropDown.IsDropDownOpen = true;
        await Check(window, "account", scale);
        window.Close();
    });

    [Test]
    public Task OutOfDate([ValueSource(nameof(TextScales))] double scale, [Values] bool canUpdate) => Run(async () =>
    {
        SignIn();
        var usual = Locator.Current.GetRequiredService<LauncherUpdater>();
        try
        {
            if (canUpdate)
                Locator.CurrentMutable.RegisterConstant(await CreateUpdaterWithNewVersion());

            var (window, viewModel) = OpenWindow(scale);
            viewModel.OutOfDate = true;
            await Check(window, canUpdate ? "out-of-date-update" : "out-of-date", scale);
            Assert.That(viewModel.GantryUpdater.CanInstallNow, Is.EqualTo(canUpdate));
            window.Close();
        }
        finally
        {
            Locator.CurrentMutable.RegisterConstant(usual);
        }
    });

    [Test]
    public Task Dialogs([ValueSource(nameof(TextScales))] double scale) => Run(async () =>
    {
        SignIn();
        var (window, _) = OpenWindow(scale);
        foreach (var (name, dialog) in new (string, Window)[]
                 {
                     ("dialog-direct-connect", new DirectConnectDialog()),
                     ("dialog-favorite", new AddFavoriteDialog()),
                     ("dialog-hubs", new HubSettingsDialog())
                 })
        {
            dialog.Show(window);
            await Check(dialog, name, scale);
            dialog.Close();
        }

        window.Close();
    });

    [Test]
    public Task SmallestWindow() => Run(async () =>
    {
        SignIn();
        var (window, viewModel) = OpenWindow(1.25);
        window.Width = window.MinWidth;
        window.Height = window.MinHeight;
        for (var i = 0; i < 3; i++)
        {
            viewModel.SelectedIndex = i;
            await Check(window, $"small-{i}", 1.25);
        }

        window.Close();
    });

    /// <summary>
    /// The launcher has to be usable without a mouse, so Tab has to come around to every button of a screen.
    /// </summary>
    [Test]
    public Task TabReachesEverything([Range(0, 2)] int tab) => Run(async () =>
    {
        SignIn();
        var (window, viewModel) = OpenWindow();
        viewModel.HomeServer.Address = Server;
        viewModel.SelectedIndex = tab;
        await Settle();

        var reached = new System.Collections.Generic.HashSet<object?>();
        for (var i = 0; i < 80; i++)
        {
            window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
            reached.Add(window.FocusManager?.GetFocusedElement());
        }

        var missed = window.GetVisualDescendants()
            .OfType<Control>()
            .Where(c => IsStop(c) && c is not TabItem && !reached.Contains(c))
            .Select(Describe)
            .ToList();

        window.Close();
        Assert.That(missed, Is.Empty, "Reached: " + string.Join(", ", reached.Select(r => r is Control c ? Describe(c) : "nothing")));
    });

    private static bool IsStop(Control control) =>
        control is { Focusable: true, IsEffectivelyVisible: true, IsEffectivelyEnabled: true } and (Button or TextBox or ComboBox or TabItem)
        && KeyboardNavigation.GetIsTabStop(control)
        && control.FindAncestorOfType<ScrollBar>() == null;

    private static void AssertNames(Window window, string screen)
    {
        var nameless = window.GetVisualDescendants()
            .OfType<Control>()
            .Where(IsStop)
            .Where(c => string.IsNullOrWhiteSpace(ControlAutomationPeer.CreatePeerForElement(c).GetName()))
            .Select(Describe)
            .ToList();

        Assert.That(nameless, Is.Empty, $"Controls without a name on {screen}");
    }

    private static string Describe(Control control) =>
        $"{control.GetType().Name} {control.Name} in {control.FindAncestorOfType<UserControl>()?.GetType().Name}: {(control as ContentControl)?.Content}";
}
