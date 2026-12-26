// SPDX-License-Identifier: AGPL-3.0-or-later
#nullable enable

using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Linguini.Syntax.Parser;
using NUnit.Framework;
using SS14.Launcher.Errors;

namespace SS14.Launcher.Tests;

[TestFixture]
[Parallelizable(ParallelScope.All)]
public class GantryStringsTests
{
    private static string[] Files([CallerFilePath] string thisFile = "")
    {
        var locale = Path.Combine(Path.GetDirectoryName(thisFile)!, "..", "SS14.Launcher", "Assets", "Locale");
        return Directory.GetDirectories(locale)
            .Select(dir => Path.Combine(dir, "gantry.ftl"))
            .Where(File.Exists)
            .ToArray();
    }

    [Test]
    public void StringsParseWithoutErrors()
    {
        Assert.That(Files(), Is.Not.Empty);

        foreach (var file in Files())
        {
            using var reader = new StreamReader(file);
            Assert.That(LinguiniParser.FromTextReader(reader, file).Parse().Errors, Is.Empty, file);
        }
    }

    [Test]
    public void TheRefusalNamesTheOfficialLauncher()
    {
        var english = File.ReadAllText(Files().Single(f => f.Contains("en-US")));

        Assert.That(english, Does.Contain(ErrorHints.GetKey(ErrorCodes.LupNotLupine) + " = "));
        Assert.That(english, Does.Contain("official Space Station 14 launcher"));
    }

    [Test]
    public void TheCrashTextLeadsToGantrysIssues()
    {
        foreach (var file in Files())
        {
            Assert.That(File.ReadAllText(file), Does.Contain("github.com/VanguardControl/Gantry/issues"), file);
        }
    }

    [Test]
    public void DownloadErrorNamesNoOfficialCommunity()
    {
        foreach (var file in Files())
        {
            var lines = File.ReadAllLines(file)
                .SkipWhile(l => !l.StartsWith("gantry-update-error =", StringComparison.Ordinal))
                .ToArray();
            var text = string.Join('\n', lines);

            Assert.That(text, Does.Contain("{ $err }"), file);
            Assert.That(text, Does.Not.Contain("Discord").IgnoreCase, file);
            Assert.That(text, Does.Not.Contain("Space Station 14").IgnoreCase, file);
        }
    }
}
