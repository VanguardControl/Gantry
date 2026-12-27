// SPDX-License-Identifier: AGPL-3.0-or-later
#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Dapper;
using NUnit.Framework;
using SS14.Launcher.Models.ContentManagement;
using SS14.Launcher.Models.Guides;

namespace SS14.Launcher.Tests;

[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class GuideTests
{
    private sealed class MadeUpFiles(Dictionary<string, string> files) : IGameFiles
    {
        public IEnumerable<(string Path, byte[] Data)> ReadAll(string folder, string end, int maxSize) => files
            .Where(f => f.Key.StartsWith(folder + "/", StringComparison.Ordinal) && f.Key.EndsWith(end, StringComparison.Ordinal) && f.Value.Length <= maxSize)
            .Select(f => (f.Key, Encoding.UTF8.GetBytes(f.Value)));

        public byte[]? Read(string path, int maxSize) => files.TryGetValue(path, out var text) ? Encoding.UTF8.GetBytes(text) : null;
    }

    // ---- Pages ----

    private static string Show(GuidePage page) => string.Join("\n", page.Blocks.Select(b => b switch
    {
        GuideHeading h => $"h{h.Level}:{h.Text}",
        GuidePicture p => $"picture:{p.Path}|{p.State}|{p.Caption}",
        GuideParagraph p => $"{(p.Kind == null ? "" : p.Kind + ":")}{new string('-', p.Level)}{string.Concat(p.Texts.Select(Show))}",
        _ => "?"
    }));

    private static string Show(GuideText text)
    {
        var look = $"{(text.IsBold ? "b" : "")}{(text.IsItalic ? "i" : "")}{(text.IsMono ? "m" : "")}";
        var shown = look.Length == 0 ? text.Text : $"<{look}>{text.Text}</>";
        return text.Link == null ? shown : $"({shown}->{text.Link.Kind}:{text.Link.Target})";
    }

    [TestCase("# One\n## Two\n#### Four", "h1:One\nh2:Two\nh3:Four")]
    [TestCase("First line\nsecond line\n\nNext", "First line second line\nNext")]
    [TestCase("- a\n- b\n-- c", "-a\n-b\n--c")]
    [TestCase("This is **bold**, *leaning* and ***both***.", "This is <b>bold</>, <i>leaning</> and <bi>both</>.")]
    [TestCase("2 * 3 * 4 and **open", "2 * 3 * 4 and **open")]
    [TestCase("Press `Z` or \\*this\\*", "Press <m>Z</> or *this*")]
    [TestCase("See [Piloting](Piloting) and [the Lattice](WGLatticeGuide#drift).", "See (Piloting->Page:Piloting) and (the Lattice->Page:WGLatticeGuide).")]
    [TestCase("[Kyphrus](lore:Kyphrus)", "(Kyphrus->Page:Kyphrus)")]
    [TestCase("[textlink=\"Old\" link=\"OldPage\"]", "(Old->Page:OldPage)")]
    [TestCase("[color=#a4885c]colored[/color] [bold]old[/bold] [Air] here", "colored <b>old</> [Air] here")]
    [TestCase("Use [keybind=\"OpenGuidebook\"/] now", "Use <m>Open Guidebook</> now")]
    [TestCase("At https://example.org/a_b, see", "At (https://example.org/a_b->Website:https://example.org/a_b), see")]
    [TestCase("> [!TIP]\n> Buy *fuel*.\n> Now.\nAfter", "tip:Buy <i>fuel</>. Now.\nAfter")]
    [TestCase("<!-- not\nshown -->\n# Shown", "h1:Shown")]
    [TestCase("![The helm](/Textures/a.png)", "picture:/Textures/a.png||The helm")]
    [TestCase("Here ![the helm](/Textures/a.png) is", "Here the helm is")]
    [TestCase("<GuideImage Path=\"/Textures/a.rsi\" State=\"icon\" Caption=\"An icon\"/>", "picture:/Textures/a.rsi|icon|An icon")]
    [TestCase("<Document>\n<Box>\nIn a box\n</Box>\n</Document>", "In a box")]
    [TestCase("a \\<tag> and \\[bracket]", "a <tag> and [bracket]")]
    public void APageIsRead(string source, string expected)
    {
        Assert.That(Show(GuidePageParser.Parse(source)), Is.EqualTo(expected));
    }

    [Test]
    public void APictureOnItsOwnLineIsAPicture()
    {
        var page = GuidePageParser.Parse("Text\n![The helm](/Textures/a.png)\nMore");
        Assert.That(Show(page), Is.EqualTo("Text\npicture:/Textures/a.png||The helm\nMore"));
        Assert.That(page.HasMissingParts, Is.False);
    }

    [Test]
    public void WhatOnlyTheGameCanShowIsLeftOutAndSaid()
    {
        var page = GuidePageParser.Parse("Before\n<GuideEntityEmbed Entity=\"X\" Caption=\"A *wrench*\"/>\n<CommandButton Text=\"x\" Command=\"quit\"/>\nAfter");
        Assert.That(Show(page), Is.EqualTo("Before\nA *wrench*\nAfter"));
        Assert.That(page.HasMissingParts, Is.True);
        Assert.That(GuidePageParser.Parse("Just text").HasMissingParts, Is.False);
    }

    [TestCase("[x](javascript:alert)")]
    [TestCase("file:///etc/passwd ftp://x.test ss14://x.test steam://run")]
    [TestCase("[cmdlink=\"Quit\" command=\"quit\"/]")]
    [TestCase("<a href=\"https://x.test\">x</a>")]
    public void OnlyPagesAndWebsitesAreLinks(string source)
    {
        var links = GuidePageParser.Parse(source).Blocks.OfType<GuideParagraph>().SelectMany(p => p.Texts).Select(t => t.Link).Where(l => l != null).ToList();
        Assert.That(links.Where(l => l!.Kind == GuideLinkKind.Website), Is.Empty);
    }

    /// <summary>A server's files can be made to keep us busy or to crash us.</summary>
    [Test]
    public void AHostilePageIsReadInTime([Values(
        "[", "[a ", "[a=", "[a=\"", "<", "<a ", "<a b=\"", "*a", "**", "`", "![", "[a](", "\\", "<!--", "> [!TIP]\n>", "- ", "[bold]", "https://", "# ", "\u0001")] string part)
    {
        var source = string.Concat(Enumerable.Repeat(part, 256 * 1024 / part.Length));
        var start = Stopwatch.GetTimestamp();
        Assert.DoesNotThrow(() => GuidePageParser.Parse(source));
        Assert.That(Stopwatch.GetElapsedTime(start), Is.LessThan(TimeSpan.FromSeconds(20)));
    }

    /// <summary>Runs of spaces that a pattern could read again from every place in them. Each took seconds to minutes.</summary>
    [TestCase("[", " ", "x")]
    [TestCase("[a", " ", "x")]
    [TestCase("# a", " ", "b")]
    [TestCase("[a=", " ", "x")]
    public void LongRunsAreReadOnlyOnce(string before, string run, string after)
    {
        var line = before + string.Concat(Enumerable.Repeat(run, 9_900)) + after;
        var source = string.Join("\n\n", Enumerable.Repeat(line, 25));
        GuidePageParser.Parse(source[..100]);
        var start = Stopwatch.GetTimestamp();
        GuidePageParser.Parse(source);
        Assert.That(Stopwatch.GetElapsedTime(start), Is.LessThan(TimeSpan.FromSeconds(1)));
    }

    [Test]
    public void AttributesAreReadOnlyOnce()
    {
        var source = string.Concat(Enumerable.Repeat($"<x {new string('a', 3900)}>", 65));
        var start = Stopwatch.GetTimestamp();
        GuidePageParser.Parse(source);
        Assert.That(Stopwatch.GetElapsedTime(start), Is.LessThan(TimeSpan.FromSeconds(1)));
    }

    [Test]
    public void AParagraphHasALimitedNumberOfLinksAndPieces()
    {
        var links = GuidePageParser.Parse(string.Join('\n', Enumerable.Repeat(string.Concat(Enumerable.Repeat("[a](b)", 1000)), 40)));
        var texts = links.Blocks.OfType<GuideParagraph>().SelectMany(p => p.Texts).ToList();
        Assert.That(texts.Count(t => t.Link != null), Is.EqualTo(GuidePageParser.MaxLinks));
        Assert.That(texts, Has.Count.LessThan(GuidePageParser.MaxLinks * 2 + 2), "What comes after them is one piece");

        var looks = GuidePageParser.Parse(string.Join("\n\n", Enumerable.Repeat(string.Concat(Enumerable.Repeat("**a**b", 1500)), 20)));
        Assert.That(looks.Blocks.OfType<GuideParagraph>().Sum(p => p.Texts.Count), Is.LessThanOrEqualTo(GuidePageParser.MaxPieces + 20));

        var text = GuidePageParser.Parse(string.Join('\n', Enumerable.Repeat(new string('x', 9000), 20)));
        Assert.That(((GuideParagraph)text.Blocks.Single()).Texts.Sum(t => t.Text.Length), Is.LessThan(20_100));
    }

    [Test]
    public void ReadingCanBeStopped()
    {
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        Assert.Throws<OperationCanceledException>(() => GuidePageParser.Parse("a", stop.Token));
        Assert.Throws<OperationCanceledException>(() => GameChanges.Read("Entries: []", "x", stop.Token));
    }

    // ---- The library ----

    private const string Entries = """
        # A comment
        - type: entity
          id: NotAGuide
          components:
          - type: Sprite
            layers: [ { state: a } ]

        - type: guideEntry
          id: Start
          name: guide-start
          text: "/ServerInfo/Start.md"
          priority: 5
          icon:
            entity: Wrench
          keywords: [ beginning, newbie ]
          children:
          - Ships
          - Missing
          - Start

        - type: guideEntry
          id: Ships
          name: guide-ships
          text: "/ServerInfo/Ships.md"

        - type: guideEntry
          id: First
          name: A plain name
          text: "/ServerInfo/First.xml"
          priority: 1

        - type: guideEntry
          id: OurRules
          name: guide-rules
          text: "/ServerInfo/Rules.md"
          ruleEntry: true

        - type: guideEntry
          id: Old
          name: guide-old
          text: "/ServerInfo/Old.md"
          lore: true
          children:
          - Older

        - type: guideEntry
          id: Older
          name: guide-older
          text: "/ServerInfo/Older.md"

        - type: guideEntry
          id: NoFile
          name: guide-none
          text: "/ServerInfo/None.md"
        """;

    private static Dictionary<string, string> Files() => new()
    {
        ["Prototypes/Guidebook/a.yml"] = Entries,
        ["Prototypes/broken.yml"] = "- type: guideEntry\n  id: [ {",
        ["Prototypes/other.yml"] = "just: text # guideEntry",
        ["Locale/en-US/guide.ftl"] = "guide-start = Getting Started\nguide-ships = Ships { $x }\n# guide-old = no\nguide-old = History\nguide-older = Before\nguide-rules = Server Rules\n",
        ["ServerInfo/Start.md"] = "# Start\nThe helm is at the front.",
        ["ServerInfo/Ships.md"] = "Ships fly.",
        ["ServerInfo/First.xml"] = "<Document>\nHello\n</Document>",
        ["ServerInfo/Rules.md"] = "Be kind.",
        ["ServerInfo/Old.md"] = "Long ago.",
        ["ServerInfo/Older.md"] = "Longer ago."
    };

    [Test]
    public void EntriesAreArrangedAsInTheGame()
    {
        var library = GuideLibrary.Load(new MadeUpFiles(Files()));
        Assert.That(library.Roots[GuideSection.Guide].Select(e => e.Title), Is.EqualTo(new[] { "A plain name", "Getting Started" }));
        Assert.That(library.Roots[GuideSection.Rules].Select(e => e.Title), Is.EqualTo(new[] { "Server Rules" }));
        Assert.That(library.Roots[GuideSection.Lore].Select(e => e.Title), Is.EqualTo(new[] { "History" }));
        Assert.That(library.Entries["Older"].Section, Is.EqualTo(GuideSection.Lore));
        Assert.That(library.Entries["Start"].Children, Is.EqualTo(new[] { "Ships" }));
        Assert.That(library.Entries["Ships"].Title, Is.EqualTo("Ships"));
        Assert.That(library.Entries, Does.Not.ContainKey("NotAGuide"));
        Assert.That(library.GetPage(library.Entries["NoFile"]), Is.Null);
    }

    [Test]
    public void SearchingLooksAtTitlesWordsAndText()
    {
        var library = GuideLibrary.Load(new MadeUpFiles(Files()));
        Assert.That(library.Find("getting", GuideSection.Guide).Single().Id, Is.EqualTo("Start"));
        Assert.That(library.Find("newb", GuideSection.Guide).Single().Id, Is.EqualTo("Start"));
        Assert.That(library.Find("HELM front", GuideSection.Guide).Single().Id, Is.EqualTo("Start"));
        Assert.That(library.Find("helm", GuideSection.Lore), Is.Empty);
        Assert.That(library.Find("  ", GuideSection.Guide), Is.Empty);
    }

    [TestCase("- &a type: guideEntry\n  id: X\n  text: y\n  children: *a")]
    [TestCase("&a [*a]: 1\ntype: guideEntry")]
    [TestCase("- &a { *a: 1, type: guideEntry }")]
    [TestCase("- type: guideEntry\n  ? [a, b]\n  : c\n  id: Y\n  text: z")]
    public void HostileYamlIsOnlySkipped(string yaml)
    {
        Assert.DoesNotThrow(() => GuideLibrary.Load(new MadeUpFiles(new Dictionary<string, string> { ["Prototypes/a.yml"] = yaml })));
    }

    [Test]
    public void DeepYamlIsOnlySkipped()
    {
        foreach (var text in new[] { new string('[', 200_000), string.Concat(Enumerable.Repeat("{a: ", 100_000)), string.Concat(Enumerable.Repeat("- ", 100_000)) })
        {
            Assert.DoesNotThrow(() => GuideLibrary.Load(new MadeUpFiles(new Dictionary<string, string> { ["Prototypes/a.yml"] = $"- type: guideEntry\n  x: {text}" })));
        }
    }

    [TestCase("/Textures/a.png", null, true)]
    [TestCase("/Textures/a.rsi", "icon", true)]
    [TestCase("/Textures/a.rsi", "none", false)]
    [TestCase("/Textures/a.rsi", null, false)]
    [TestCase("/Prototypes/a.png", null, false)]
    [TestCase("/Textures/a.txt", null, false)]
    [TestCase("../../secret.png", null, false)]
    [TestCase("C:\\secret.png", null, false)]
    public void PicturesOnlyComeFromTheTextures(string path, string? state, bool isThere)
    {
        var library = GuideLibrary.Load(new MadeUpFiles(new Dictionary<string, string>
        {
            ["Textures/a.png"] = "x", ["Textures/a.txt"] = "x", ["Prototypes/a.png"] = "x",
            ["Textures/a.rsi/icon.png"] = "x", ["Textures/a.rsi/meta.json"] = """{ "size": { "x": 32, "y": 48 } }"""
        }));
        var picture = library.ReadPicture(new GuidePicture(path, state, ""));
        Assert.That(picture != null, Is.EqualTo(isThere));
        if (state != null && isThere)
            Assert.That((picture!.Value.Width, picture.Value.Height), Is.EqualTo((32, 48)));
    }

    // ---- With real files ----

    private sealed class Folder(string root) : IGameFiles
    {
        public IEnumerable<(string Path, byte[] Data)> ReadAll(string folder, string end, int maxSize) => Directory
            .EnumerateFiles(Path.Combine(root, folder), "*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(end, StringComparison.Ordinal) && new FileInfo(f).Length <= maxSize)
            .Select(f => (Path.GetRelativePath(root, f).Replace('\\', '/'), File.ReadAllBytes(f)));

        public byte[]? Read(string path, int maxSize) => File.Exists(Path.Combine(root, path)) ? File.ReadAllBytes(Path.Combine(root, path)) : null;
    }

    /// <summary>Set GANTRY_GAME_RESOURCES to the Resources folder of a game's source to see what Gantry makes of it.</summary>
    [Test]
    [Explicit]
    public void ReadARealGame()
    {
        var start = Stopwatch.GetTimestamp();
        var library = GuideLibrary.Load(new Folder(Environment.GetEnvironmentVariable("GANTRY_GAME_RESOURCES")!));
        TestContext.Out.WriteLine($"LOADED {library.Entries.Count} entries in {Stopwatch.GetElapsedTime(start).TotalSeconds:0.0} s");
        foreach (var (section, roots) in library.Roots)
        {
            TestContext.Out.WriteLine($"{section}: {library.Entries.Values.Count(e => e.Section == section)} entries, first: {string.Join(", ", roots.Take(12).Select(e => e.Title))}");
        }

        var pages = library.Entries.Values.Select(e => (Entry: e, Page: library.GetPage(e))).ToList();
        TestContext.Out.WriteLine($"MOST links {pages.Max(p => Count(p.Page, t => t.Link != null))}, pieces {pages.Max(p => Count(p.Page, _ => true))}, "
                                  + $"paragraph {pages.Max(p => (p.Page?.Blocks ?? []).OfType<GuideParagraph>().Select(b => b.Texts.Sum(t => t.Text.Length)).DefaultIfEmpty().Max())}");
        static int Count(GuidePage? page, Func<GuideText, bool> which) => (page?.Blocks ?? []).OfType<GuideParagraph>().SelectMany(b => b.Texts).Count(which);
        TestContext.Out.WriteLine($"NO FILE {string.Join(", ", pages.Where(p => p.Page == null).Select(p => p.Entry.Id))}");
        TestContext.Out.WriteLine($"EMPTY {string.Join(", ", pages.Where(p => p.Page?.Blocks.Count == 0).Select(p => p.Entry.Id))}");
        TestContext.Out.WriteLine($"MISSING PARTS {pages.Count(p => p.Page?.HasMissingParts == true)}");
        TestContext.Out.WriteLine($"KEYS AS TITLES {string.Join(", ", library.Entries.Values.Where(e => !e.Title.Contains(' ') && e.Title.Contains('-')).Select(e => e.Title).Take(20))}");
        var texts = pages.SelectMany(p => (p.Page?.Blocks ?? []).OfType<GuideParagraph>().SelectMany(b => b.Texts).Select(t => (p.Entry.Id, Text: t))).ToList();
        var dead = texts.Where(t => t.Text.Link is { Kind: GuideLinkKind.Page } link && !library.Entries.ContainsKey(link.Target)).Select(t => $"{t.Id}>{t.Text.Link!.Target}").Distinct().ToList();
        TestContext.Out.WriteLine($"DEAD LINKS {dead.Count}: {string.Join(", ", dead.Take(20))}");
        TestContext.Out.WriteLine($"WEBSITES {string.Join(", ", texts.Where(t => t.Text.Link?.Kind == GuideLinkKind.Website).Select(t => t.Text.Link!.Target).Distinct())}");
        TestContext.Out.WriteLine("ODD " + string.Join("\nODD ", texts.Where(t => t.Text.Link == null && !t.Text.IsMono && t.Text.Text.AsSpan().IndexOfAny("[]<>`") >= 0).Select(t => $"{t.Id}: {t.Text.Text}").Take(40)));
        var pictures = pages.SelectMany(p => (p.Page?.Blocks ?? []).OfType<GuidePicture>()).ToList();
        TestContext.Out.WriteLine($"PICTURES {pictures.Count}, not found {pictures.Count(p => library.ReadPicture(p) == null)}");
    }
}

/// <summary>The same through the database that the game itself starts from.</summary>
[TestFixture]
public sealed class InstalledGameFilesTests
{
    [Test]
    public void FilesAreReadOutOfTheDatabase()
    {
        new ContentManager().Initialize();
        using var con = ContentManager.GetSqliteConnection();
        con.Execute("INSERT INTO ContentVersion (Id, Hash, ForkId, ForkVersion, LastUsed) VALUES (901, x'01', 'guides', '1', '2100-01-01'), (902, x'02', 'guides', '2', '2100-01-02')");
        try
        {
            Add(901, 9011, "ServerInfo/a.md", "one"u8.ToArray());
            Add(901, 9012, "ServerInfo/large.md", new byte[5000]);
            Add(901, 9013, "ServerInfoOther/b.md", "no"u8.ToArray());
            Add(902, 9014, "ServerInfo/a.md", "two"u8.ToArray());

            Assert.That(InstalledGameFiles.List().Where(g => g.ForkId == "guides").Select(g => g.Version), Is.EqualTo(new[] { "2", "1" }));
            var files = new InstalledGameFiles(901);
            Assert.That(files.ReadAll("ServerInfo", ".md", 100).Select(f => (f.Path, Encoding.UTF8.GetString(f.Data))), Is.EqualTo(new[] { ("ServerInfo/a.md", "one") }));
            Assert.That(files.Read("ServerInfo/a.md", 100), Is.EqualTo("one"u8.ToArray()));
            Assert.That(files.Read("ServerInfo/large.md", 100), Is.Null);
            Assert.That(files.Read("none", 100), Is.Null);
        }
        finally
        {
            con.Execute("DELETE FROM ContentVersion WHERE Id IN (901, 902); DELETE FROM Content WHERE Id BETWEEN 9011 AND 9014");
        }

        void Add(int version, int id, string path, byte[] data)
        {
            con.Execute("INSERT INTO Content (Id, Hash, Size, Compression, Data) VALUES (@id, @hash, @size, 0, @data)",
                new { id, hash = BitConverter.GetBytes(id), size = data.Length, data });
            con.Execute("INSERT INTO ContentManifest (VersionId, Path, ContentId) VALUES (@version, @path, @id)", new { version, path, id });
        }
    }
}
