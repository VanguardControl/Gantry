// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace SS14.Launcher.Models.Guides;

/// <summary>Reads one line of a guide page into pieces of text and links.</summary>
internal static partial class GuideTextParser
{
    [GeneratedRegex(@"\G\[([^\[\]""\\=/][^\[\]""\\=]*)\]\(([\w.\-#:]+)\)")]
    private static partial Regex Link();

    [GeneratedRegex(@"\G!\[([^\[\]""\\]*)\]\((/[^\s()""\\\[\]<>]+)\)")]
    private static partial Regex Picture();

    // A tag of the game's rich text, such as [color=red], [/bold] or [keybind="Use"/].
    // Nothing that was read is ever given back, or a long run of spaces would be read again and again.
    [GeneratedRegex(@"\G\[(?>\s*)(/?)(?>\s*)([A-Za-z][A-Za-z0-9]*)((?>(?:(?>\s*)=(?>\s*)(?:""(?>(?:\\.|[^""\\])*)""|[#\w+-]+)|(?>\s+)[A-Za-z]\w*)*))(?>\s*)(/?)(?>\s*)\]")]
    private static partial Regex Tag();

    [GeneratedRegex(@"=\s*(?:""((?:\\.|[^""\\])*)""|([#\w+-]+))")]
    private static partial Regex Value();

    [GeneratedRegex(@"\slink\s*=\s*""([\w.\-#:]+)""")]
    private static partial Regex LinkTarget();

    [GeneratedRegex(@"\Ghttps?://[^\s\[\]<>""\\]{1,2000}", RegexOptions.IgnoreCase)]
    private static partial Regex Website();

    [GeneratedRegex("(?<=[a-z0-9])(?=[A-Z])")]
    private static partial Regex WordStart();

    // Tags that only change how text looks. The colors are left out: some can't be read on our background.
    private static readonly HashSet<string> Looks = ["color", "font", "head", "bullet", "mono", "bold", "italic", "bolditalic"];

    private sealed class Token
    {
        public string Text = "";
        public int Stars;
        public bool CanOpen, CanClose, IsPlain;
        public int Bold, Italic, Mono;
        public GuideLink? Link;
    }

    public static List<GuideText> Parse(string line, ref bool hasMissing)
    {
        var tokens = ReadTokens(line, ref hasMissing);
        PairStars(tokens);

        var result = new List<GuideText>();
        int bold = 0, italic = 0, mono = 0;
        foreach (var token in tokens)
        {
            bold = Math.Max(0, bold + token.Bold);
            italic = Math.Max(0, italic + token.Italic);
            mono = Math.Max(0, mono + token.Mono);
            if (token.Text.Length == 0)
                continue;

            var next = new GuideText(token.Text, bold > 0, italic > 0, mono > 0 || token.IsPlain, token.Link);
            if (result.Count > 0 && next.Link == null && result[^1] with { Text = "" } == next with { Text = "" })
                result[^1] = next with { Text = result[^1].Text + next.Text };
            else
                result.Add(next);
        }

        return result;
    }

