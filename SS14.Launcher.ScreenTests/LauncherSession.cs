// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using NSec.Cryptography;
using Splat;
using SS14.Launcher.Api;
using SS14.Launcher.Localization;
using SS14.Launcher.Models;
using SS14.Launcher.Models.ContentManagement;
using SS14.Launcher.Models.Data;
using SS14.Launcher.Models.EngineManager;
using SS14.Launcher.Models.Logins;
using SS14.Launcher.Models.OverrideAssets;
using SS14.Launcher.Models.ServerStatus;
using SS14.Launcher.Updates;
using SS14.Launcher.Utility;
using SS14.Launcher.ViewModels;
using SS14.Launcher.Views;

namespace SS14.Launcher.ScreenTests;

/// <summary>
/// The launcher without a screen, a network or saved settings, to draw its windows into pictures.
/// </summary>
public static class LauncherSession
{
    private static readonly Lazy<HeadlessUnitTestSession> Session = new(() =>
        HeadlessUnitTestSession.StartNew(typeof(LauncherSession), AvaloniaTestIsolationLevel.PerAssembly));

    /// <summary>Where the pictures go. CI sets it, and uploads the folder.</summary>
    private static readonly string Output =
        Environment.GetEnvironmentVariable("GANTRY_RENDER_DIR") ?? Path.Combine(Path.GetTempPath(), "gantry-renders");

    private static bool _initialized;

    public static readonly DataManager Config = new();

    /// <summary>Runs something on the launcher's UI thread.</summary>
    public static Task Run(Func<Task> action)
    {
        return Session.Value.Dispatch(async () =>
        {
            if (!_initialized)
            {
                _initialized = true;
                Locator.Current.GetRequiredService<LocalizationManager>().Initialize();
                Locator.Current.GetRequiredService<LauncherInfoManager>().Initialize();
            }

            await action();
            return 0;
        }, CancellationToken.None);
    }

    /// <summary>A window with everything a player sees on the first start already dismissed.</summary>
    public static (MainWindow Window, MainWindowViewModel ViewModel) OpenWindow(double textScale = 1, string dismissed = "EarlyAccess,Epilepsy,IntelDegradation,BackgroundFetch")
    {
        TextScale.Apply(Application.Current!.Resources, textScale);
        Config.SetCVar(CVars.DismissedWarnings, dismissed);

        var viewModel = new MainWindowViewModel();
        var window = new MainWindow { DataContext = viewModel, Width = 1100, Height = 720 };
        window.Show();

        // The list outlives the window here, and a new view model only learns about servers that arrive after it.
        Locator.Current.GetRequiredService<ServerListCache>().RequestRefresh();
        return (window, viewModel);
    }

    public static void SignIn(bool signedIn = true)
    {
        var logins = Locator.Current.GetRequiredService<LoginManager>();
        var id = new Guid("9e4b31a2-0d24-4f0b-9d5c-0a4f6b8f2f11");
        if (!logins.Logins.Lookup(id).HasValue)
        {
            logins.AddFreshLogin(new LoginInfo
            {
                UserId = id,
                Username = "JunoMarsh",
                Token = new LoginToken("not a token", DateTimeOffset.UtcNow.AddDays(30))
            });
        }

        logins.ActiveAccountId = signedIn ? id : null;
    }

