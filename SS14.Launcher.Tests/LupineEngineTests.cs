// SPDX-License-Identifier: AGPL-3.0-or-later
#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using Microsoft.Data.Sqlite;
using NUnit.Framework;
using SpaceWizards.Sodium;
using Splat;
using SS14.Launcher.Api;
using SS14.Launcher.Errors;
using SS14.Launcher.Models;
using SS14.Launcher.Models.ContentManagement;
using SS14.Launcher.Models.Data;
using SS14.Launcher.Models.EngineManager;
using SS14.Launcher.Models.Logins;
using SS14.Launcher.Models.Lupine;
using SS14.Launcher.Updates;
using SS14.Launcher.Utility;

namespace SS14.Launcher.Tests;

/// <summary>
/// Which client gets installed for a server, with every download answered by the test.
/// </summary>
[TestFixture]
[NonParallelizable]
public class LupineEngineTests
{
    private const string OwnManifest = "https://builds.test/manifest.json";
    private const string OwnZip = "https://builds.test/lupine.zip";
    private const string OfficialZip = "https://official.test/engine.zip";
    private const string Name = "lupine-299.2.4-1";

    private static readonly LupineServer Server = new(Name, "299.2.4", 1, 1);
    private static readonly byte[] OwnBytes = Encoding.UTF8.GetBytes("our engine");
    private static readonly string[] Rids = ["win-x64", "win-arm64", "linux-x64", "linux-arm64", "osx-x64", "osx-arm64"];

    private TestSigner _signer = default!;
    private TestHttp _handler = default!;
    private HttpClient _http = default!;
    private DataManager _cfg = default!;
    private EngineManagerDynamic _engines = default!;

    [SetUp]
    public void SetUp()
    {
        _signer = new TestSigner();
        _handler = new TestHttp();
        _http = new HttpClient(_handler);
        _cfg = new DataManager();
        _cfg.Load();

        var locator = Locator.CurrentMutable;
        locator.RegisterConstant(_http);
        locator.RegisterConstant(_cfg);

        _engines = new EngineManagerDynamic { LupineManifests = Store() };
        locator.RegisterConstant<IEngineManager>(_engines);

        File.Delete(LauncherPaths.PathLupineManifest);
        _engines.ClearAllEngines();

        _handler.Files[OfficialZip] = Encoding.UTF8.GetBytes("official engine");
        _handler.Files[OwnZip] = OwnBytes;
        SetUpstream(insecure: false);
        SetOwn(5, _signer.Sign(OwnBytes));
    }

    [TearDown]
    public void TearDown()
    {
        _cfg.Close();
        _http.Dispose();
        _handler.Dispose();
        _signer.Dispose();
    }

    private LupineManifestStore Store()
    {
        return new LupineManifestStore(_http, new UrlFallbackSet([OwnManifest]), LauncherPaths.PathLupineManifest, _signer.PublicKey);
    }

    private static Dictionary<string, object> Platforms(string url, string sig)
    {
        return Rids.ToDictionary(r => r, _ => (object)new { url, sha256 = "", sig });
    }

    private void SetUpstream(bool insecure)
    {
        var platforms = Platforms(OfficialZip, "00");
        var manifest = new Dictionary<string, object>
        {
            ["299.2.4"] = insecure ? new { insecure, redirect = "299.2.5", platforms } : new { platforms },
            ["299.2.5"] = new { platforms }
        };

        foreach (var url in ConfigConstants.RobustBuildsManifest.Urls)
        {
            _handler.Files[url] = JsonSerializer.SerializeToUtf8Bytes(manifest);
        }
    }

    private void SetOwn(
        long serial,
        string sig,
        bool insecure = false,
        string[]? fixes = null,
        TestSigner? signer = null,
        int expiresInDays = 1)
    {
        _handler.Files[OwnManifest] = (signer ?? _signer).Manifest(serial, DateTimeOffset.UtcNow.AddDays(expiresInDays), (Name, new
        {
            @base = "299.2.4", protocol = 1, insecure, fixes, platforms = Platforms(OwnZip, sig)
        }));
    }

    private async Task<ServerEngine> Install(LupineServer? server = null)
    {
        return await _engines.DownloadEngineForServer("299.2.4", server ?? Server);
    }

