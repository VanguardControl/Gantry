// SPDX-License-Identifier: AGPL-3.0-or-later
#nullable enable

using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using SS14.Launcher.Models;

namespace SS14.Launcher.Tests;

/// <summary>
/// Gantry and the official launcher have to be able to run side by side.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
public class SeparateFromOfficialLauncherTests
{
    [Test]
    public void DataFolderIsNotTheOfficialOne()
    {
        // The official launcher uses "Space Station 14/launcher", the game "Space Station 14/data".
        var root = LauncherPaths.AppDataPath.Split(Path.DirectorySeparatorChar)[0];

        Assert.That(root, Is.EqualTo("Gantry"));
        Assert.That(LauncherPaths.DirUserData, Does.EndWith(LauncherPaths.AppDataPath));
        Assert.That(LauncherPaths.DirLocalData, Does.EndWith(LauncherPaths.AppDataPath));
    }

    [Test]
    public void PipeIsNotTheOfficialOne()
    {
        Assert.That(ConfigConstants.LauncherCommandsNamedPipeName, Is.Not.EqualTo("SS14.Launcher.CommandPipe"));
    }

    [Test]
    public void UserAgentIsNotTheOfficialOne()
    {
        Assert.That(LauncherVersion.Name, Is.Not.EqualTo("SS14.Launcher"));
    }

    [Test]
    public void VersionsOfGantryComeFromOurReleases()
    {
        const string downloads = "https://github.com/VanguardControl/Gantry/releases/download/";
        Assert.That(ConfigConstants.LauncherInfoUrl, Is.EqualTo(downloads + "launcher-info/launcher.json"));
        Assert.That(ConfigConstants.LauncherRingsUrl, Is.EqualTo(downloads + "launcher-info/rings.json"));
    }

    [Test]
    public void UpdateAddressesAreNotTheOfficialOnes()
    {
        var official = ConfigConstants.UrlLauncherInfo.Urls
            .Concat(ConfigConstants.UrlAssetsBase.Urls)
            .Append(ConfigConstants.DownloadUrl)
            .Where(IsOfficial)
            .ToList();

        Assert.That(official, Is.Empty);
    }

    [Test]
    public async Task LoadingLauncherInfoAsksNoOfficialAddress()
    {
        var handler = new RecordingHandler();
        using var http = new HttpClient(handler);
        var info = new LauncherInfoManager(http);

        info.Initialize();
        await info.LoadTask;

        Assert.That(handler.Requests.Where(IsOfficial).ToList(), Is.Empty);

        if (!ConfigConstants.DoVersionCheck)
        {
            Assert.That(handler.Requests.ToList(), Is.Empty);
            Assert.That(info.Model, Is.Null);
            Assert.That(info.FailureCode, Is.Null, "A check that is switched off must not look like a failed one");
        }
    }

    private static bool IsOfficial(string url)
    {
        var host = new Uri(url).Host;
        return host.Contains("spacestation14", StringComparison.OrdinalIgnoreCase)
               || host.EndsWith("ss14.io", StringComparison.OrdinalIgnoreCase);
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public readonly ConcurrentQueue<string> Requests = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Enqueue(request.RequestUri!.ToString());
            throw new HttpRequestException("There is no network in this test");
        }
    }
}
