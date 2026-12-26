// SPDX-License-Identifier: AGPL-3.0-or-later
#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using NUnit.Framework;
using SS14.Launcher.Errors;
using SS14.Launcher.Models.Lupine;
using SS14.Launcher.Utility;

namespace SS14.Launcher.Tests;

[TestFixture]
[Parallelizable(ParallelScope.All)]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public class LupineManifestTests : IDisposable
{
    private const string Url = "https://builds.test/manifest.json";
    private const string Name = "lupine-299.2.4-1";

    private readonly TestSigner _signer = new();
    private readonly TestHttp _http = new();
    private readonly string _path = Path.GetTempFileName();

    public LupineManifestTests()
    {
        File.Delete(_path);
    }

    public void Dispose()
    {
        _signer.Dispose();
        _http.Dispose();
        File.Delete(_path);
    }

    private static LupineServer Server(int protocol = 1, int minProtocol = 1) => new(Name, "299.2.4", protocol, minProtocol);

    private static object Build(
        string baseVersion = "299.2.4",
        int protocol = 1,
        bool insecure = false,
        string? redirect = null,
        string[]? fixes = null)
    {
        return new
        {
            @base = baseVersion, protocol, insecure, redirect, fixes,
            platforms = new Dictionary<string, object> { ["win-x64"] = new { url = "https://builds.test/a.zip", sha256 = "", sig = "" } }
        };
    }

    private LupineManifest Parse(params (string, object)[] builds)
    {
        return LupineManifest.Parse(_signer.Manifest(1, builds), _signer.PublicKey);
    }

    private LupineManifestStore Store() => new(new HttpClient(_http), new UrlFallbackSet([Url]), _path, _signer.PublicKey);

    // ---- Signature ----

    [Test]
    public void AcceptsItsOwnSignature()
    {
        Assert.That(Parse((Name, Build())).Lists(Name), Is.True);
    }

    [Test]
    public void RefusesAnotherKey()
    {
        using var other = new TestSigner();
        var file = other.Manifest(1, (Name, Build()));

        var error = Assert.Throws<LauncherException>(() => LupineManifest.Parse(file, _signer.PublicKey));
        Assert.That(ErrorClassifier.Classify(error!), Is.EqualTo(ErrorCodes.LupManifestSignature));
    }

    [Test]
    public void RefusesAChangedManifest()
    {
        var file = Encoding.UTF8.GetString(_signer.Manifest(1, (Name, Build()))).Replace("299.2.4", "299.2.5");

        var error = Assert.Throws<LauncherException>(() => LupineManifest.Parse(Encoding.UTF8.GetBytes(file), _signer.PublicKey));
        Assert.That(ErrorClassifier.Classify(error!), Is.EqualTo(ErrorCodes.LupManifestSignature));
    }

    [TestCase("not json")]
    [TestCase("{}")]
    [TestCase("""{ "manifest": "{}", "sig": "zz" }""")]
    [TestCase("""{ "manifest": "{}" }""")]
    public void RefusesUnsignedFiles(string file)
    {
        Assert.Throws<LauncherException>(() => LupineManifest.Parse(Encoding.UTF8.GetBytes(file), _signer.PublicKey));
    }

    [TestCase("{}")]
    [TestCase("""{ "expires": "2100-01-01T00:00:00Z", "builds": {} }""")]
    [TestCase("""{ "serial": 1, "expires": "2100-01-01T00:00:00Z" }""")]
    [TestCase("""{ "serial": 1, "builds": {} }""")]
    [TestCase("""{ "serial": 1, "expires": "soon", "builds": {} }""")]
    [TestCase("nonsense")]
    public void RefusesIncompleteSignedText(string text)
    {
        var error = Assert.Throws<LauncherException>(() => LupineManifest.Parse(_signer.SignText(text), _signer.PublicKey));
        Assert.That(ErrorClassifier.Classify(error!), Is.EqualTo(ErrorCodes.LupManifestInvalid));
    }

    // ---- Choice of build ----

    [Test]
    public void FindsTheExactBuild()
    {
        Assert.That(Parse((Name, Build())).Find(Server())?.Name, Is.EqualTo(Name));
    }

    [Test]
    public void AMissingBuildIsNotFound()
    {
        Assert.That(Parse(("lupine-299.2.4-2", Build())).Find(Server()), Is.Null);
    }

    [Test]
    public void AWithdrawnBuildIsNotFound()
    {
        Assert.That(Parse((Name, Build(insecure: true))).Find(Server()), Is.Null);
    }

    [Test]
    public void AWithdrawnBuildLeadsToItsReplacement()
    {
        var manifest = Parse((Name, Build(insecure: true, redirect: "lupine-299.2.4-2")), ("lupine-299.2.4-2", Build()));

        Assert.That(manifest.Find(Server())?.Name, Is.EqualTo("lupine-299.2.4-2"));
    }

    [Test]
    public void AReplacementNeedsTheSameBaseAndProtocol()
    {
        Assert.That(
            Parse((Name, Build(redirect: "lupine-299.2.5-1")), ("lupine-299.2.5-1", Build("299.2.5"))).Find(Server()),
            Is.Null);
        Assert.That(
            Parse((Name, Build(redirect: "lupine-299.2.4-2")), ("lupine-299.2.4-2", Build(protocol: 2))).Find(Server(protocol: 2)),
            Is.Null);
    }

    [Test]
    public void RedirectsMayNotLoop()
    {
        var manifest = Parse(
            (Name, Build(redirect: "lupine-299.2.4-2")),
            ("lupine-299.2.4-2", Build(redirect: Name)));

        Assert.That(manifest.Find(Server()), Is.Null);
    }

    [TestCase(1, 1, 1, true)]
    [TestCase(1, 2, 1, true)]
    [TestCase(1, 2, 2, false)]
    [TestCase(2, 1, 1, false)]
    public void TheProtocolHasToFit(int build, int server, int serverMin, bool fits)
    {
        Assert.That(Parse((Name, Build(protocol: build))).Find(Server(server, serverMin)) != null, Is.EqualTo(fits));
    }

    [Test]
    public void ABuildListedWithAnotherBaseIsNotUsed()
    {
        Assert.That(Parse((Name, Build("299.2.3"))).Find(Server()), Is.Null);
    }

    // ---- Security fixes ----

    [Test]
    public void ABuildIsPatchedWhileUpstreamIsFine()
    {
        Assert.That(Parse((Name, Build())).Find(Server())!.IsPatched(new UpstreamVersion(false, null)), Is.True);
    }

    [Test]
    public void ABuildOlderThanTheFixIsNotPatched()
    {
        var upstream = new UpstreamVersion(true, "299.2.6");

        Assert.That(Parse((Name, Build())).Find(Server())!.IsPatched(upstream), Is.False);
        Assert.That(Parse((Name, Build(fixes: ["299.2.5"]))).Find(Server())!.IsPatched(upstream), Is.False);
        Assert.That(Parse((Name, Build(fixes: ["299.2.5", "299.2.6"]))).Find(Server())!.IsPatched(upstream), Is.True);
    }

    [Test]
    public void ABuildIsNotPatchedIfUpstreamHasNoFixOrDoesNotKnowIt()
    {
        var build = Parse((Name, Build(fixes: ["299.2.5"]))).Find(Server())!;

        Assert.That(build.IsPatched(new UpstreamVersion(true, null)), Is.False);
        Assert.That(build.IsPatched(null), Is.False);
    }

    // ---- Serial number and cache ----

    [Test]
    public async Task AnOlderSerialIsIgnored()
    {
        _http.Files[Url] = _signer.Manifest(5, (Name, Build(insecure: true)));
        Assert.That((await Store().GetAsync(Name))!.Serial, Is.EqualTo(5));

        // Correctly signed, but from before the build was withdrawn. A new store is like a restart of the launcher.
        _http.Files[Url] = _signer.Manifest(4, (Name, Build()));
        var manifest = await Store().GetAsync(Name);

        Assert.That(manifest!.Serial, Is.EqualTo(5));
        Assert.That(manifest.Find(Server()), Is.Null);
    }

    [Test]
    public async Task ANewerSerialReplacesTheOldOne()
    {
        _http.Files[Url] = _signer.Manifest(5, (Name, Build()));
        await Store().GetAsync(Name);

        _http.Files[Url] = _signer.Manifest(6, (Name, Build()));
        Assert.That((await Store().GetAsync(Name))!.Serial, Is.EqualTo(6));
    }

    [Test]
    public async Task TheStoredManifestIsUsedWhileOurServerIsDown()
    {
        _http.Files[Url] = _signer.Manifest(5, (Name, Build()));
        await Store().GetAsync(Name);

        _http.Files.Clear();
        Assert.That((await Store().GetAsync(Name))!.Serial, Is.EqualTo(5));
    }

    [Test]
    public async Task AChangedStoredManifestIsNotUsed()
    {
        using var other = new TestSigner();
        await File.WriteAllBytesAsync(_path, other.Manifest(9, (Name, Build())));

        Assert.That(await Store().GetAsync(Name), Is.Null);
    }

    [Test]
    public async Task AnUnlistedBuildFetchesTheManifestAgain()
    {
        var store = Store();
        _http.Files[Url] = _signer.Manifest(5, (Name, Build()));
        await store.GetAsync(Name);
        await store.GetAsync(Name);
        Assert.That(_http.Requests.Count, Is.EqualTo(1));

        await store.GetAsync("lupine-299.2.4-2");
        Assert.That(_http.Requests.Count, Is.EqualTo(2));
    }

    // ---- Key ----

    [Test]
    public async Task WithoutAKeyNothingIsAskedOrUsed()
    {
        _http.Files[Url] = _signer.Manifest(5, (Name, Build()));
        var store = new LupineManifestStore(new HttpClient(_http), new UrlFallbackSet([Url]), _path, null);

        Assert.That(await store.GetAsync(Name), Is.Null);
        Assert.That(_http.Requests.ToList(), Is.Empty);
    }

    [Test]
    public void TheShippedKeyIsStillThePlaceholder()
    {
        // When this fails because a real key was added, check who made that key and where its private half is, then change the test.
        Assert.That(File.Exists(LauncherPaths.PathLupinePublicKey), Is.True);
        Assert.That(LupineKey.Load(LauncherPaths.PathLupinePublicKey), Is.Null);
    }
}
