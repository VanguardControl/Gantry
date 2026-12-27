// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Globalization;
using SS14.Launcher.Models.Alerts;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.Toolkit.Mvvm.ComponentModel;
using Serilog;
using SS14.Launcher.Localization;
using SS14.Launcher.Models;
using SS14.Launcher.Models.Guides;
using SS14.Launcher.Utility;

namespace SS14.Launcher.ViewModels.MainWindowTabs;

/// <summary>An entry that can be opened.</summary>
public sealed record GuideListEntry(string Id, string Title)
{
    public override string ToString() => Title;
}

/// <summary>
/// The guidebook, the rules and the lore, from the game files that are already on this PC. Nothing is downloaded for it.
/// </summary>
public sealed partial class GuidesTabViewModel(MainWindowViewModel window, HttpClient http) : MainWindowTabViewModel
{
    private static readonly TimeSpan AskTimeout = TimeSpan.FromSeconds(3);

    // Far more than any real game needs.
    private static readonly TimeSpan LoadTime = TimeSpan.FromMinutes(2);
    internal static TimeSpan PageTime { get; set; } = TimeSpan.FromSeconds(10);

    private readonly LocalizationManager _loc = LocalizationManager.Instance;
    private readonly Stack<string> _before = new();

    private GuideLibrary? _library;
    private long? _loaded;
    private bool _isLoading;
    private GuideEntry? _entry;
    private GuideSection _section;
    private string _search = "";

    [ObservableProperty] private string _messageKey = "";

    public override string Name => _loc.GetString("gantry-guide-title");

    // ---- Loading ----

    public override void Selected() => Load();

    private async void Load()
    {
        if (_isLoading)
            return;

        _isLoading = true;
        Refresh();
        try
        {
            var games = await Task.Run(InstalledGameFiles.List);
            var build = games.Count == 0 ? null : await AskServer();
            var game = Pick(games, build);
            if (game == null)
            {
                // The files can be gone while a page is open, because the player deleted them in Settings.
                Show(null);
                _loaded = null;
                MessageKey = "gantry-guide-no-game";
                return;
            }

            if (_loaded != game.Id)
                Show(await RunLimited(c => GuideLibrary.Load(new InstalledGameFiles(game.Id), c), LoadTime));

            _loaded = game.Id;
            SourceText = DescribeSource(game, build);
            MessageKey = _library!.Entries.Count == 0 ? "gantry-guide-none" : "";
        }
        catch (Exception e) when (e is SqliteException or IOException or InvalidDataException or UnauthorizedAccessException or OperationCanceledException
                                      or TimeoutException)
        {
            Log.Warning(e, "Unable to read the guidebook");
            MessageKey = "gantry-guide-failed";
        }
        finally
        {
            _isLoading = false;
            Refresh();
        }
    }

    /// <summary>Runs it in the background, and stops waiting for it after a while whatever it does.</summary>
    private static async Task<T> RunLimited<T>(Func<CancellationToken, T> work, TimeSpan time)
    {
        using var limit = new CancellationTokenSource(time);
        var token = limit.Token;
        return await Task.Run(() => work(token), CancellationToken.None).WaitAsync(time + TimeSpan.FromSeconds(1));
    }

