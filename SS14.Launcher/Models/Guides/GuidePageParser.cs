// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Threading;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace SS14.Launcher.Models.Guides;

/// <summary>
/// Reads a page of the game's guidebook, in Wolfgate's Markdown or in the older markup it is based on. Both come from a server, so this only
/// ever takes text, headings, lists, links and pictures out of them. Everything else is left out, and nothing in a page is ever run.
/// </summary>
public static partial class GuidePageParser
{
    // Far beyond any real page. Without them, a hostile one could keep us busy for minutes.
    private const int MaxBlocks = 2000;
    private const int MaxLine = 10_000;
    private const int MaxTag = 4000;
    private const int MaxParagraph = 20_000;

    /// <summary>In a whole page. After that a link is only text, and text has only one look.</summary>
    internal const int MaxLinks = 500;

    /// <summary>Pieces of text that look different, in a whole page.</summary>
    internal const int MaxPieces = 4000;

    private const char Mark = '\u0001';

    [GeneratedRegex("<!--.*?(-->|$)", RegexOptions.Singleline)]
    private static partial Regex Comments();

    [GeneratedRegex(@"(?<![A-Za-z])([A-Za-z]+)(?>\s*)=\s*""((?:\\.|[^""\\])*)""", RegexOptions.Singleline)]
    private static partial Regex Attributes();

    [GeneratedRegex(@"^\s*(#{1,6})\s*(\S.*)$")]
    private static partial Regex Heading();

    [GeneratedRegex(@"^\s*(-{1,2})\s+(?=\S)")]
    private static partial Regex ListItem();

    [GeneratedRegex(@"^\s*> ?\[!(TIP|WARNING|NOTE)\]\s*$")]
    private static partial Regex Callout();

    [GeneratedRegex(@"^\s*!\[([^\[\]""\\]*)\]\((/[^\s()""\\\[\]<>]+)\)\s*$")]
    private static partial Regex Picture();

    // Only holds what follows, without a page around it.
    private static readonly HashSet<string> Containers = ["Document", "Box", "ColorBox", "Table", "Collapsible", "Steps", "Callout"];

    /// <remarks>Not for the UI thread: a page that is made to be slow can take a moment.</remarks>
    public static GuidePage Parse(string source, CancellationToken cancel = default)
    {
        var text = new string(source.ReplaceLineEndings("\n").Where(c => c is '\n' or '\t' || !char.IsControl(c)).ToArray());
        var pictures = new List<GuidePicture>();
        var hasMissing = false;
        text = TakeTags(Comments().Replace(text, ""), pictures, ref hasMissing, cancel);

        var blocks = new List<GuideBlock>();
        var open = new List<GuideText>();
        var level = 0;
        string? kind = null;
        int links = 0, pieces = 0;

        foreach (var raw in text.Split('\n'))
        {
            cancel.ThrowIfCancellationRequested();
            if (blocks.Count >= MaxBlocks)
                break;

            var line = raw.Length > MaxLine ? raw[..MaxLine] : raw;
            if (Callout().Match(line) is { Success: true } callout)
            {
                Close();
                kind = callout.Groups[1].Value.ToLowerInvariant();
                continue;
            }

            if (kind != null)
            {
                if (line.TrimStart().StartsWith('>'))
                {
                    line = line.TrimStart()[1..];
                }
                else
                {
                    Close();
                    kind = null;
                }
            }

            if (string.IsNullOrWhiteSpace(line))
            {
                Close();
            }
            else if (line[0] == Mark && int.TryParse(line.AsSpan(1), out var picture) && picture < pictures.Count)
            {
                Close();
                blocks.Add(pictures[picture]);
            }
            else if (Picture().Match(line) is { Success: true } own)
            {
                Close();
                blocks.Add(new GuidePicture(own.Groups[2].Value, null, own.Groups[1].Value));
            }
            else if (Heading().Match(line) is { Success: true } heading)
            {
                Close();
                blocks.Add(new GuideHeading(Math.Min(heading.Groups[1].Length, 3), Unescape(heading.Groups[2].Value.TrimEnd())));
            }
            else
            {
                if (ListItem().Match(line) is { Success: true } item)
                {
                    Close();
                    level = item.Groups[1].Length;
                    line = line[item.Length..];
                }

                var texts = GuideTextParser.Parse(line.Trim(), ref hasMissing);
                if (open.Count > 0 && texts.Count > 0)
                    open.Add(new GuideText(" "));
                open.AddRange(texts);
            }
        }

        Close();
        return new GuidePage(blocks, hasMissing);

        void Close()
        {
            if (open.Any(t => t.Text.Trim().Length > 0))
                blocks.Add(new GuideParagraph(Limit(open, ref links, ref pieces), level, kind));
            open.Clear();
            level = 0;
        }
    }

