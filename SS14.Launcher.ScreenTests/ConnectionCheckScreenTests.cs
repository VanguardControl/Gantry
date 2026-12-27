// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using NUnit.Framework;
using Splat;
using SS14.Launcher.Errors;
using SS14.Launcher.Models.Checks;
using SS14.Launcher.Utility;
using SS14.Launcher.ViewModels;
using SS14.Launcher.Views;
using static SS14.Launcher.ScreenTests.LauncherSession;
using static SS14.Launcher.ScreenTests.ScreenTests;

namespace SS14.Launcher.ScreenTests;

/// <summary>
/// The connection check with results that are made up here. SS14.Launcher.Tests has the measuring itself.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class ConnectionCheckScreenTests
{
    private static readonly double[] TextScales = [1, 1.25];
    private static readonly WebResult Good = new(WebState.Good, 200, 48);
    private static readonly Uri Server = new("ss14s://wolfgate.test");

    private static readonly CheckResult Fine = new()
    {
        Network = new NetworkResult(true, false, true),
        Router = new RouterResult(10, 0, 2, 7),
        Name = new NameResult(NameState.Found, true),
        Account = Good,
        Hub = Good with { Milliseconds = 61 },
        Server = Good with { Milliseconds = 43 },
        Port = new PortResult(PortState.Answered, 1),
        Files = new FilesResult(FilesState.Answered, 400),
        Line = new LineResult(5, 0, 44, 71, false),
        IsFinished = true
    };

    private static readonly PortResult Silent = new(PortState.Silent, 2);
    private static readonly WebResult TimedOut = new(WebState.TimedOut);

    private static readonly CheckResult OnlyServerDown = Fine with { Server = TimedOut, Port = Silent, Files = null, Line = null };

    /// <summary>One made-up result for each verdict.</summary>
    private static readonly Dictionary<CheckVerdict, CheckResult> Results = new()
    {
        [CheckVerdict.AllAnswered] = Fine,
        [CheckVerdict.NoNetwork] = OnlyServerDown with { Network = new NetworkResult(false, false), Account = TimedOut, Hub = TimedOut },
        [CheckVerdict.NothingAnswers] = OnlyServerDown with { Network = new NetworkResult(true, true), Account = TimedOut, Hub = TimedOut },
        [CheckVerdict.NoNames] = OnlyServerDown with
        {
            Name = new NameResult(NameState.NotFound), Server = null, Port = null,
            Account = new WebResult(WebState.NameNotFound), Hub = new WebResult(WebState.NameNotFound)
        },
        [CheckVerdict.ServerFull] = Fine with { Port = new PortResult(PortState.Full, 1) },
        [CheckVerdict.TooManyFromNetwork] = Fine with { Port = new PortResult(PortState.TooManyFromNetwork, 1) },
        [CheckVerdict.TooManyTries] = Fine with { Port = new PortResult(PortState.TooManyTries, 1, 7) },
        [CheckVerdict.ClockWrong] = Fine with { ClockOff = TimeSpan.FromHours(9), Account = new WebResult(WebState.NoSecureConnection) },
        [CheckVerdict.ServerNameNotFound] = OnlyServerDown with { Name = new NameResult(NameState.NotFound), Server = null, Port = null },
        [CheckVerdict.ServerSilent] = OnlyServerDown,
        [CheckVerdict.ServerError] = OnlyServerDown with { Server = new WebResult(WebState.HttpError, 502, 40) },
        [CheckVerdict.WrongAnswer] = OnlyServerDown with { Server = new WebResult(WebState.WrongAnswer, 200, 12) },
        [CheckVerdict.WebSilent] = Fine with { Server = new WebResult(WebState.Refused), Files = null, Line = null },
        [CheckVerdict.PortSilent] = Fine with { Port = Silent, Network = new NetworkResult(true, true) },
        [CheckVerdict.PortSilentOthersOpen] = Fine with { Port = Silent with { SecondPort = true } },
        [CheckVerdict.PortRefused] = Fine with { Port = new PortResult(PortState.Refused, 2) },
        [CheckVerdict.ServerBusy] = Fine with { Port = new PortResult(PortState.Answered, 20, BusySeconds: 9.5), Line = new LineResult(20, 0, 44, 71, true) },
        [CheckVerdict.AccountSilent] = Fine with { Account = new WebResult(WebState.HttpError, 503, 90) },
        [CheckVerdict.FilesCutOff] = Fine with { Files = new FilesResult(FilesState.CutOff) },
        [CheckVerdict.BadLine] = Fine with { Line = new LineResult(20, 6, 410, 2900, true), Router = new RouterResult(10, 10, 0, 0) },
        [CheckVerdict.BadHome] = Fine with { Line = new LineResult(20, 6, 410, 2900, true), Router = new RouterResult(10, 3, 12, 640) },
        [CheckVerdict.BadRoute] = Fine with { Line = new LineResult(20, 6, 410, 2900, true) },
        [CheckVerdict.Unclear] = Fine with { Port = null, Files = new FilesResult(FilesState.NotThere, 404), Line = null }
    };

    private static ConnectionCheckViewModel Open(MainWindowViewModel window, CheckResult result, ErrorCode? failure = null, PastChecks? past = null)
    {
        var check = new ConnectionCheckViewModel(Server, "Wolfgate", failure, () => window.ConnectionCheck = null, new CheckPacing(() => DateTimeOffset.UnixEpoch),
            past ?? new PastChecks(() => DateTimeOffset.UtcNow));
        window.ConnectionCheck = check;
        check.Show(result);
        return check;
    }

    private static Button FindButton(Window window, string text)
        => window.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && b.Content as string == text);

    [Test]
    public Task EveryVerdict([ValueSource(nameof(TextScales))] double scale) => Run(async () =>
    {
        SignIn();
        var (window, viewModel) = OpenWindow(scale);
        foreach (var verdict in Enum.GetValues<CheckVerdict>())
        {
            Assert.That(CheckVerdicts.Decide(Results[verdict]), Is.EqualTo(verdict));
            var check = Open(viewModel, Results[verdict]);
            await Check(window, $"check-{verdict.ToString().ToLowerInvariant()}", scale);

            // The page must not have scrolled away from the sentence.
            var sentence = window.GetVisualDescendants().OfType<TextBlock>().Single(b => b.IsEffectivelyVisible && b.Classes.Contains("Headline"));
            Assert.That(sentence.TranslatePoint(default, window)!.Value.Y, Is.InRange(70, 200), $"{verdict}");

            foreach (var text in new[] { check.VerdictText, check.TipText }.Concat(check.Rows.Concat(check.Places).Select(r => r.ToString())))
            {
                Assert.That(text, Is.Not.Empty.And.Not.Contain("gantry-check").And.Not.Contain("{"), $"{verdict}");
            }
        }

        window.Close();
    });

    [Test]
    public Task WithAndWithoutAVpn([ValueSource(nameof(TextScales))] double scale) => Run(async () =>
    {
        SignIn();
        var (window, viewModel) = OpenWindow(scale);
        var past = new PastChecks(() => DateTimeOffset.UtcNow);
        var vpn = Results[CheckVerdict.PortSilent];
        Assert.That(Open(viewModel, vpn, past: past).HasComparison, Is.False);

        var check = Open(viewModel, Fine, past: past);
        await Check(window, "check-compared", scale);
        Assert.That(check.ComparisonText, Does.Contain("not with it"));
        Assert.That(check.ReportText, Does.Contain("Compared: with VPN PortSilent (").And.Contain("without VPN AllAnswered ("));
        window.Close();
    });

    [Test]
    public Task WhileItRuns([ValueSource(nameof(TextScales))] double scale) => Run(async () =>
    {
        SignIn();
        var (window, viewModel) = OpenWindow(scale);

        // A minute has to pass between two checks of the same server, so each run of this test has its own.
        var usual = Locator.Current.GetRequiredService<HttpClient>();
        using var hanging = new HttpClient(new HangingNetwork());
        Locator.CurrentMutable.RegisterConstant(hanging);
        viewModel.CheckConnection($"ss14s://gantry-check-{scale * 100:0}.invalid", "Wolfgate");
        Locator.CurrentMutable.RegisterConstant(usual);
        viewModel.ConnectionCheck!.Show(Fine with { Server = null, Port = null, Files = null, Line = null, IsFinished = false });
        await Check(window, "check-running", scale);
        Assert.That(viewModel.ConnectionCheck.IsRunning, Is.True);
        Assert.That(viewModel.ShowTab, Is.False);

        // Leaving the page stops it.
        var check = viewModel.ConnectionCheck;
        viewModel.SelectedIndex = 1;
        for (var i = 0; i < 50 && check.IsRunning; i++)
        {
            await Settle();
        }

        Assert.That(check.IsRunning, Is.False);
        Assert.That(viewModel.ShowTab, Is.True);
        window.Close();
    });

    private sealed class HangingNetwork : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            await Task.Delay(Timeout.Infinite, cancel);
            throw new InvalidOperationException();
        }
    }

    [Test]
    public Task AfterAFailedJoin([ValueSource(nameof(TextScales))] double scale) => Run(async () =>
    {
        SignIn();
        var (window, viewModel) = OpenWindow(scale);

        // Not about the network, so the player has to ask.
        viewModel.ShowFailedConnection("Connection Failed", "", ErrorCodes.CliExitedEarly, "Error code: SS14L-CLI-004", () => { }, "ss14s://wolfgate.test");
        await Check(window, "failed-check-offer", scale);
        Assert.That(viewModel.FailedConnection!.Check!.IsNotStarted, Is.True);

        viewModel.FailedConnection.Check.Show(Results[CheckVerdict.PortSilent]);
        window.Height = 1300;
        await Check(window, "failed-check-result", scale);
        Assert.That(viewModel.FailedConnection.Check.ReportText, Does.Contain("Failed join: SS14L-CLI-"));
        window.Close();
    });

    [Test]
    public Task AFailedConnectionIsCheckedByItself() => Run(async () =>
    {
        SignIn();
        var (window, viewModel) = OpenWindow();
        viewModel.ShowFailedConnection("Connection Failed", "", ErrorCodes.NetTimeout, "", () => { }, "ss14s://by-itself.invalid");
        var check = viewModel.FailedConnection!.Check!;
        Assert.That(check.IsRunning, Is.True);
        viewModel.FailedConnection.Back();
        for (var i = 0; i < 50 && check.IsRunning; i++)
        {
            await Settle();
        }

        Assert.That(check.IsRunning, Is.False);

        // Too soon after the last one.
        viewModel.ShowFailedConnection("Connection Failed", "", ErrorCodes.NetTimeout, "", () => { }, "ss14s://by-itself.invalid");
        Assert.That(viewModel.FailedConnection.Check!.IsRunning, Is.False);
        Assert.That(viewModel.FailedConnection.Check.CanStart, Is.False);

        // Without a server there is nothing to check.
        viewModel.ShowFailedConnection("Connection Failed", "", ErrorCodes.NetBadServerAddress, "", null, "not an address://");
        Assert.That(viewModel.FailedConnection.Check, Is.Null);
        window.Close();
    });

    [Test]
    public Task WhatIsCopiedIsWhatIsShown([ValueSource(nameof(TextScales))] double scale) => Run(async () =>
    {
        SignIn();
        var (window, viewModel) = OpenWindow(scale);
        window.Height = 1100;
        var check = Open(viewModel, Results[CheckVerdict.PortSilent], ErrorCodes.NetTimeout);
        await Settle();
        Assert.That(window.GetVisualDescendants().OfType<Button>().Any(b => b.IsEffectivelyVisible && b.Content as string == "Copy"), Is.False,
            "Nothing can be copied before it was shown");

        FindButton(window, "Show the Text for Staff").Command!.Execute(null);
        await Check(window, "check-report", scale);

        var box = window.GetVisualDescendants().OfType<TextBox>().Single(b => b.IsEffectivelyVisible);
        Assert.That(box.Text, Is.EqualTo(check.ReportText));
        FindButton(window, "Copy").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Settle();
        Assert.That(await window.Clipboard!.TryGetTextAsync(), Is.EqualTo(check.ReportText));
        Assert.That(check.ReportText, Does.Not.Contain("JunoMarsh"));
        window.Close();
    });

    [Test]
    public Task TheButtonsLeadThere([ValueSource(nameof(TextScales))] double scale) => Run(async () =>
    {
        SignIn();
        var (window, viewModel) = OpenWindow(scale);
        viewModel.HomeServer.Address = "ss14s://wolfgate.test";
        viewModel.HomeServer.Refresh();
        await Check(window, "check-button-home", scale);
        FindButton(window, "Check the Connection").Command!.Execute(null);
        await Settle();
        Assert.That(viewModel.ConnectionCheck!.ServerName, Is.EqualTo("Wolfgate"));

        viewModel.SelectTabServers();
        viewModel.ServersTab.SearchedServers[0].IsExpanded = true;
        await Check(window, "check-button-servers", scale);
        Assert.That(FindButton(window, "Check the Connection").Command, Is.Not.Null);
        window.Close();
    });

    [Test]
    public Task ItWorksWithTheKeyboard() => Run(async () =>
    {
        SignIn();
        var (window, viewModel) = OpenWindow();
        Open(viewModel, Results[CheckVerdict.PortSilent]).ShowReport();
        await Settle();

        var reached = new HashSet<object?>();
        for (var i = 0; i < 40; i++)
        {
            window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
            reached.Add(window.FocusManager?.GetFocusedElement());
        }

        var page = window.GetVisualDescendants().OfType<ConnectionCheckPage>().Single();
        var missed = page.GetVisualDescendants().OfType<Control>().Where(c => IsStop(c) && !reached.Contains(c)).Select(Describe);
        Assert.That(missed, Is.Empty);

        viewModel.ConnectionCheck = null;
        Open(viewModel, Results[CheckVerdict.PortSilent]);
        await Settle();
        Assert.That((window.FocusManager?.GetFocusedElement() as Button)?.Content, Is.EqualTo("Back"));
        FindButton(window, "Back").Focus(NavigationMethod.Tab);
        await Check(window, "check-focus", 1);
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        await Settle();
        Assert.That(viewModel.ConnectionCheck, Is.Null);
        window.Close();
    });
}
