// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Serilog;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace SS14.Launcher.Models.Guides;

public enum GuideSection
{
    Guide,
    Rules,
    Lore
}

/// <summary>One entry of the guidebook.</summary>
/// <param name="Children">The entries below it, in the order of the game.</param>
public sealed record GuideEntry(string Id, string Title, string Path, GuideSection Section, IReadOnlyList<string> Children, IReadOnlyList<string> Keywords);

/// <summary>
/// The guidebook, the rules and the lore out of the files of a game version. All of it was written by the server's people and came over the
/// network, so it is only ever read as data.
/// </summary>
public sealed partial class GuideLibrary
{
    private const int MaxFile = 1024 * 1024;
    private const int MaxPage = 256 * 1024;
    private const int MaxPicture = 4 * 1024 * 1024;
    private const int MaxEntries = 3000;
    private const int MaxFound = 60;
    private const int MaxTitle = 200;
    private const int MaxWords = 10;

    // Of all pages together. They stay in memory, and a search looks at all of them.
    private const int MaxSources = 16 * 1024 * 1024;

    [GeneratedRegex(@"\{[^{}]*\}")]
    private static partial Regex Placeables();

    private readonly IGameFiles _files;
    private readonly Dictionary<string, string> _sources = [];

    private GuideLibrary(IGameFiles files)
    {
        _files = files;
    }

    public IReadOnlyDictionary<string, GuideEntry> Entries { get; private set; } = new Dictionary<string, GuideEntry>();

    /// <summary>The first entries of each section, in the order of the game.</summary>
    public IReadOnlyDictionary<GuideSection, IReadOnlyList<GuideEntry>> Roots { get; private set; } = new Dictionary<GuideSection, IReadOnlyList<GuideEntry>>();

    // ---- Reading ----

    private sealed class RawEntry
    {
        public string Id = "", Name = "", Text = "";
        public readonly List<string> Children = [];
        public readonly List<string> Keywords = [];
        public int Priority;
        public bool IsRule, IsLore;
    }

    /// <summary>Takes a second or two, so not on the UI thread.</summary>
    public static GuideLibrary Load(IGameFiles files, CancellationToken cancel = default)
    {
        var library = new GuideLibrary(files);
        var raw = new Dictionary<string, RawEntry>();
        foreach (var (path, data) in files.ReadAll("Prototypes", ".yml", MaxFile))
        {
            cancel.ThrowIfCancellationRequested();
            if (data.AsSpan().IndexOf("guideEntry"u8) < 0)
                continue;

            foreach (var entry in ReadEntries(Encoding.UTF8.GetString(data), path))
            {
                if (raw.Count < MaxEntries && entry.Id.Length > 0 && entry.Text.Length > 0)
                    raw.TryAdd(entry.Id, entry);
            }
        }

        var titles = library.ReadTitles(raw.Values.Select(e => e.Name).ToHashSet(), cancel);
        var size = 0;
        foreach (var (path, data) in files.ReadAll("ServerInfo", "", MaxPage))
        {
            cancel.ThrowIfCancellationRequested();
            var source = Encoding.UTF8.GetString(data);
            if ((size += source.Length) > MaxSources)
                break;
            library._sources[path] = source;
        }

        library.Arrange(raw, titles);
        return library;
    }

    // How deep the parser is before an event. The stream, the document and the list of prototypes each count as one.
    private const int InList = 3;
    private const int InPrototype = 4;
    private const int InField = 5;

    // The parser needs more and more time the deeper it gets, and no prototype comes near this.
    private const int TooDeep = 60;

