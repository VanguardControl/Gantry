// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Threading;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Serilog;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace SS14.Launcher.Models.Guides;

/// <summary>One entry of the game's list of changes.</summary>
public sealed record GameChange(DateTimeOffset Time, string Author, IReadOnlyList<(string Kind, string Text)> Changes);

/// <summary>
/// The newest changes out of the game's own files. A game can have several lists, for example of the projects it is built on. This takes the one
/// that was written to last, and leaves out the ones for staff.
/// </summary>
public static class GameChanges
{
    private const int MaxFile = 8 * 1024 * 1024;
    private const int Newest = 60;

    /// <summary>In all entries together.</summary>
    internal const int MaxChanges = 500;

    private const int MaxText = 1000;
    private const int MaxName = 50;

    // How deep the parser is before an event: the stream, the document, the file, its entries, one of them, its changes, one of those.
    private const int InFile = 3;
    private const int InEntries = 4;
    private const int InEntry = 5;
    private const int InChanges = 6;
    private const int InChange = 7;
    private const int TooDeep = 20;

    public static IReadOnlyList<GameChange> Load(IGameFiles files, CancellationToken cancel = default)
    {
        IReadOnlyList<GameChange> best = [];
        foreach (var (path, data) in files.ReadAll("Changelog", ".yml", MaxFile))
        {
            // Only the lists themselves, not what is in folders below.
            if (path.Count(c => c == '/') > 1)
                continue;

            var changes = Read(Encoding.UTF8.GetString(data), path, cancel);
            if (changes.Count > 0 && (best.Count == 0 || changes[0].Time > best[0].Time))
                best = changes;
        }

        return best;
    }

    /// <summary>As a page for the guidebook, with a heading for each day.</summary>
    public static GuidePage ToPage(IReadOnlyList<GameChange> changes, Func<string, string> nameKind)
    {
        var blocks = new List<GuideBlock>();
        foreach (var day in changes.GroupBy(c => c.Time.ToLocalTime().Date))
        {
            blocks.Add(new GuideHeading(2, day.Key.ToString("D", CultureInfo.CurrentCulture)));
            foreach (var (kind, text) in day.SelectMany(c => c.Changes))
            {
                blocks.Add(new GuideParagraph([new GuideText($"{nameKind(kind)}: ", IsBold: true), new GuideText(text)], 1));
            }
        }

        return new GuidePage(blocks, false);
    }

    /// <summary>The newest first. Empty if it is for staff, or can't be read.</summary>
    internal static IReadOnlyList<GameChange> Read(string yaml, string path, CancellationToken cancel = default)
    {
        var found = new List<GameChange>();
        try
        {
            var parser = new Parser(new StringReader(yaml));
            var keys = new string?[TooDeep + 1];
            var changes = new List<(string, string)>();
            string author = "", kind = "", text = "";
            DateTimeOffset time = default;
            var depth = 0;
            while (depth < TooDeep && parser.MoveNext())
            {
                cancel.ThrowIfCancellationRequested();
                var now = parser.Current!;
                switch (depth)
                {
                    case InFile or InEntry or InChange when now is Scalar scalar:
                        if (keys[depth] is not { } key)
                        {
                            keys[depth] = scalar.Value;
                            break;
                        }

                        keys[depth] = null;
                        switch (depth, key)
                        {
                            case (InFile, "AdminOnly") when scalar.Value.Equals("true", StringComparison.OrdinalIgnoreCase):
                                return [];
                            case (InEntry, "author"):
                                author = Cut(scalar.Value, MaxName);
                                break;
                            case (InEntry, "time"):
                                DateTimeOffset.TryParse(scalar.Value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out time);
                                break;
                            case (InChange, "type"):
                                kind = Cut(scalar.Value, MaxName);
                                break;
                            case (InChange, "message"):
                                text = Cut(scalar.Value, MaxText).ReplaceLineEndings(" ").Trim();
                                break;
                        }

                        break;

                    case InEntries when now is MappingStart:
                        (author, time) = ("", default);
                        changes = [];
                        keys[InEntry] = null;
                        break;

                    case InEntry when now is MappingEnd && changes.Count > 0 && time != default:
                        found.Add(new GameChange(time, author, changes));
                        break;

                    case InChanges when now is MappingStart:
                        (kind, text) = ("", "");
                        keys[InChange] = null;
                        break;

                    case InChange when now is MappingEnd && text.Length > 0 && changes.Count < MaxChanges:
                        changes.Add((kind, text));
                        break;
                }

                depth += now.NestingIncrease;

                // The value of the field at this level just ended.
                if (now is SequenceEnd or MappingEnd or AnchorAlias)
                    keys[depth] = null;
            }
        }
        catch (YamlException e)
        {
            Log.Debug("The changes in {Path} can't be read: {Reason}", path, e.Message);
        }

        var left = MaxChanges;
        var newest = new List<GameChange>();
        foreach (var change in found.OrderByDescending(c => c.Time).Take(Newest))
        {
            if (left <= 0)
                break;

            newest.Add(change.Changes.Count <= left ? change : change with { Changes = change.Changes.Take(left).ToList() });
            left -= change.Changes.Count;
        }

        return newest;
    }

    private static string Cut(string text, int length) => text.Length > length ? text[..length] + "…" : text;
}
