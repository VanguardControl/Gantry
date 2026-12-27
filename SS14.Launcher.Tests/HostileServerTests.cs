// SPDX-License-Identifier: AGPL-3.0-or-later
#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using SS14.Launcher.Api;
using SS14.Launcher.Models;
using SS14.Launcher.Models.ServerStatus;
using SS14.Launcher.Utility;
using SS14.Launcher.ViewModels;

namespace SS14.Launcher.Tests;

/// <summary>Answers of a server or a hub that are valid JSON and still not what they should be.</summary>
[TestFixture]
public sealed class HostileServerTests
{
    [TestCase("""{ "links": [null] }""", 0)]
    [TestCase("""{ "links": [null, { "name": "Wiki", "url": "https://x.test" }, { "name": "No address" }, { "url": "https://x.test" }, {}] }""", 1)]
    [TestCase("""{ "links": null }""", null)]
    [TestCase("{}", null)]
    public void OnlyWholeLinksAreLeft(string json, int? expected)
    {
        Assert.That(JsonSerializer.Deserialize<ServerInfo>(json, JsonSerializerOptions.Web)!.Links?.Length, Is.EqualTo(expected));
    }

    [TestCase("""{ "tags": [null, "rp:low", null] }""", "rp:low")]
    [TestCase("""{ "tags": null, "name": null }""", "")]
    [TestCase("""{ "round_start_time": "yesterday", "run_level": 77, "players": -5, "soft_max_players": -1 }""", "")]
    public void AStatusWithHolesIsStillAStatus(string json, string tags)
    {
        var data = new ServerStatusData("ss14s://x.test");
        ServerStatusCache.ApplyStatus(data, JsonSerializer.Deserialize<ServerApi.ServerStatus>(json, JsonSerializerOptions.Web)!);
        Assert.That(string.Join(',', data.Tags), Is.EqualTo(tags));
        Assert.That((data.PlayerCount, data.SoftMaxPlayerCount, data.RoundStartTime), Is.EqualTo((0, 0, (DateTime?)null)));
    }

    [Test]
    public async Task OneBrokenEntryOfAHubDoesNotHideTheOthers()
    {
        using var handler = new TestHttp
        {
            Files = { ["https://hub.test/api/servers"] = Encoding.UTF8.GetBytes(
                """[null, {}, { "address": "ss14s://a.test" }, { "statusData": {} }, { "address": "ss14s://b.test", "statusData": { "name": "B" } }]""") }
        };
        using var http = new HttpClient(handler);
        var servers = await new HubApi(http).GetServers(UrlFallbackSet.FromSingle(new Uri("https://hub.test/")), CancellationToken.None);
        Assert.That(servers.Select(s => s.Address), Is.EqualTo(new[] { "ss14s://b.test" }));
    }

    [TestCase("https://wolfgate.test/a%20b%3Fc?x=%22%2Fd#e%20f")]
    [TestCase("https://wolfgate.test/%E2%80%AEtxt.exe")]
    [TestCase("https://w\u043Elfgate.test/x")]
    public void WhatIsOpenedIsWhatWasShown(string address)
    {
        var opened = new List<string>();
        Helpers.StartProcess = info =>
        {
            opened.Add(info.FileName);
            return null;
        };
        try
        {
            var uri = new Uri(address);
            Helpers.OpenUri(uri);
            Helpers.SafeOpenServerUri(address);
            Assert.That(opened, Is.EqualTo(new[] { uri.AbsoluteUri, uri.AbsoluteUri }));
        }
        finally
        {
            Helpers.StartProcess = Process.Start;
        }
    }
}