    /// <summary>An updater that found a new version, signed with a key that is gone afterwards.</summary>
    public static async Task<LauncherUpdater> CreateUpdaterWithNewVersion()
    {
        using var key = Key.Create(SignatureAlgorithm.Ed25519);
        const string text = """
            { "for": "gantry-launcher", "serial": 1, "expires": "2100-01-01T00:00:00Z", "minimum": "99.0.0",
              "versions": { "99.0.0": { "packages": { "test": { "url": "https://x.test/", "size": 1, "unpacked": 1,
              "sha256": "0000000000000000000000000000000000000000000000000000000000000000" } } } } }
            """;
        var signed = JsonSerializer.Serialize(new
        {
            sig = Convert.ToHexString(SignatureAlgorithm.Ed25519.Sign(key, Encoding.UTF8.GetBytes(text))),
            manifest = text
        });

        var http = new HttpClient(new FixedAnswers(signed, """{ "versions": { "99.0.0": "everyone" } }"""));
        var folder = Path.Combine(LauncherPaths.DirUserData, $"updater-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        var starter = Path.Combine(folder, "starter");
        await File.WriteAllTextAsync(starter, "");

        var platform = new LauncherPlatform("test", "x");
        var versions = new LauncherVersions(Path.Combine(folder, "versions"), "0.1.0", starter, "0.1.0", null);
        var updater = new LauncherUpdater(
            versions,
            new LauncherInfoStore(http, "https://x.test/info", "https://x.test/rings", Path.Combine(folder, "info"), key.PublicKey),
            new PackageInstaller(versions, http, platform),
            platform,
            () => UpdateRing.Everyone,
            () => false);
        await updater.CheckAsync();
        return updater;
    }

    private sealed class FixedAnswers(string info, string rings) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            var answer = request.RequestUri!.AbsolutePath == "/info" ? info : rings;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer) });
        }
    }

    /// <summary>Lets bindings, layout and answers of the fake network arrive.</summary>
    public static async Task Settle()
    {
        for (var i = 0; i < 6; i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(20);
        }
    }

    public static async Task Save(Avalonia.Controls.Window window, string name)
    {
        await Settle();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();

        Directory.CreateDirectory(Output);
        using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("Nothing was drawn");
        frame.Save(Path.Combine(Output, $"{name}.png"), PngBitmapEncoderOptions.Default);
    }

    // Found by name, see HeadlessUnitTestSession.StartNew. The services are the ones Program sets up.
    public static AppBuilder BuildAvaloniaApp()
    {
        Config.Load();

        var locator = Locator.CurrentMutable;
        var http = new HttpClient(new FakeNetwork());
        locator.RegisterConstant(Config);
        locator.RegisterConstant(http);

        var authApi = new AuthApi(http);
        var launcherInfo = new LauncherInfoManager(http);
        var overrideAssets = new OverrideAssetsManager(Config, http, launcherInfo);
        locator.RegisterConstant(new LocalizationManager(Config));
        locator.RegisterConstant(new ContentManager());
        locator.RegisterConstant<IEngineManager>(new EngineManagerDynamic());
        locator.RegisterConstant(new Updater());
        locator.RegisterConstant(authApi);
        locator.RegisterConstant(new HubApi(http));
        locator.RegisterConstant(new ServerListCache());
        locator.RegisterConstant(new LoginManager(Config, authApi));
        locator.RegisterConstant(overrideAssets);
        locator.RegisterConstant(launcherInfo);
        locator.RegisterConstant(LauncherUpdater.Create(LauncherVersions.Create(isStaff: false), http, Config));

        return AppBuilder.Configure(() => new App(overrideAssets))
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .With(new FontManagerOptions
            {
                DefaultFamilyName = "avares://SS14.Launcher/Assets/Fonts/noto_sans/*.ttf#Noto Sans"
            });
    }

    /// <summary>Answers for a few servers and the hub, and an error for every other address.</summary>
    private sealed class FakeNetwork : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            var uri = request.RequestUri!;
            var answer = uri.AbsolutePath switch
            {
                "/api/servers" => $"[{Server("wolfgate.test", "Wolfgate", 128, 200)},{Server("second.test", "Another Lupine Server", 17, 80)},"
                                  + $"{Server("third.test", "A Quiet Server With a Name That Is Much Too Long for the Column It Is In", 0, 40, false)}]",
                "/status" when uri.Host == "wolfgate.test" => Status("Wolfgate", 128, 200),
                "/info" when uri.Host == "wolfgate.test" => """{"desc":"Ships, salvage and trouble.","links":[]}""",
                _ => null
            };

            if (answer == null)
                throw new HttpRequestException("There is no network in this test");

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(answer, Encoding.UTF8, "application/json")
            });
        }

        private static string Server(string host, string name, int players, int max, bool lupine = true)
            => $$"""{"address":"ss14s://{{host}}","statusData":{{Status(name, players, max, lupine)}}}""";

        private static string Status(string name, int players, int max, bool lupine = true)
        {
            // Half a minute more, so the picture shows the same time however long the test takes.
            var block = lupine ? """{"build":"lupine-299.2.4-1","protocol":1,"min_protocol":1}""" : "null";
            var start = DateTime.UtcNow.AddMinutes(-130.5).ToString("O");
            return $$"""{"name":"{{name}}","players":{{players}},"soft_max_players":{{max}},"round_start_time":"{{start}}","run_level":1,"tags":[],"lupine":{{block}}}""";
        }
    }
}
