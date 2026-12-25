// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Linguini.Syntax.Parser;
using NUnit.Framework;

namespace SS14.Launcher.Tests;

[TestFixture]
[Parallelizable(ParallelScope.All)]
public class ScreenStringsTests
{
    private static string Launcher([CallerFilePath] string thisFile = "")
        => Path.Combine(Path.GetDirectoryName(thisFile)!, "..", "SS14.Launcher");

    /// <summary>A missing string shows its name in the launcher instead.</summary>
    [Test]
    public void EveryStringOfTheScreensExists()
    {
        var known = new HashSet<string>();
        foreach (var file in Directory.GetFiles(Path.Combine(Launcher(), "Assets", "Locale", "en-US"), "*.ftl"))
        {
            using var reader = new StreamReader(file);
            Assert.That(LinguiniParser.FromTextReader(reader, file).Parse().Errors, Is.Empty, file);
            known.UnionWith(Regex.Matches(File.ReadAllText(file), @"^([a-z][\w-]*) *=", RegexOptions.Multiline).Select(m => m.Groups[1].Value));
        }

        var missing = new[] { "Views", "Theme" }
            .SelectMany(dir => Directory.GetFiles(Path.Combine(Launcher(), dir), "*.*xaml", SearchOption.AllDirectories))
            .SelectMany(file => Regex.Matches(File.ReadAllText(file), @"\{loc:Loc '?([\w-]+)'?\}").Select(m => m.Groups[1].Value))
            .Concat(Models.Credit.All.SelectMany(c => new[] { $"gantry-credits-{c.Key}", $"gantry-credits-{c.Key}-by" }))
            .Where(key => !known.Contains(key))
            .Distinct()
            .ToList();

        Assert.That(missing, Is.Empty);
    }
}