    private static readonly ServerEngine Own = new(Name, "299.2.4");
    private static readonly ServerEngine Official = new("299.2.4", "299.2.4");
    private static readonly ServerEngine OfficialFixed = new("299.2.5", "299.2.5");

    [Test]
    public async Task OurBuildIsInstalled()
    {
        Assert.That(await Install(), Is.EqualTo(Own));
        Assert.That(await File.ReadAllBytesAsync(_engines.GetEnginePath(Name)), Is.EqualTo(OwnBytes));
        Assert.That(_engines.GetEngineSignature(Name), Is.EqualTo(_signer.Sign(OwnBytes)));
        Assert.That(_handler.Requests, Does.Not.Contain(OfficialZip));
    }

    [Test]
    public async Task AnInstalledBuildStartsWhileOurServerIsDown()
    {
        await Install();
        _handler.Files.Remove(OwnManifest, out _);
        _handler.Files.Remove(OwnZip, out _);
        _engines.LupineManifests = Store();

        Assert.That(await Install(), Is.EqualTo(Own));
    }

    [Test]
    public async Task ADamagedInstalledBuildIsReplaced()
    {
        await Install();
        await File.WriteAllTextAsync(_engines.GetEnginePath(Name), "damaged");

        Assert.That(await Install(), Is.EqualTo(Own));
        Assert.That(await File.ReadAllBytesAsync(_engines.GetEnginePath(Name)), Is.EqualTo(OwnBytes));
    }

    [Test]
    public async Task WithoutOurManifestTheOfficialClientIsUsed()
    {
        _handler.Files.Remove(OwnManifest, out _);

        Assert.That(await Install(), Is.EqualTo(Official));
    }

    [Test]
    public async Task WithoutAKeyTheOfficialClientIsUsed()
    {
        _engines.LupineManifests = new LupineManifestStore(
            _http, new UrlFallbackSet([OwnManifest]), LauncherPaths.PathLupineManifest, null);

        Assert.That(await Install(), Is.EqualTo(Official));
        Assert.That(_handler.Requests, Does.Not.Contain(OwnZip));
    }

    [Test]
    public async Task ABuildTheServerMadeUpMeansTheOfficialClient()
    {
        Assert.That(await Install(Server with { Build = "lupine-299.2.4-999" }), Is.EqualTo(Official));
        Assert.That(_handler.Requests, Does.Not.Contain(OwnZip));
    }

    [Test]
    public async Task ABuildForAnotherEngineVersionIsNeverUsed()
    {
        var lying = new LupineServer("lupine-299.2.3-1", "299.2.3", 1, 1);

        Assert.That(await Install(lying), Is.EqualTo(Official));
    }

    [Test]
    public async Task AWithdrawnBuildMeansTheOfficialClient()
    {
        await Install();
        SetOwn(6, _signer.Sign(OwnBytes), insecure: true);
        _engines.LupineManifests = Store();

        Assert.That(await Install(), Is.EqualTo(Official));
    }

    [Test]
    public async Task AnOldManifestDoesNotBringAWithdrawnBuildBack()
    {
        SetOwn(6, _signer.Sign(OwnBytes), insecure: true);
        await Install();
        SetOwn(5, _signer.Sign(OwnBytes));
        _engines.LupineManifests = Store();

        Assert.That(await Install(), Is.EqualTo(Official));
    }

    [Test]
    public async Task AMissingSecurityFixMeansTheOfficialClient()
    {
        SetUpstream(insecure: true);

        Assert.That(await Install(), Is.EqualTo(OfficialFixed));
        Assert.That(_handler.Requests, Does.Not.Contain(OwnZip));
    }

    [Test]
    public async Task ABuildWithTheSecurityFixIsUsed()
    {
        SetUpstream(insecure: true);
        SetOwn(5, _signer.Sign(OwnBytes), fixes: ["299.2.5"]);

        Assert.That(await Install(), Is.EqualTo(Own));
    }

    [Test]
    public async Task AnExpiredManifestInstallsNothingNew()
    {
        SetOwn(5, _signer.Sign(OwnBytes), expiresInDays: -1);

        Assert.That(await Install(), Is.EqualTo(Official));
        Assert.That(_handler.Requests, Does.Not.Contain(OwnZip));
    }

