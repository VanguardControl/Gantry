// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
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
                Show(await Task.Run(() => GuideLibrary.Load(new InstalledGameFiles(game.Id))));

            _loaded = game.Id;
            MessageKey = _library!.Entries.Count == 0 ? "gantry-guide-none"
                : build != null && (build.ForkId != game.ForkId || build.Version != game.Version) ? "gantry-guide-other-version"
                : "";
        }
        catch (Exception e) when (e is SqliteException or IOException or InvalidDataException or UnauthorizedAccessException)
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
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or NotSupportedException or IOException)
        {
            return null;
        }
    }

    /// <summary>The server's own version, else the last one of the same game, else the last one at all.</summary>
    internal static InstalledGame? Pick(IReadOnlyList<InstalledGame> games, ServerBuildInformation? build)
        => games.FirstOrDefault(g => g.ForkId == build?.ForkId && g.Version == build?.Version)
           ?? games.FirstOrDefault(g => g.ForkId == build?.ForkId)
           ?? games.FirstOrDefault();

    /// <summary>Begins with the list again, and with what an earlier message said forgotten.</summary>
    internal void Show(GuideLibrary? library)
    {
        MessageKey = "";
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

        var changes = await Task.Run(library.GetChanges);
        if (library != _library)
            return;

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

    public void OpenEntry(string id)
    {
        if (_library?.Entries.GetValueOrDefault(id) is not { } entry || _library.GetPage(entry) is not { } page)
        {
            MessageKey = "gantry-guide-no-page";
            OnPropertyChanged(nameof(Message));
            return;
        }

        if (_entry != null && _entry != entry)
            _before.Push(_entry.Id);

        ShowEntry(entry, page);
    }

    private void ShowEntry(GuideEntry? entry, GuidePage? page)
    {
        if (MessageKey == "gantry-guide-no-page")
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
            if (_library?.Entries.GetValueOrDefault(id) is { } entry && _library.GetPage(entry) is { } page)
            {
                ShowEntry(entry, page);
                return;
            }
        }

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