    private static List<Token> ReadTokens(string line, ref bool hasMissing)
    {
        var tokens = new List<Token>();
        var plain = new StringBuilder();
        for (var i = 0; i < line.Length;)
        {
            var c = line[i];
            if (c == '\\' && i + 1 < line.Length)
            {
                plain.Append(line[i + 1]);
                i += 2;
                continue;
            }

            if (c == '`' && line.IndexOf('`', i + 1) is var end && end > i + 1)
            {
                // The game shows an escaped bracket in there without its backslash.
                Add(new Token { Text = GuidePageParser.Unescape(line[(i + 1)..end]), IsPlain = true });
                i = end + 1;
                continue;
            }

            if (c == '*')
            {
                var count = line.AsSpan(i).IndexOfAnyExcept('*') is var n and >= 0 ? n : line.Length - i;
                Add(new Token
                {
                    Text = new string('*', count), Stars = count <= 3 ? count : 0,
                    CanOpen = i + count < line.Length && !char.IsWhiteSpace(line[i + count]),
                    CanClose = i > 0 && !char.IsWhiteSpace(line[i - 1])
                });
                i += count;
                continue;
            }

            // In the middle of a line there is no room for one.
            if (c == '!' && Picture().Match(line, i) is { Success: true } picture)
            {
                hasMissing = true;
                plain.Append(picture.Groups[1].Value);
                i += picture.Length;
                continue;
            }

            if (c == '[' && Link().Match(line, i) is { Success: true } link)
            {
                AddLink(link.Groups[1].Value, link.Groups[2].Value);
                i += link.Length;
                continue;
            }

            if (c == '[' && Tag().Match(line, i) is { Success: true } tag && ReadTag(tag, ref hasMissing))
            {
                i += tag.Length;
                continue;
            }

            if (c is 'h' or 'H' && Website().Match(line, i) is { Success: true } website)
            {
                var address = website.Value.TrimEnd('.', ',', ';', ':', '!', '?', ')', '*', '\'');
                if (Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http")
                {
                    Add(new Token { Text = address, Link = new GuideLink(GuideLinkKind.Website, uri.AbsoluteUri) });
                }
                else
                {
                    plain.Append(address);
                }

                i += address.Length;
                continue;
            }

            plain.Append(c);
            i++;
        }

        Flush();
        return tokens;

        void Flush()
        {
            if (plain.Length > 0)
                tokens.Add(new Token { Text = plain.ToString() });
            plain.Clear();
        }

        void Add(Token token)
        {
            Flush();
            tokens.Add(token);
        }

        void AddLink(string label, string target)
        {
            if (target.StartsWith("lore:", StringComparison.Ordinal))
                target = target[5..];

            // The part after # is a heading of that page.
            Add(new Token { Text = label, Link = new GuideLink(GuideLinkKind.Page, target.Split('#')[0]) });
        }

        bool ReadTag(Match tag, ref bool missing)
        {
            var isEnd = tag.Groups[1].Length > 0;
            var name = tag.Groups[2].Value.ToLowerInvariant();
            var value = Value().Match(tag.Groups[3].Value) is { Success: true } v
                ? GuidePageParser.Unescape(v.Groups[1].Success ? v.Groups[1].Value : v.Groups[2].Value) : "";

            switch (name)
            {
                case "textlink" or "lorelink" when !isEnd:
                    var target = LinkTarget().Match(tag.Value);
                    if (target.Success)
                        AddLink(value, target.Groups[1].Value);
                    else
                        plain.Append(value);
                    return true;

                // Gantry doesn't know the player's keys, so this says what the key does.
                case "keybind" when !isEnd:
                    Add(new Token { Text = WordStart().Replace(value, " "), IsPlain = true });
                    return true;

                case "protodata" when !isEnd:
                    missing = true;
                    plain.Append('…');
                    return true;
            }

            if (!Looks.Contains(name))
            {
                // With a value or an end it is a tag we don't know. Otherwise it is text that happens to be in brackets.
                if (!isEnd && value.Length == 0 && tag.Groups[4].Length == 0)
                    return false;

                missing |= !isEnd;
                return true;
            }

            var change = isEnd ? -1 : 1;
            Add(new Token
            {
                Bold = name is "bold" or "bolditalic" or "head" ? change : 0,
                Italic = name is "italic" or "bolditalic" ? change : 0,
                Mono = name == "mono" ? change : 0
            });
            return true;
        }
    }

    /// <summary>Each run of stars that can end something takes the nearest open one of the same length. What is left over stays stars.</summary>
    private static void PairStars(List<Token> tokens)
    {
        var open = new List<Token>();
        foreach (var token in tokens.Where(t => t.Stars > 0).ToList())
        {
            var start = token.CanClose ? open.FindLastIndex(t => t.Stars == token.Stars) : -1;
            if (start >= 0)
            {
                Turn(open[start], 1);
                Turn(token, -1);
                open.RemoveRange(start, open.Count - start);
            }
            else if (token.CanOpen)
            {
                open.Add(token);
            }
        }

        static void Turn(Token token, int change)
        {
            token.Text = "";
            token.Bold = token.Stars >= 2 ? change : 0;
            token.Italic = token.Stars != 2 ? change : 0;
        }
    }
}
