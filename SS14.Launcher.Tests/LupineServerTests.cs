// SPDX-License-Identifier: AGPL-3.0-or-later
#nullable enable

using System.Text.Json;
using NUnit.Framework;
using SS14.Launcher.Api;
using SS14.Launcher.Models;
using SS14.Launcher.Models.Lupine;
using SS14.Launcher.Models.ServerStatus;

namespace SS14.Launcher.Tests;

[TestFixture]
[Parallelizable(ParallelScope.All)]
public class LupineServerTests
{
    private static ServerInfo Info(string lupine, string engineVersion = "299.2.4")
    {
        var json = $$"""{ "build": { "engine_version": "{{engineVersion}}", "version": "1", "fork_id": "x" }{{lupine}} }""";
        return JsonSerializer.Deserialize<ServerInfo>(json, Helpers.JsonWebOptions)!;
    }

    [Test]
    public void ReadsAValidBlock()
    {
        var info = Info(""", "lupine": { "build": "lupine-299.2.4-1", "protocol": 2, "min_protocol": 1, "more": true }""");

        Assert.That(LupineServer.TryAttach(info), Is.True);
        Assert.That(info.BuildInformation!.Lupine, Is.EqualTo(new LupineServer("lupine-299.2.4-1", "299.2.4", 2, 1)));
    }

    [TestCase("", TestName = "No block")]
    [TestCase(""", "lupine": null""")]
    [TestCase(""", "lupine": true""")]
    [TestCase(""", "lupine": "lupine-299.2.4-1" """)]
    [TestCase(""", "lupine": {}""")]
    [TestCase(""", "lupine": { "build": "lupine-299.2.4-1" }""")]
    [TestCase(""", "lupine": { "build": 1, "protocol": 1, "min_protocol": 1 }""")]
    [TestCase(""", "lupine": { "build": "299.2.4", "protocol": 1, "min_protocol": 1 }""")]
    [TestCase(""", "lupine": { "build": "lupine-299.2.4", "protocol": 1, "min_protocol": 1 }""")]
    [TestCase(""", "lupine": { "build": "lupine-299.2.4-1/../../x", "protocol": 1, "min_protocol": 1 }""")]
    [TestCase(""", "lupine": { "build": "lupine-299.2.4-1\n", "protocol": 1, "min_protocol": 1 }""")]
    [TestCase(""", "lupine": { "build": "lupine-299.2.4-1", "protocol": "1", "min_protocol": 1 }""")]
    [TestCase(""", "lupine": { "build": "lupine-299.2.4-1", "protocol": 1, "min_protocol": 2 }""")]
    [TestCase(""", "lupine": { "build": "lupine-299.2.4-1", "protocol": 0, "min_protocol": 0 }""")]
    // Says it is built on another engine version than it tells official launchers.
    [TestCase(""", "lupine": { "build": "lupine-299.2.3-1", "protocol": 1, "min_protocol": 1 }""")]
    public void RefusesAnythingElse(string lupine)
    {
        var info = Info(lupine);

        Assert.That(LupineServer.TryAttach(info), Is.False);
        Assert.That(info.BuildInformation!.Lupine, Is.Null);
    }

    [TestCase(""", "lupine": { "build": "lupine-299.2.4-1", "protocol": 1, "min_protocol": 1 }""", ExpectedResult = true)]
    [TestCase(""", "lupine": 5""", ExpectedResult = false)]
    [TestCase("", ExpectedResult = false)]
    public bool TheStatusSaysWhetherAServerRunsLupine(string lupine)
    {
        var status = JsonSerializer.Deserialize<ServerApi.ServerStatus>($$"""{ "name": "x"{{lupine}} }""", Helpers.JsonWebOptions)!;
        var data = new ServerStatusData("ss14://server.test");

        ServerStatusCache.ApplyStatus(data, status);

        Assert.That(data.Status, Is.EqualTo(ServerStatusCode.Online));
        return data.RunsLupine;
    }

    [Test]
    public void AServerCannotSetTheResultItself()
    {
        var info = JsonSerializer.Deserialize<ServerInfo>(
            """{ "build": { "engine_version": "299.2.4", "Lupine": { "Build": "x" }, "lupine": { "Build": "x" } } }""",
            Helpers.JsonWebOptions)!;

        Assert.That(info.BuildInformation!.Lupine, Is.Null);
    }

    [Test]
    public void TheKeyFollowsTheOriginOfTheEngine()
    {
        Assert.That(LupineKey.PathFor("lupine-299.2.4-1"), Is.EqualTo(LauncherPaths.PathLupinePublicKey));
        Assert.That(LupineKey.PathFor("299.2.4"), Is.EqualTo(LauncherPaths.PathPublicKey));
        Assert.That(LauncherPaths.PathLupinePublicKey, Is.Not.EqualTo(LauncherPaths.PathPublicKey));
    }
}