    /// <summary>What the server on Home runs. Null if it doesn't say.</summary>
    private async Task<ServerBuildInformation?> AskServer()
    {
        if (!window.HomeServer.IsSet || !UriHelper.TryParseSs14Uri(window.HomeServer.Address, out var server))
            return null;

        using var timeout = new CancellationTokenSource(AskTimeout);
        try
        {
            return (await http.GetFromJsonAsync<ServerInfo>(UriHelper.GetServerInfoAddress(server), timeout.Token))?.BuildInformation;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or NotSupportedException or IOException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>The server's own files, else the last ones of the same game, else the last ones at all.</summary>
    internal static InstalledGame? Pick(IReadOnlyList<InstalledGame> games, ServerBuildInformation? build)
        => games.FirstOrDefault(g => IsExact(g, build))
           ?? games.FirstOrDefault(g => g.ForkId == build?.ForkId && g.Version == build?.Version)
           ?? games.FirstOrDefault(g => g.ForkId == build?.ForkId)
           ?? games.FirstOrDefault();

    /// <summary>
    /// Whether these are the server's files. Only the hash proves that, because any server can call its game by the name of another one.
    /// </summary>
    internal static bool IsExact(InstalledGame game, ServerBuildInformation? build) => build switch
    {
        { ManifestHash.Length: > 0 } => game.Hash.Equals(build.ManifestHash, StringComparison.OrdinalIgnoreCase),
        { Hash.Length: > 0 } => game.ZipHash.Equals(build.Hash, StringComparison.OrdinalIgnoreCase),
        _ => false
    };

    /// <summary>Whose pages these are, unless they are the ones of the server on Home.</summary>
    private string DescribeSource(InstalledGame game, ServerBuildInformation? build) => IsExact(game, build) ? "" : _loc.GetString(
        build == null ? "gantry-guide-source-unknown" : "gantry-guide-source-other",
        ("game", CleanName(game.ForkId)), ("version", CleanName(game.Version)), ("time", game.LastUsed.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)));

    private string CleanName(string text) => string.IsNullOrWhiteSpace(text) ? _loc.GetString("gantry-guide-source-nameless") : DesktopAlerts.Clean(text, 40);

    /// <summary>Above the list and above every page, so that nobody takes the rules of another server for the ones of Home.</summary>
    public string SourceText { get; internal set; } = "";

    /// <summary>Begins with the list again, and with what an earlier message said forgotten.</summary>
    internal void Show(GuideLibrary? library)
    {
        MessageKey = "";
        SourceText = "";
        _request++;
        _library = library;
        _before.Clear();
        _entry = null;
        _showChanges = false;
        Page = null;
        Refresh();
    }

    private void Refresh() => OnPropertyChanged(string.Empty);

    public bool IsLoading => _isLoading && _library == null;
    public string Message => MessageKey.Length == 0 ? "" : _loc.GetString(MessageKey);
    public GuideLibrary? Library => _library;

    // ---- The list ----

    public bool ShowList => !ShowPage;
    public bool HasSections => Sections.Count > 0;

    /// <summary>The sections that this game has.</summary>
    public IReadOnlyList<GuideSectionButton> Sections => _library == null ? [] : Enum.GetValues<GuideSection>()
        .Where(s => _library.Roots[s].Count > 0)
        .Select(s => new GuideSectionButton(this, s, _loc.GetString($"gantry-guide-section-{s.ToString().ToLowerInvariant()}"), s == _section))
        .ToList();

    internal void Open(GuideSection section)
    {
        _section = section;
        Refresh();
    }

    public string Search
    {
        get => _search;
        set
        {
            _search = value;
            OnPropertyChanged(nameof(Search));
            OnPropertyChanged(nameof(Entries));
            OnPropertyChanged(nameof(HasFoundNothing));
        }
    }

    public IReadOnlyList<GuideListEntry> Entries => _library == null ? []
        : MakeList(string.IsNullOrWhiteSpace(_search) ? _library.Roots[_section] : _library.Find(_search, _section));

    public bool HasFoundNothing => HasSections && Entries.Count == 0;

    private static IReadOnlyList<GuideListEntry> MakeList(IEnumerable<GuideEntry> entries) => entries.Select(e => new GuideListEntry(e.Id, e.Title)).ToList();

    // ---- What is new in the game ----

    private bool _showChanges;

    public async void OpenChanges()
    {
        if (_library is not { } library)
            return;

        var request = ++_request;
        IReadOnlyList<GameChange>? changes;
        try
        {
            changes = await RunLimited(library.GetChanges, PageTime);
        }
        catch (Exception e)
        {
            Log.Warning(e, "The changes of the game can't be read");
            changes = null;
        }

        if (request != _request)
            return;

        if (changes == null)
        {
            MessageKey = "gantry-guide-bad-page";
            Refresh();
            return;
        }

        if (changes.Count == 0)
        {
            MessageKey = "gantry-guide-no-changes";
            Refresh();
            return;
        }

        MessageKey = "";
        _showChanges = true;
        Page = GameChanges.ToPage(changes, NameKind);
        Refresh();
    }

    private string NameKind(string kind) => _loc.TryGetString($"gantry-changes-{kind.ToLowerInvariant()}") ?? _loc.GetString("gantry-changes-other");

    // ---- A page ----

    public bool ShowPage => _entry != null || _showChanges;
    public string PageTitle => _showChanges ? _loc.GetString("gantry-guide-changes") : _entry?.Title ?? "";
    public GuidePage? Page { get; private set; }

    /// <summary>The pages below this one.</summary>
    public IReadOnlyList<GuideListEntry> Children => _entry == null || _library == null ? [] : MakeList(_entry.Children.Select(id => _library.Entries[id]));

    public bool HasChildren => Children.Count > 0;
    public bool HasMissingParts => Page?.HasMissingParts == true;

    // Only what was asked for last is shown.
    private int _request;

    /// <summary>For tests, which have to wait for it.</summary>
    internal Task Reading { get; private set; } = Task.CompletedTask;

    public void OpenEntry(string id)
    {
        if (_library?.Entries.GetValueOrDefault(id) is { } entry && _library.HasPage(entry))
            Reading = ReadPage(_library, entry, isBack: false);
        else
            Say("gantry-guide-no-page");
    }

    private void Say(string key)
    {
        MessageKey = key;
        OnPropertyChanged(nameof(Message));
    }

    private async Task ReadPage(GuideLibrary library, GuideEntry entry, bool isBack)
    {
        var request = ++_request;
        GuidePage? page;
        try
        {
            page = await RunLimited(c => library.GetPage(entry, c), PageTime);
        }
        catch (Exception e)
        {
            // It comes from a server, and everything else still works without it.
            Log.Warning(e, "A page of the guidebook can't be read");
            page = null;
        }

        if (request != _request)
            return;

        if (page == null)
        {
            Say("gantry-guide-bad-page");
            return;
        }

        if (!isBack && _entry != null && _entry != entry)
            _before.Push(_entry.Id);

        ShowEntry(entry, page);
    }

    private void ShowEntry(GuideEntry? entry, GuidePage? page)
    {
        if (MessageKey is "gantry-guide-no-page" or "gantry-guide-bad-page")
            MessageKey = "";

        _entry = entry;
        _showChanges = false;
        Page = page;
        if (entry != null)
            _section = entry.Section;
        Refresh();
    }

    /// <summary>To the page before, and from the first one to the list.</summary>
    public void Back()
    {
        while (_before.TryPop(out var id))
        {
            if (_library?.Entries.GetValueOrDefault(id) is { } entry && _library.HasPage(entry))
            {
                Reading = ReadPage(_library, entry, isBack: true);
                return;
            }
        }

        _request++;
        ShowEntry(null, null);
    }

    public void Follow(GuideLink link)
    {
        if (link.Kind == GuideLinkKind.Page)
            OpenEntry(link.Target);
        else
            window.AskToOpen(link.Target);
    }
}

public sealed class GuideSectionButton(GuidesTabViewModel tab, GuideSection section, string name, bool isOpen)
{
    public string Name => name;
    public bool IsOpen => isOpen;

    // The color alone doesn't tell everybody which one is open.
    public string SpokenName => isOpen ? LocalizationManager.Instance.GetString("gantry-guide-section-open", ("name", name)) : name;

    public void Open() => tab.Open(section);
}