    [Test]
    public async Task AnInstalledBuildStartsWithAnExpiredManifest()
    {
        await Install();
        SetOwn(6, _signer.Sign(OwnBytes), expiresInDays: -1);
        _engines.LupineManifests = Store();

        Assert.That(await Install(), Is.EqualTo(Own));

        // But not if upstream found a hole in it.
        SetUpstream(insecure: true);
        _engines = new EngineManagerDynamic { LupineManifests = Store() };
        Assert.That(await Install(), Is.EqualTo(OfficialFixed));
    }

    [Test]
    public async Task AManifestWithAWrongSignatureMeansTheOfficialClient()
    {
        using var other = new TestSigner();
        SetOwn(5, _signer.Sign(OwnBytes), signer: other);

        Assert.That(await Install(), Is.EqualTo(Official));
    }

    [Test]
    public async Task ABuildWithAWrongSignatureIsThrownAway()
    {
        using var other = new TestSigner();
        SetOwn(5, other.Sign(OwnBytes));

        Assert.That(await Install(), Is.EqualTo(Official));
        Assert.That(Directory.GetFiles(LauncherPaths.DirEngineInstallations, "lupine-*"), Is.Empty);
        Assert.Throws<ArgumentException>(() => _engines.GetEnginePath(Name));
    }

    [Test]
    public async Task ABuildWithoutAFileForThisPlatformMeansTheOfficialClient()
    {
        // The launcher knows FreeBSD, but the tests never run on it.
        var file = new { url = OwnZip, sha256 = "", sig = _signer.Sign(OwnBytes) };
        _handler.Files[OwnManifest] = _signer.Manifest(5, (Name, new
        {
            @base = "299.2.4", protocol = 1, platforms = new Dictionary<string, object> { ["freebsd-x64"] = file }
        }));

        Assert.That(await Install(), Is.EqualTo(Official));
        Assert.That(_handler.Requests, Does.Contain(OwnManifest));
        Assert.That(_handler.Requests, Does.Not.Contain(OwnZip));
    }

    [Test]
    public async Task ABrokenDownloadMeansTheOfficialClient()
    {
        _handler.Files.Remove(OwnZip, out _);

        Assert.That(await Install(), Is.EqualTo(Official));
    }

    [Test]
    public async Task WithoutAServerTheOfficialClientIsUsed()
    {
        Assert.That(await _engines.DownloadEngineForServer("299.2.4", null), Is.EqualTo(Official));
        Assert.That(_handler.Requests, Does.Not.Contain(OwnManifest));
    }

    [Test]
    public void CancellingIsNotAReasonForTheOfficialClient()
    {
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        Assert.That(
            async () => await _engines.DownloadEngineForServer("299.2.4", Server, cancel: cancel.Token),
            Throws.InstanceOf<OperationCanceledException>());
    }

    [Test]
    public async Task OurBuildIsKeptWhileItsBaseIsInUse()
    {
        await Install();

        await using var content = new SqliteConnection("Data Source=:memory:");
        content.Open();
        content.Execute("CREATE TABLE ContentEngineDependency (ModuleName TEXT, ModuleVersion TEXT)");
        content.Execute("INSERT INTO ContentEngineDependency VALUES ('Robust', '299.2.4')");

        await _engines.DoEngineCullMaybeAsync(content);
        Assert.That(File.Exists(_engines.GetEnginePath(Name)), Is.True);

        content.Execute("UPDATE ContentEngineDependency SET ModuleVersion = '299.2.5'");
        await _engines.DoEngineCullMaybeAsync(content);
        Assert.Throws<ArgumentException>(() => _engines.GetEnginePath(Name));
    }

    [Test]
    public async Task AnUpdateForALupineServerLaunchesOurBuild()
    {
        new ContentManager().Initialize();

        using var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
        {
            await using var entry = archive.CreateEntry("test.txt").Open();
            entry.Write("content"u8);
        }

        _handler.Files["https://content.test/client.zip"] = zip.ToArray();
        var build = new ServerBuildInformation
        {
            EngineVersion = "299.2.4", ForkId = "test", Version = "1",
            DownloadUrl = "https://content.test/client.zip", Hash = Convert.ToHexString(SHA256.HashData(zip.ToArray())),
            Lupine = Server
        };

        var updater = new Updater();
        var launch = await updater.RunUpdateForLaunchAsync(build);

        Assert.That(updater.UpdateException, Is.Null);
        Assert.That(launch!.ModuleInfo, Is.EqualTo(new[] { ("Robust", Name) }));
    }