    /// <summary>Joins what looks the same, and keeps a paragraph to a size that can be drawn.</summary>
    private static List<GuideText> Limit(List<GuideText> texts, ref int links, ref int pieces)
    {
        var result = new List<GuideText>();
        var text = new StringBuilder();
        GuideText? look = null;
        var length = 0;
        foreach (var piece in texts)
        {
            if (length >= MaxParagraph)
                break;

            var next = piece;
            if (next.Link != null && ++links > MaxLinks)
                next = next with { Link = null };
            if (pieces >= MaxPieces)
                next = new GuideText(next.Text);
            if (length + next.Text.Length > MaxParagraph)
                next = next with { Text = next.Text[..(MaxParagraph - length)] + "…" };

            length += next.Text.Length;
            if (look == null || next.Link != null || look != next with { Text = "" })
            {
                Flush(ref pieces);
                look = next with { Text = "" };
            }

            text.Append(next.Text);
        }

        Flush(ref pieces);
        return result;

        void Flush(ref int count)
        {
            if (look == null)
                return;

            result.Add(look with { Text = text.ToString() });
            text.Clear();
            count++;
        }
    }

    /// <summary>
    /// Takes the tags of the game's own controls out. Pictures and captions stay, and the text around them starts a new paragraph.
    /// </summary>
    private static string TakeTags(string text, List<GuidePicture> pictures, ref bool hasMissing, CancellationToken cancel)
    {
        var result = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length;)
        {
            var c = text[i];
            if (c == '\\' && i + 1 < text.Length)
            {
                result.Append(c).Append(text[i + 1]);
                i += 2;
                continue;
            }

            if (c != '<' || i + 1 >= text.Length || !(char.IsAsciiLetter(text[i + 1]) || text[i + 1] == '/') || FindEnd(text, i + 1) is not { } end)
            {
                result.Append(c);
                i++;
                continue;
            }

            cancel.ThrowIfCancellationRequested();
            var tag = text[(i + 1)..end];
            i = end + 1;
            result.Append("\n");
            if (tag[0] == '/')
                continue;

            var name = new string(tag.TakeWhile(char.IsAsciiLetterOrDigit).ToArray());
            if (Containers.Contains(name))
                continue;

            var values = new Dictionary<string, string>();
            foreach (Match match in Attributes().Matches(tag))
            {
                values[match.Groups[1].Value] = Unescape(match.Groups[2].Value);
            }

            var caption = values.GetValueOrDefault("Caption", "").Trim();
            if (name == "GuideImage" && values.GetValueOrDefault("Path") is { } path)
            {
                pictures.Add(new GuidePicture(path, values.GetValueOrDefault("State"), caption));
                result.Append(Mark).Append(pictures.Count - 1).Append('\n');
                continue;
            }

            hasMissing = true;
            if (caption.Length > 0)
                result.Append(Escape(caption)).Append("\n\n");
        }

        return result.ToString();
    }

    private static int? FindEnd(string text, int start)
    {
        var isQuoted = false;
        for (var i = start; i < Math.Min(text.Length, start + MaxTag); i++)
        {
            switch (text[i])
            {
                case '\\' when isQuoted:
                    i++;
                    break;
                case '"':
                    isQuoted = !isQuoted;
                    break;
                case '>' when !isQuoted:
                    return i;
            }
        }

        return null;
    }

    private static string Escape(string text)
        => string.Concat(text.Select(c => c is '\\' or '[' or ']' or '*' or '`' or '<' or '>' or '#' ? $"\\{c}" : c.ToString()));

    internal static string Unescape(string text)
    {
        var result = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\\' && i + 1 < text.Length)
                i++;
            result.Append(text[i]);
        }

        return result.ToString();
    }
}
