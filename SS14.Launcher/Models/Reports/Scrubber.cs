// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace SS14.Launcher.Models.Reports;

/// <summary>
/// Takes out of a text what points to the player: accounts, logins, addresses, and the user name in paths. The game writes its log without
/// a report in mind, so this rather removes too much.
/// </summary>
/// <param name="names">What the player and the PC are called. Each one is replaced wherever it stands as a word.</param>
/// <param name="secrets">Texts such as the token of a login, which are replaced anywhere.</param>
/// <param name="home">The player's folder.</param>
public sealed class Scrubber(IEnumerable<string> names, IEnumerable<string> secrets, string home)
{
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(1);

    private static readonly (Regex Pattern, string With)[] Rules =
    [
        // Somebody else's folder, or ours written in another way.
        (Make(@"([\\/](?:Users|home)[\\/]+)[^\\/\s""':*?<>|]+(?: [^\\/\s""':*?<>|]+)*(?=[\\/])"), "$1[user]"),
        (Make(@"([\\/](?:Users|home)[\\/]+)[^\\/\s""':*?<>|\[\]]+"), "$1[user]"),
        (Make(@"\b(Bearer|SS14Auth|Basic)\s+[^\s""',;]+"), "$1 [removed]"),
        (Make(@"\b([\w-]*(?:token|password|passwd|secret|authorization|cookie|api[_-]?key|hwid)[\w-]*)([""']?\s*[:=]\s*[""']?)[^\s""',;&]+"), "$1$2[removed]"),
        // Gantry wrote names like this until it stopped writing them at all. They can be of accounts that it no longer knows.
        (Make(@"(--username\s+(?:\[\d+\]\s+)?)\S+"), "$1[name]"),
        (Make(@"[^\s/\\""'=:]{1,64}/[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\b"), "[account]"),
        (Make(@"\b[\w.+-]+@[\w-]+(?:\.[\w-]+)+\b"), "[mail]"),
        (Make(@"\b[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\b"), "[id]"),
        // Four numbers with dots are also what a version looks like. One of those less doesn't hurt.
        (Make(@"(?<![\w.])(?:\d{1,3}\.){3}\d{1,3}(?![\w.]*\w)"), "[address]"),
        (Make(@"(?<![\w:.])(?=[0-9a-f:]*[0-9a-f])(?=[0-9a-f:]*::|(?:[0-9a-f]{1,4}:){7})[0-9a-f:]+(?:(?:\.\d{1,3}){3})?(?![\w:])"), "[address]"),
        // Tokens, keys and hashes. Names of code have capitals or dots in them, but no digits all over.
        (Make(@"(?<![\w+/=-])(?=[\w+/=-]*\d)[\w+/-]{32,}={0,2}(?![\w+/=-])"), "[removed]")
    ];

    // The names come last, because a mail address or a path can have one of them inside.
    private readonly (Regex Pattern, string With)[] _rules = [.. MakeOwn(secrets, home), .. Rules, .. MakeNames(names)];

    private static Regex Make(string pattern) => new(pattern, Options, Limit);

    private static (Regex, string)[] MakeOwn(IEnumerable<string> secrets, string home)
    {
        var rules = new List<(Regex, string)>();
        foreach (var secret in secrets.Where(s => s.Length >= 4).OrderByDescending(s => s.Length))
        {
            rules.Add((Make(Regex.Escape(secret)), "[removed]"));
        }

        // The slashes can be of both kinds, and doubled.
        if (home.Trim('/', '\\').Length > 0)
            rules.Add((Make(string.Join(@"[\\/]+", home.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries).Select(Regex.Escape))), "[home]"));

        return rules.ToArray();
    }

    // One or two letters would be found everywhere.
    private static IEnumerable<(Regex, string)> MakeNames(IEnumerable<string> names) => names.Select(n => n.Trim())
        .Where(n => n.Length >= 3)
        .Distinct()
        .OrderByDescending(n => n.Length)
        .Select(n => (Make($@"(?<!\w){Regex.Escape(n)}(?!\w)"), "[name]"));

    // The same places, to find the name and take it out everywhere else too.
    private static readonly Regex[] NamedAccounts =
    [
        Make(@"--username\s+(?:\[\d+\]\s+)?([^\s\[]+)"),
        Make(@"\b(?:for|login|account)\s+""?([^\s/\\""'=:]{1,64})/[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\b")
    ];

    /// <summary>One that also knows the accounts that are named in these lines.</summary>
    public Scrubber With(IEnumerable<string> lines)
    {
        var found = new HashSet<string>();
        foreach (var line in lines.Where(l => l.Length < 10_000))
        {
            foreach (var pattern in NamedAccounts)
            {
                foreach (Match match in pattern.Matches(line))
                {
                    if (found.Count < 50 && match.Groups[1].Value != ConfigConstants.FallbackUsername)
                        found.Add(match.Groups[1].Value);
                }
            }
        }

        return found.Count == 0 ? this : new Scrubber([.. names, .. found], secrets, home);
    }

    public string Clean(string text) => string.Join('\n', text.ReplaceLineEndings("\n").Split('\n').Select(CleanLine));

    private string CleanLine(string line)
    {
        try
        {
            foreach (var (pattern, with) in _rules)
            {
                line = pattern.Replace(line, with);
            }

            return line;
        }
        catch (RegexMatchTimeoutException)
        {
            // Then nobody has looked at all of it.
            return "[removed: this line took too long to check]";
        }
    }
}