    [Test]
    public async Task AServerWithoutLupineIsRefusedBeforeAnyDownload()
    {
        const string info = """
            {
                "auth": { "mode": "Disabled", "public_key": "" },
                "privacy_policy": { "link": "https://x.test", "identifier": "x", "version": "1" },
                "build": {
                    "engine_version": "299.2.4", "version": "1", "fork_id": "x",
                    "download_url": "https://content.test/client.zip", "hash": "00"
                }
            }
            """;
        _handler.Files["http://server.test:1212/info"] = Encoding.UTF8.GetBytes(info);

        var connector = await Connect("ss14://server.test");

        Assert.That(connector.Status, Is.EqualTo(Connector.ConnectionStatus.ConnectionFailed));
        Assert.That(connector.FailureCode, Is.EqualTo(ErrorCodes.LupNotLupine));
        Assert.That(_handler.Requests.ToArray(), Is.EqualTo(new[] { "http://server.test:1212/info" }));
    }

    [Test]
    public async Task ATooOldLauncherJoinsNoServer()
    {
        var path = Path.Combine(LauncherPaths.DirUserData, "too_old.json");
        await File.WriteAllBytesAsync(path, _signer.SignText(
            """{ "for": "gantry-launcher", "serial": 1, "expires": "2020-01-01T00:00:00Z", "minimum": "0.2.0", "versions": {} }"""));

        Locator.CurrentMutable.RegisterConstant(new LauncherUpdater(
            new LauncherVersions(LauncherPaths.DirVersions, "0.1.0", null, null, null),
            new LauncherInfoStore(_http, "", "", path, _signer.PublicKey),
            null, null, () => UpdateRing.Everyone, () => false));
        try
        {
            var connector = await Connect("ss14://server.test");

            Assert.That(connector.FailureCode, Is.EqualTo(ErrorCodes.UpgTooOld));
            Assert.That(_handler.Requests.ToArray(), Is.Empty);
        }
        finally
        {
            Locator.CurrentMutable.UnregisterAll<LauncherUpdater>();
        }
    }

    [Test]
    public async Task FavoritesAreOnlyFetchedInTheBackgroundIfThePlayerSwitchedItOn()
    {
        Assert.That(CVars.PrefetchFavoriteServers.DefaultValue, Is.False);
        Locator.CurrentMutable.RegisterConstant(new Updater());
        var favorite = new FavoriteServer(null, "ss14://favorite.test");
        _cfg.AddFavoriteServer(favorite);
        try
        {
            var prefetcher = new FavoritesPrefetcher();
            await prefetcher.PrefetchAllAsync();
            Assert.That(_handler.Requests.ToArray(), Is.Empty, "Not even the server is asked");

            _cfg.SetCVar(CVars.PrefetchFavoriteServers, true);
            await prefetcher.PrefetchAllAsync();
            Assert.That(_handler.Requests.ToArray(), Is.EqualTo(new[] { "http://favorite.test:1212/info" }));
        }
        finally
        {
            _cfg.SetCVar(CVars.PrefetchFavoriteServers, false);
            _cfg.RemoveFavoriteServer(favorite);
        }
    }

    // ---- Asking before a download ----

    private const string ContentZip = "https://content.test/client.zip";

