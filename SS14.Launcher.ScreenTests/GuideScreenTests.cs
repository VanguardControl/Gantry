// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using NUnit.Framework;
using SS14.Launcher.Models;
using SS14.Launcher.Models.Guides;
using SS14.Launcher.ViewModels;
using SS14.Launcher.ViewModels.MainWindowTabs;
using SS14.Launcher.Views;
using static SS14.Launcher.ScreenTests.LauncherSession;
using static SS14.Launcher.ScreenTests.ScreenTests;

namespace SS14.Launcher.ScreenTests;

/// <summary>The guidebook with files that are made up here.</summary>
[TestFixture]
[NonParallelizable]
public sealed class GuideScreenTests
{
    private static readonly double[] TextScales = [1, 1.25];

    private const string Prototypes = """
        - type: guideEntry
          id: Start
          name: Getting Started
          text: "/ServerInfo/Start.md"
          children: [ Ships ]
        - type: guideEntry
          id: Ships
          name: Ships and Flight
          text: "/ServerInfo/Ships.md"
        - type: guideEntry
          id: Trade
          name: Trade
          text: "/ServerInfo/Ships.md"
        - type: guideEntry
          id: Rules
          name: Server Rules
          text: "/ServerInfo/Rules.md"
          ruleEntry: true
        - type: guideEntry
          id: Lore
          name: A Short History
          text: "/ServerInfo/Rules.md"
          lore: true
        """;

    private const string Start = """
        # Getting Started
        Every shift starts in the lobby. Pick a **job**, press `Ready` and wait for the round. A ship of your own comes later, see
        [Ships and Flight](Ships), and what others expect from you is in the [rules](Rules).

        ## What to Pack
        - A light, because the *power* goes out.
        - Something to eat.
        -- More than you think.

        > [!TIP]
        > Ask on the radio. Somebody always answers.

        > [!WARNING]
        > Don't open the airlock without a suit.

        ![The helm](/Textures/helm.png)

        More is on https://wolfgate.test/wiki.

        <GuideEntityEmbed Entity="Wrench" Caption="A wrench"/>
        """;

    private const string Changes = """
        Entries:
        - author: Juno
          changes:
          - { message: Doors open again after a power failure., type: Fix }
          - { message: "The shipyard sells three new freighters, and they are large enough for a crew of six.", type: Add }
          time: '2026-12-20T10:00:00.0000000+00:00'
        - author: Marsh
          changes:
          - { message: Lamps use less power., type: Tweak }
          time: '2026-12-22T10:00:00.0000000+00:00'
        """;

    private sealed class MadeUpFiles : IGameFiles
    {
        private readonly Dictionary<string, byte[]> _files = new()
        {
            ["Prototypes/a.yml"] = Encoding.UTF8.GetBytes(Prototypes),
            ["ServerInfo/Start.md"] = Encoding.UTF8.GetBytes(Start),
            ["ServerInfo/Ships.md"] = "Flying a ship starts at the shuttle console."u8.ToArray(),
            ["ServerInfo/Rules.md"] = "Be kind to each other. [A page that is gone](Nowhere)"u8.ToArray(),
            ["Changelog/Ours.yml"] = Encoding.UTF8.GetBytes(Changes),
            ["Textures/helm.png"] = MakePicture()
        };

        public IEnumerable<(string Path, byte[] Data)> ReadAll(string folder, string end, int maxSize)
            => _files.Where(f => f.Key.StartsWith(folder + "/") && f.Key.EndsWith(end)).Select(f => (f.Key, f.Value));

        public byte[]? Read(string path, int maxSize) => _files.GetValueOrDefault(path);

        private static byte[] MakePicture()
        {
            using var bitmap = new RenderTargetBitmap(new PixelSize(64, 32));
            using (var context = bitmap.CreateDrawingContext())
            {
                context.FillRectangle(Avalonia.Media.Brushes.SteelBlue, new Rect(0, 0, 64, 32));
            }

            using var stream = new MemoryStream();
            bitmap.Save(stream, PngBitmapEncoderOptions.Default);
            return stream.ToArray();
        }
    }