    /// <summary>
    /// Reads the entries as a flat stream of events. That needs no recursion and follows no references, so no file can make it run away.
    /// </summary>
    private static List<RawEntry> ReadEntries(string yaml, string path)
    {
        var found = new List<RawEntry>();
        try
        {
            var parser = new Parser(new StringReader(yaml));
            var depth = 0;
            var isGuide = false;
            RawEntry? entry = null;
            string? key = null;
            while (depth < TooDeep && parser.MoveNext())
            {
                var now = parser.Current!;
                switch (depth)
                {
                    case InList when now is MappingStart:
                        entry = new RawEntry();
                        isGuide = false;
                        key = null;
                        break;

                    case InPrototype when now is MappingEnd:
                        if (isGuide)
                            found.Add(entry!);
                        entry = null;
                        break;

                    case InPrototype when entry != null && key == null:
                        key = (now as Scalar)?.Value ?? "";
                        break;

                    case InPrototype when entry != null && now is Scalar value:
                        isGuide |= key == "type" && value.Value == "guideEntry";
                        Set(entry, key!, value.Value);
                        key = null;
                        break;

                    case InPrototype when now is AnchorAlias:
                        key = null;
                        break;

                    case InField when entry != null && now is Scalar item:
                        if (key == "children")
                            entry.Children.Add(item.Value);
                        else if (key == "keywords")
                            entry.Keywords.Add(item.Value);
                        break;

                    // The value of a field ends here, and the next key follows.
                    case InField when now is SequenceEnd or MappingEnd:
                        key = null;
                        break;
                }

                depth += now.NestingIncrease;
            }
        }
        catch (YamlException e)
        {
            Log.Debug("Guide entries in {Path} can't be read: {Reason}", path, e.Message);
        }

        return found;
    }

    private static void Set(RawEntry entry, string key, string value)
    {
        switch (key)
        {
            case "id":
                entry.Id = value;
                break;
            case "name":
                entry.Name = value;
                break;
            case "text":
                entry.Text = value.TrimStart('/');
                break;
            case "priority":
                int.TryParse(value, out entry.Priority);
                break;
            case "ruleEntry":
                bool.TryParse(value, out entry.IsRule);
                break;
            case "lore":
                bool.TryParse(value, out entry.IsLore);
                break;
        }
    }

    // The names are keys into the English texts. Only plain ones are needed, so this isn't a whole reader for that format.
    private Dictionary<string, string> ReadTitles(HashSet<string> keys, CancellationToken cancel)
    {
        var titles = new Dictionary<string, string>();
        foreach (var (_, data) in _files.ReadAll("Locale/en-US", ".ftl", MaxFile))
        {
            cancel.ThrowIfCancellationRequested();
            foreach (var line in Encoding.UTF8.GetString(data).Split('\n'))
            {
                var equals = line.IndexOf('=');
                if (equals > 0 && char.IsAsciiLetter(line[0]) && keys.Contains(line[..equals].TrimEnd()))
                    titles[line[..equals].TrimEnd()] = Placeables().Replace(line[(equals + 1)..], "").Trim();
            }
        }

        return titles;
    }

    private void Arrange(Dictionary<string, RawEntry> raw, Dictionary<string, string> titles)
    {
        var sections = new Dictionary<string, GuideSection>();
        foreach (var entry in raw.Values)
        {
            if (entry.IsRule)
                sections[entry.Id] = GuideSection.Rules;
        }

        // What is below a page of the lore is lore too.
        var waiting = new Queue<string>(raw.Values.Where(e => e.IsLore).Select(e => e.Id));
        while (waiting.TryDequeue(out var id))
        {
            if (raw.TryGetValue(id, out var entry) && sections.TryAdd(id, GuideSection.Lore))
                entry.Children.ForEach(waiting.Enqueue);
        }

        var isChild = raw.Values.SelectMany(e => e.Children.Where(c => c != e.Id)).ToHashSet();
        Entries = raw.Values.ToDictionary(e => e.Id, e => new GuideEntry(
            e.Id,
            Cut(titles.GetValueOrDefault(e.Name) is { Length: > 0 } title ? title : e.Name),
            e.Text,
            sections.GetValueOrDefault(e.Id, GuideSection.Guide),
            e.Children.Where(c => c != e.Id && raw.ContainsKey(c)).Distinct().ToList(),
            e.Keywords));

        Roots = Enum.GetValues<GuideSection>().ToDictionary(s => s, IReadOnlyList<GuideEntry> (s) => Entries.Values
            .Where(e => e.Section == s && !isChild.Contains(e.Id) && _sources.ContainsKey(e.Path))
            .OrderBy(e => raw[e.Id].Priority)
            .ThenBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList());
    }