    private ServerBuildInformation SetContent(string version)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var entry = archive.CreateEntry("version.txt").Open();
            entry.Write(Encoding.UTF8.GetBytes($"{version} {Guid.NewGuid()}"));
        }

        _handler.Files[ContentZip] = stream.ToArray();
        // Of several versions of one fork from the same second, any one can be thrown out.
        return new ServerBuildInformation
        {
            EngineVersion = "299.2.4", Version = version, ForkId = $"ask-{version}", DownloadUrl = ContentZip,
            Hash = Convert.ToHexString(SHA256.HashData(stream.ToArray())), Lupine = Server
        };
    }

    /// <summary>Updates for a join that no press started, and answers every question the same way.</summary>
    private async Task<List<DownloadItem>[]> Update(ServerBuildInformation build, bool answer)
    {
        new ContentManager().Initialize();
        var questions = new List<List<DownloadItem>>();
        var approval = new DownloadApproval((items, _) =>
        {
            Assert.That(Downloads(), Is.Empty.Or.Not.Contains(items[0].Name));
            questions.Add([.. items]);
            return Task.FromResult(answer);
        });

        try
        {
            var updater = new Updater();
            Assert.That(await updater.RunUpdateForLaunchAsync(build, approval: approval), Is.Not.Null, updater.UpdateException?.ToString());
        }
        catch (OperationCanceledException) when (!answer)
        {
        }

        return [.. questions];
    }

    private string[] Downloads() => _handler.Requests.Where(r => r is ContentZip or OwnZip or OfficialZip).ToArray();

    [Test]
    public async Task NothingIsDownloadedWithoutAYes()
    {
        var questions = await Update(SetContent("1"), answer: false);

        Assert.That(questions, Has.Length.EqualTo(1));
        Assert.That(questions[0], Is.EqualTo(new[]
        {
            new DownloadItem(DownloadKind.Game, "1", _handler.Files[ContentZip].Length),
            new DownloadItem(DownloadKind.Engine, Name, OwnBytes.Length)
        }));
        Assert.That(Downloads(), Is.Empty);
        Assert.That(_cfg.EngineInstallations.Count, Is.Zero);
    }

    [Test]
    public async Task AYesDownloadsAndTheNextJoinGoesStraightIn()
    {
        var build = SetContent("2");
        Assert.That(await Update(build, answer: true), Has.Length.EqualTo(1));
        Assert.That(Downloads(), Is.EqualTo(new[] { ContentZip, OwnZip }));

        Assert.That(await Update(build, answer: false), Is.Empty, "Nothing is missing, so there is nothing to ask");
        Assert.That(Downloads(), Has.Length.EqualTo(2));
    }

    [Test]
    public async Task OnlyWhatIsNewIsAskedFor()
    {
        await Update(SetContent("3"), answer: true);
        var questions = await Update(SetContent("4"), answer: false);

        Assert.That(questions.Single().Select(i => i.Kind), Is.EqualTo(new[] { DownloadKind.Game }));

        _engines.ClearAllEngines();
        questions = await Update(SetContent("3b"), answer: false);
        Assert.That(questions.Single().Select(i => i.Kind), Is.EqualTo(new[] { DownloadKind.Game, DownloadKind.Engine }));
    }

    [Test]
    public async Task AnotherEngineThanTheOneInTheQuestionIsAskedForAgain()
    {
        // Our own build can be found but not downloaded, so the official one would take its place.
        var build = SetContent("5");
        _handler.Files.Remove(OwnZip, out _);
        var questions = await Update(build, answer: true);

        Assert.That(questions, Has.Length.EqualTo(2));
        Assert.That(questions[0][1], Is.EqualTo(new DownloadItem(DownloadKind.Engine, Name)), "Nobody says its size");
        Assert.That(questions[1].Single().Name, Is.EqualTo("299.2.4"));
    }

    [Test]
    public async Task APressIsTheApproval()
    {
        new ContentManager().Initialize();
        Assert.That(await new Updater().RunUpdateForLaunchAsync(SetContent("6")), Is.Not.Null);
        Assert.That(_handler.Requests, Has.None.StartsWith("HEAD"));
        Assert.That(Downloads(), Is.EqualTo(new[] { ContentZip, OwnZip }));
    }

    [TestCase(2, 3, true)]
    [TestCase(9, 4, false)]
    public async Task ABrokenDownloadIsTriedAgain(int breaks, int tries, bool arrives)
    {
        new ContentManager().Initialize();
        var pauses = Updater.RetryPauses;
        Updater.RetryPauses = [TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero];
        try
        {
            var build = SetContent($"7-{breaks}");
            _handler.BreaksOff[ContentZip] = breaks;
            var updater = new Updater();
            var seen = new List<int>();
            updater.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(Updater.Retry))
                    seen.Add(updater.Retry);
            };

            Assert.That(await updater.RunUpdateForLaunchAsync(build), arrives ? Is.Not.Null : Is.Null);
            Assert.That(_handler.Requests.Count(r => r == ContentZip), Is.EqualTo(tries));
            Assert.That(seen, Is.EqualTo(Enumerable.Range(1, tries - 1).Append(0)));
            if (!arrives)
                Assert.That(updater.UpdateErrorCode, Is.EqualTo(ErrorCodes.NetDownloadInterrupted));
        }
        finally
        {
            Updater.RetryPauses = pauses;
        }
    }

    /// <summary>A server that hands out its files one by one, and stops after the first.</summary>
    private sealed class OneFileServer(byte[] manifest, byte[] first) : HttpMessageHandler
    {
        public readonly TaskCompletionSource SentFirst = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly List<int> FilesAsked = [];

        private sealed class OneFile(byte[] data, TaskCompletionSource sent) : MemoryStream(data)
        {
            public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            {
                if (await base.ReadAsync(buffer, cancellationToken) is > 0 and var read)
                    return read;

                sent.TrySetResult();
                await Task.Delay(Timeout.Infinite, cancellationToken);
                return 0;
            }
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Get)
                return new HttpResponseMessage { Content = new ByteArrayContent(manifest) };

            if (request.Method == HttpMethod.Options)
            {
                return new HttpResponseMessage
                {
                    Headers = { { "X-Robust-Download-Min-Protocol", "1" }, { "X-Robust-Download-Max-Protocol", "1" } }
                };
            }

            FilesAsked.Add((await request.Content!.ReadAsByteArrayAsync(cancellationToken)).Length / 4);
            byte[] answer = [0, 0, 0, 0, .. BitConverter.GetBytes(first.Length), .. first];
            return new HttpResponseMessage { Content = new StreamContent(new OneFile(answer, SentFirst)) };
        }
    }

    [Test]
    public async Task ClosingGantryKeepsWhatHasArrived()
    {
        new ContentManager().Initialize();
        var files = new[] { "first", "second", "third" }.Select(name => Encoding.UTF8.GetBytes($"{name} {Guid.NewGuid()}")).ToArray();
        var manifest = Encoding.UTF8.GetBytes("Robust Content Manifest 1\n" + string.Concat(files.Select((f, i) => $"{Convert.ToHexString(Hash(f))} file{i}\n")));
        var build = new ServerBuildInformation
        {
            EngineVersion = "299.2.4", Version = "closing", ForkId = "closing", ManifestUrl = "https://files.test/manifest", ManifestHash = Convert.ToHexString(Hash(manifest)),
            ManifestDownloadUrl = "https://files.test/download", Lupine = Server
        };

        foreach (var expected in new[] { 3, 2 })
        {
            using var server = new OneFileServer(manifest, files[3 - expected]);
            using var http = new HttpClient(server);
            Locator.CurrentMutable.RegisterConstant(http);
            try
            {
                var updater = new Updater();
                var update = updater.RunUpdateForLaunchAsync(build);
                await Task.WhenAny(server.SentFirst.Task, update).WaitAsync(TimeSpan.FromSeconds(20));
                Assert.That(updater.UpdateException, Is.Null);

                Assert.That(updater.StopForClosing(TimeSpan.FromSeconds(10)), Is.True);
                Assert.That(server.FilesAsked, Is.EqualTo(new[] { expected }), "The second time only the rest");

                // Nothing begins after that.
                await Assert.CatchAsync<OperationCanceledException>(() => update);
                await Assert.CatchAsync<OperationCanceledException>(() => updater.RunUpdateForLaunchAsync(build));
            }
            finally
            {
                Locator.CurrentMutable.RegisterConstant(_http);
            }
        }

        static byte[] Hash(byte[] data)
        {
            var hash = new byte[32];
            CryptoGenericHashBlake2B.Hash(hash, data, ReadOnlySpan<byte>.Empty);
            return hash;
        }
    }

    [Test]
    public async Task AWrongFileIsNotTriedAgain()
    {
        new ContentManager().Initialize();
        var build = SetContent("8");
        _handler.Files[ContentZip][^30] ^= 1;
        Assert.That(await new Updater().RunUpdateForLaunchAsync(build), Is.Null);
        Assert.That(_handler.Requests.Count(r => r == ContentZip), Is.EqualTo(1));
    }

    private async Task<Connector> Connect(string address)
    {
        var locator = Locator.CurrentMutable;
        locator.RegisterConstant(new LoginManager(_cfg, new AuthApi(_http)));
        locator.RegisterConstant(new Updater());

        var connector = new Connector();
        var done = new TaskCompletionSource();
        connector.PropertyChanged += (_, _) =>
        {
            if (connector.Status is not (Connector.ConnectionStatus.None or Connector.ConnectionStatus.Connecting))
                done.TrySetResult();
        };

        connector.Connect(address);
        await done.Task.WaitAsync(TimeSpan.FromSeconds(30));
        return connector;
    }
}