    private static async Task<(MainWindow Window, MainWindowViewModel ViewModel, GuidesTabViewModel Guides)> Open(double scale = 1)
    {
        SignIn();
        var (window, viewModel) = OpenWindow(scale);
        viewModel.SelectedIndex = viewModel.Tabs.ToList().IndexOf(viewModel.GuidesTab);

        // There are no game files in these tests, which the page says until it gets some.
        for (var i = 0; i < 50 && viewModel.GuidesTab.Message.Length == 0; i++)
        {
            await Settle();
        }

        return (window, viewModel, viewModel.GuidesTab);
    }

    private static Button FindButton(Window window, string text)
        => window.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && b.Content as string == text);

    [Test]
    public Task ThePages([ValueSource(nameof(TextScales))] double scale) => Run(async () =>
    {
        var (window, viewModel, guides) = await Open(scale);
        await Check(window, "guide-no-game", scale);
        Assert.That(guides.Message, Does.StartWith("The guidebook comes with the game's files"));

        guides.Show(GuideLibrary.Load(new MadeUpFiles()));
        await Check(window, "guide-list", scale);
        Assert.That(guides.Sections.Select(s => s.Name), Is.EqualTo(new[] { "Guide", "Rules", "Lore" }));
        Assert.That(guides.Entries.Select(e => e.Title), Is.EqualTo(new[] { "Getting Started", "Trade" }));

        guides.Search = "console";
        await Check(window, "guide-search", scale);
        Assert.That(guides.Entries.Select(e => e.Title), Is.EqualTo(new[] { "Ships and Flight", "Trade" }));
        guides.Search = "nothing like this";
        await Settle();
        Assert.That(guides.HasFoundNothing, Is.True);
        guides.Search = "";

        window.Height = 1000;
        guides.OpenEntry("Start");
        await Check(window, "guide-page", scale);
        Assert.That(guides.HasMissingParts, Is.True);
        Assert.That(window.GetVisualDescendants().OfType<GuidePageView>().Single().GetVisualDescendants().OfType<Image>().Count(), Is.EqualTo(1));
        window.Close();
    });

    [Test]
    public Task GoingFromPageToPageWithTheKeyboard() => Run(async () =>
    {
        var (window, _, guides) = await Open();
        guides.Show(GuideLibrary.Load(new MadeUpFiles()));
        guides.OpenEntry("Start");
        await Settle();
        Assert.That((window.FocusManager?.GetFocusedElement() as Button)?.Content, Is.EqualTo("Back"));

        FindButton(window, "Ships and Flight").Focus(NavigationMethod.Tab);
        Press(window, PhysicalKey.Enter);
        await Settle();
        Assert.That(guides.PageTitle, Is.EqualTo("Ships and Flight"));

        Press(window, PhysicalKey.Escape);
        await Settle();
        Assert.That(guides.PageTitle, Is.EqualTo("Getting Started"));

        // A link into another section, and one to nowhere.
        guides.OpenEntry("Rules");
        guides.OpenEntry("Nowhere");
        await Settle();
        Assert.That(guides.PageTitle, Is.EqualTo("Server Rules"));
        Assert.That(guides.Message, Is.EqualTo("That page isn't in these game files."));

        Press(window, PhysicalKey.Escape);
        Press(window, PhysicalKey.Escape);
        await Settle();
        Assert.That(guides.ShowList, Is.True);
        window.Close();
    });

    [Test]
    public Task WhatIsNewInTheGame([ValueSource(nameof(TextScales))] double scale) => Run(async () =>
    {
        var (window, _, guides) = await Open(scale);
        guides.Show(GuideLibrary.Load(new MadeUpFiles()));
        guides.OpenChanges();
        for (var i = 0; i < 50 && !guides.ShowPage; i++)
        {
            await Settle();
        }

        await Check(window, "guide-changes", scale);
        Assert.That(guides.PageTitle, Is.EqualTo("What's New in the Game"));
        guides.Back();
        Assert.That(guides.ShowList, Is.True);
        window.Close();
    });

    [Test]
    public Task DeletingTheGameFilesClosesThePage() => Run(async () =>
    {
        var (window, viewModel, guides) = await Open();
        guides.Show(GuideLibrary.Load(new MadeUpFiles()));
        guides.OpenEntry("Start");
        await Settle();
        Assert.That(guides.Message, Is.Empty, "There are files now");

        // Settings and back. There is no game in the database of these tests.
        viewModel.SelectedIndex = viewModel.Tabs.ToList().IndexOf(viewModel.OptionsTab);
        viewModel.SelectedIndex = viewModel.Tabs.ToList().IndexOf(guides);
        for (var i = 0; i < 50 && guides.Message.Length == 0; i++)
        {
            await Settle();
        }

        Assert.That(guides.ShowPage, Is.False);
        Assert.That(guides.Sections, Is.Empty);
        Assert.That(guides.Message, Does.StartWith("The guidebook comes with the game's files"));
        window.Close();
    });

    [Test]
    public Task AWebsiteOnlyOpensAfterAYes([ValueSource(nameof(TextScales))] double scale) => Run(async () =>
    {
        var (window, viewModel, guides) = await Open(scale);
        guides.Show(GuideLibrary.Load(new MadeUpFiles()));
        guides.OpenEntry("Start");
        guides.Follow(new GuideLink(GuideLinkKind.Website, "https://wolfgate.test/wiki"));
        await Check(window, "guide-open-website", scale);
        var question = (OpenLinkViewModel)viewModel.OverlayViewModel!;
        Assert.That(question.Address, Is.EqualTo("https://wolfgate.test/wiki"));
        Assert.That((window.FocusManager?.GetFocusedElement() as Button)?.Content, Is.EqualTo("Cancel"), "A stray key must not be a yes");

        Press(window, PhysicalKey.Escape);
        await Settle();
        Assert.That(viewModel.OverlayViewModel, Is.Null);
        Assert.That(guides.ShowPage, Is.True, "Only the question goes away");

        // Nothing but websites.
        foreach (var address in new[] { "file:///etc/passwd", "steam://run/1", "javascript:alert(1)", "nonsense" })
        {
            viewModel.AskToOpen(address);
            Assert.That(viewModel.OverlayViewModel, Is.Null, address);
        }

        // An address that only looks like another one shows its real letters.
        Assert.That(new OpenLinkViewModel(viewModel, new Uri("https://w\u043Elfgate.test/")).Host, Does.StartWith("xn--"));
        window.Close();
    });

    [Test]
    public void TheVersionOfTheServerComesFirst()
    {
        var games = new[] { ("b", "2"), ("a", "3"), ("a", "2"), ("a", "1") }.Select((g, i) => new InstalledGame(i, g.Item1, g.Item2, DateTime.UtcNow)).ToList();
        Assert.That(GuidesTabViewModel.Pick(games, new ServerBuildInformation { ForkId = "a", Version = "1" })!.Id, Is.EqualTo(3));
        Assert.That(GuidesTabViewModel.Pick(games, new ServerBuildInformation { ForkId = "a", Version = "9" })!.Id, Is.EqualTo(1));
        Assert.That(GuidesTabViewModel.Pick(games, new ServerBuildInformation { ForkId = "c", Version = "1" })!.Id, Is.EqualTo(0));
        Assert.That(GuidesTabViewModel.Pick(games, null)!.Id, Is.EqualTo(0));
        Assert.That(GuidesTabViewModel.Pick([], null), Is.Null);
    }

    [Test]
    public void OnlyRealPicturesAreDecoded()
    {
        byte[] head = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52, 0, 0, 1, 0, 0, 0, 0, 16];
        Assert.That(GuidePageView.GetPngSize(head), Is.EqualTo(new PixelSize(256, 16)));
        Assert.That(GuidePageView.GetPngSize(head.AsSpan(0, 20)), Is.Null);
        Assert.That(GuidePageView.GetPngSize("GIF89a, and then some more bytes"u8), Is.Null);
    }

    private static void Press(Window window, PhysicalKey key)
    {
        window.KeyPressQwerty(key, RawInputModifiers.None);
        window.KeyReleaseQwerty(key, RawInputModifiers.None);
    }
}