    private static string Cut(string title) => title.Length > MaxTitle ? title[..MaxTitle] + "…" : title;

    // ---- Using it ----

    private IReadOnlyList<GameChange>? _changes;

    /// <summary>The newest changes of the game. Takes a moment the first time.</summary>
    public IReadOnlyList<GameChange> GetChanges(CancellationToken cancel = default) => _changes ??= GameChanges.Load(_files, cancel);

    public bool HasPage(GuideEntry entry) => _sources.ContainsKey(entry.Path);

    /// <summary>Not for the UI thread, see <see cref="GuidePageParser.Parse"/>.</summary>
    public GuidePage? GetPage(GuideEntry entry, CancellationToken cancel = default)
    {
        if (!_sources.TryGetValue(entry.Path, out var source))
            return null;

        // Most pages begin with their own title, which is above the page already.
        var page = GuidePageParser.Parse(source, cancel);
        return page.Blocks is [GuideHeading heading, ..] && heading.Text.Equals(entry.Title, StringComparison.CurrentCultureIgnoreCase)
            ? page with { Blocks = page.Blocks.Skip(1).ToList() }
            : page;
    }

    /// <summary>The entries that have every word in their title, their keywords or their text. Titles come first.</summary>
    public IReadOnlyList<GuideEntry> Find(string text, GuideSection section)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(MaxWords).ToList();
        if (words.Count == 0)
            return [];

        // Several entries can share a page.
        var inText = new Dictionary<string, bool>();
        return Entries.Values
            .Where(e => e.Section == section && _sources.ContainsKey(e.Path))
            .Select(e => (Entry: e, Rank: Rank(e)))
            .Where(e => e.Rank < 3)
            .OrderBy(e => e.Rank)
            .ThenBy(e => e.Entry.Title, StringComparer.CurrentCultureIgnoreCase)
            .Take(MaxFound)
            .Select(e => e.Entry)
            .ToList();

        bool IsInText(string path)
        {
            if (!inText.TryGetValue(path, out var isIn))
                inText[path] = isIn = words.All(w => _sources[path].Contains(w, StringComparison.OrdinalIgnoreCase));
            return isIn;
        }

        int Rank(GuideEntry entry)
        {
            if (words.All(w => entry.Title.Contains(w, StringComparison.CurrentCultureIgnoreCase)))
                return 0;

            return words.All(w => entry.Keywords.Any(k => k.Contains(w, StringComparison.CurrentCultureIgnoreCase))) ? 1
                : IsInText(entry.Path) ? 2
                : 3;
        }
    }

    /// <summary>The bytes of a picture. For a sprite also the size of one frame, because its file can hold several.</summary>
    public (byte[] Data, int? Width, int? Height)? ReadPicture(GuidePicture picture)
    {
        var path = picture.Path.TrimStart('/');
        if (!path.StartsWith("Textures/", StringComparison.Ordinal))
            return null;

        try
        {
            if (!path.TrimEnd('/').EndsWith(".rsi", StringComparison.OrdinalIgnoreCase))
                return path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) && _files.Read(path, MaxPicture) is { } file ? (file, null, null) : null;

            path = path.TrimEnd('/');
            if (picture.State == null || _files.Read($"{path}/{picture.State}.png", MaxPicture) is not { } sheet || _files.Read($"{path}/meta.json", MaxFile) is not { } meta)
                return null;

            using var json = System.Text.Json.JsonDocument.Parse(meta);
            var size = json.RootElement.GetProperty("size");
            return (sheet, size.GetProperty("x").GetInt32(), size.GetProperty("y").GetInt32());
        }
        catch (Exception e) when (e is InvalidDataException or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            Log.Debug("The picture {Path} can't be read: {Reason}", path, e.Message);
            return null;
        }
    }
}
