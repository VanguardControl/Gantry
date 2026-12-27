// SPDX-License-Identifier: AGPL-3.0-or-later
#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Linguini.Syntax.Parser;
using NUnit.Framework;
using SS14.Launcher.Models.Checks;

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
            .Concat(ConnectionCheckStrings())
            .Concat(Enum.GetNames<Models.Devices.DeviceAction>().Select(a => $"gantry-devices-action-{a.ToLowerInvariant()}"))
            .Concat(new[] { "test", "gamepad", "lovense", "intiface" }.SelectMany(d => new[] { $"gantry-devices-device-{d}", $"gantry-devices-device-{d}-desc" }))
            .Concat(new[] { "gamepad-missing", "lovense-missing", "lovense-address", "intiface-missing", "intiface-address" }.Select(k => $"gantry-devices-device-{k}"))
            .Concat(Enum.GetNames<Models.Devices.StopKeyChoice>().Select(k => $"gantry-devices-key-{k.ToLowerInvariant()}"))
            .Concat(Models.Devices.DeviceEvents.All.Select(e => $"gantry-devices-event-{e.Replace('_', '-')}"))
            .Concat(Enum.GetNames<Models.Devices.DeviceAnswer>().Select(a => $"gantry-devices-note-{a.ToLowerInvariant()}"))
            .Concat(Enum.GetNames<Models.Reports.JoinOutcome>().Select(o => $"gantry-history-{o.ToLowerInvariant()}"))
            .Concat(Enum.GetNames<WebState>().Where(s => s != nameof(WebState.Good)).Select(s => $"gantry-home-offline-{s.ToLowerInvariant()}"))
            .Where(key => !known.Contains(key))
            .Distinct()
            .ToList();

        Assert.That(missing, Is.Empty);
    }

    /// <summary>The names of these are put together from the results.</summary>
    private static IEnumerable<string> ConnectionCheckStrings()
    {
        return Enum.GetNames<CheckVerdict>().SelectMany(v => new[] { v, $"{v}-tip" })
            .Concat(Enum.GetNames<WebState>().Select(s => $"web-{s}"))
            .Concat(Enum.GetNames<NameState>().Select(s => $"name-{s}"))
            .Concat(Enum.GetNames<PortState>().Select(s => $"port-{s}"))
            .Concat(Enum.GetNames<FilesState>().Select(s => $"files-{s}"))
            .Concat(Enum.GetNames<VpnEffect>().Select(e => $"compare-{e}"))
            .Concat(new[] { "home", "way", "server" }.Select(p => $"place-{p}"))
            .Concat(new[] { "connected", "wifi", "cable" }.SelectMany(n => new[] { $"network-{n}", $"network-{n}-vpn" }))
            .Concat(Enum.GetNames<ViewModels.RowState>().Select(s => $"state-{s}"))
            .Select(key => $"gantry-check-{key.ToLowerInvariant()}");
    }
}
