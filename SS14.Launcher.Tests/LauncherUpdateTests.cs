// SPDX-License-Identifier: AGPL-3.0-or-later
#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using SS14.Launcher.Errors;
using SS14.Launcher.Updates;

namespace SS14.Launcher.Tests;

/// <summary>
/// Updates of the launcher from the check to the next start, with a key that only exists while the test runs.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public class LauncherUpdateTests : IDisposable
{
    private const string InfoUrl = "https://updates.test/launcher.json";
    private const string RingsUrl = "https://updates.test/rings.json";
    private const string Running = "0.2.0";
    private const string New = "0.3.0";

    private static readonly LauncherPlatform Platform = new("test-x64", Path.Combine("bin_x64", "Gantry"));

    private readonly string _data = Directory.CreateTempSubdirectory("gantry-update-").FullName;
    private readonly TestSigner _signer = new();
    private readonly TestHttp _handler = new();
    private readonly HttpClient _http;
    private bool _gameRuns;

    private string Root => Path.Combine(_data, "versions");
    private string StoredInfo => Path.Combine(_data, "launcher_info.json");

    public LauncherUpdateTests()
    {
        _http = new HttpClient(_handler);
        File.WriteAllText(Path.Combine(_data, "starter"), "");
        Publish(7);
        SetRings($$"""{ "versions": { "{{New}}": "everyone" } }""");
    }

    public void Dispose()
    {
        _http.Dispose();
        _handler.Dispose();
        _signer.Dispose();
        if (!OperatingSystem.IsWindows() && Directory.Exists(Root))
            File.SetUnixFileMode(Root, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        Directory.Delete(_data, true);
    }

    // ---- Set up ----

    private static byte[] Zip(params (string Name, string Text, int Mode)[] files)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, text, mode) in files)
            {
                var entry = archive.CreateEntry(name);
                entry.ExternalAttributes = mode << 16;
                using var content = entry.Open();
                content.Write(Encoding.UTF8.GetBytes(text));
            }
        }

        return stream.ToArray();
    }

    private static byte[] Package(string version, params (string, string, int)[] more)
    {
        return Zip([("version", version + "\n", 0x81A4), ("bin_x64/Gantry", "program", 0x81ED), .. more]);
    }

    private static long UnpackedSize(byte[] zip)
    {
        using var archive = new ZipArchive(new MemoryStream(zip));
        return archive.Entries.Sum(e => e.Length);
    }

    private void Publish(
        long serial,
        string minimum = "0.1.0",
        string version = New,
        byte[]? package = null,
        int expiresInDays = 1,
        long? unpacked = null,
        TestSigner? signer = null,
        string purpose = LauncherInfo.Purpose)
    {
        package ??= Package(version);
        var url = $"https://updates.test/{version}.zip";
        _handler.Files[url] = package;

        var text = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["for"] = purpose,
            ["serial"] = serial,
            ["expires"] = DateTimeOffset.UtcNow.AddDays(expiresInDays),
            ["minimum"] = minimum,
            ["versions"] = new Dictionary<string, object>
            {
                [version] = new
                {
                    packages = new Dictionary<string, object>
                    {
                        [Platform.Name] = new
                        {
                            url,
                            size = package.Length,
                            unpacked = unpacked ?? UnpackedSize(package),
                            sha256 = Convert.ToHexString(SHA256.HashData(package))
                        }
                    }
                }
            }
        });

        _handler.Files[InfoUrl] = (signer ?? _signer).SignText(text);
    }

    private void SetRings(string text) => _handler.Files[RingsUrl] = Encoding.UTF8.GetBytes(text);

    private LauncherVersions Versions(string running = Running)
        => new(Root, running, Path.Combine(_data, "starter"), "0.1.0", null);

    private LauncherUpdater Updater(
        string running = Running,
        UpdateRing ring = UpdateRing.Everyone,
        long? freeSpace = null,
        HttpClient? http = null,
        bool withKey = true,
        TimeSpan? lockTimeout = null)
    {
        var versions = Versions(running);
        var installer = new PackageInstaller(versions, http ?? _http, Platform) { LockTimeout = lockTimeout ?? TimeSpan.FromMilliseconds(300) };
        if (freeSpace != null)
            installer.GetFreeSpace = _ => freeSpace;

        return new LauncherUpdater(
            versions,
            new LauncherInfoStore(http ?? _http, InfoUrl, RingsUrl, StoredInfo, withKey ? _signer.PublicKey : null),
            installer,
            Platform,
            () => ring,
            () => _gameRuns);
    }

    private string? NextStart() => new VersionFolder(Root).Choose("0.1.0", Platform.Program, out _);

    private async Task AssertInstallFails(LauncherUpdater updater, ErrorCode expected)
    {
        await updater.CheckAsync();
        Assert.That(updater.State, Is.EqualTo(UpdateState.Available));

        Assert.That(await updater.InstallAsync(), Is.False);
        Assert.That(updater.Failure, Is.EqualTo(expected));
        AssertNothingChanged();
    }

    private void AssertNothingChanged()
    {
        Assert.That(NextStart(), Is.Null);
        Assert.That(Directory.Exists(Root) ? Directory.GetFileSystemEntries(Root, ".*") : [], Is.Empty, "Something was left behind");
    }

    private async Task AssertCheckFails(ErrorCode expected)
    {
        var updater = Updater();
        await updater.CheckAsync();

        Assert.That(updater.Failure, Is.EqualTo(expected));
        Assert.That(updater.NewVersion, Is.Null);
        Assert.That(await updater.InstallAsync(), Is.False);
        AssertNothingChanged();
    }

    // ---- It works ----

    [Test]
    public async Task ANewVersionIsInstalledAndStartsNextTime()
    {
        var updater = Updater();
        await updater.CheckAsync();
        Assert.That(updater.NewVersion, Is.EqualTo(New));

        Assert.That(await updater.InstallAsync(), Is.True, updater.Failure?.ToString());
        Assert.That(updater.State, Is.EqualTo(UpdateState.Ready));
        Assert.That(NextStart(), Is.EqualTo(New));

        var program = Path.Combine(Root, New, Platform.Program);
        Assert.That(await File.ReadAllTextAsync(program), Is.EqualTo("program"));
        if (!OperatingSystem.IsWindows())
        {
            Assert.That(File.GetUnixFileMode(program).HasFlag(UnixFileMode.UserExecute), Is.True);
            Assert.That(File.GetUnixFileMode(Path.Combine(Root, New, "version")).HasFlag(UnixFileMode.UserExecute), Is.False);
        }

        Assert.That(Directory.GetFileSystemEntries(Root, ".*"), Is.Empty);
    }

    [Test]
    public async Task WithTheSameVersionThereIsNothingToDo()
    {
        var updater = Updater(New);
        await updater.CheckAsync();

        Assert.That(updater.State, Is.EqualTo(UpdateState.UpToDate));
    }

    [Test]
    public async Task WithoutAKeyEverythingIsOff()
    {
        Publish(7, minimum: "9.0.0");
        var updater = Updater(withKey: false);
        await updater.CheckAsync();

        Assert.That(updater.State, Is.EqualTo(UpdateState.Off));
        Assert.That(updater.IsBelowMinimum, Is.False);
        Assert.That(_handler.Requests.ToArray(), Is.Empty);
    }

    [Test]
    public void TheShippedKeyIsStillThePlaceholder()
    {
        // When this fails because a real key was added, check who made that key and where its private half is, then change the test.
        Assert.That(File.Exists(LauncherPaths.PathLauncherKey), Is.True);
        Assert.That(LauncherKey.Load(LauncherPaths.PathLauncherKey, LauncherPaths.PathLupinePublicKey), Is.Null);
    }

    [Test]
    public void TheClientKeyIsNotAcceptedAsLauncherKey()
    {
        var key = Path.Combine(_data, "key");
        var other = Path.Combine(_data, "other");
        using var second = new TestSigner();
        File.WriteAllBytes(key, _signer.PublicKey.Export(NSec.Cryptography.KeyBlobFormat.PkixPublicKeyText));
        File.WriteAllBytes(other, second.PublicKey.Export(NSec.Cryptography.KeyBlobFormat.PkixPublicKeyText));

        Assert.That(LauncherKey.Load(key, other), Is.Not.Null);
        Assert.That(LauncherKey.Load(key, key), Is.Null);
    }

    // ---- While a new version is published ----

    /// <summary>
    /// The signed file comes first and the rings second. Each of them is also missing for a moment while it is replaced.
    /// </summary>
    [Test]
    public async Task NoStateWhilePublishingOffersTheVersionToTheWrongPlayers([Values] bool isListNew, [Values] bool isListMissing, [Values] bool areRingsMissing)
    {
        // Version 0.2.0 is out for everyone, and 0.3.0 is on its way to staff.
        Publish(isListNew ? 8 : 7, version: isListNew ? New : Running);
        SetRings($$"""{ "versions": { "{{Running}}": "everyone" } }""");
        if (isListMissing)
            _handler.Files.Remove(InfoUrl, out _);
        if (areRingsMissing)
            _handler.Files.Remove(RingsUrl, out _);

        foreach (var ring in new[] { UpdateRing.Staff, UpdateRing.Volunteers, UpdateRing.Everyone })
        {
            var updater = Updater(ring: ring);
            await updater.CheckAsync();
            Assert.That(updater.NewVersion, Is.Null);
            Assert.That(updater.IsBelowMinimum, Is.False);
            Assert.That(await updater.InstallAsync(), Is.False);
        }

        AssertNothingChanged();
    }

    [Test]
    public async Task OnceBothFilesAreThereOnlyStaffGetTheVersion()
    {
        SetRings($$"""{ "versions": { "{{New}}": "staff", "{{Running}}": "everyone" } }""");

        var staff = Updater(ring: UpdateRing.Staff);
        await staff.CheckAsync();
        Assert.That(staff.NewVersion, Is.EqualTo(New));

        var player = Updater(ring: UpdateRing.Volunteers);
        await player.CheckAsync();
        Assert.That(player.NewVersion, Is.Null);
    }

    // ---- The signed file ----

    [Test]
    public async Task AFileWithAnotherKeyIsRefused()
    {
        using var client = new TestSigner();
        Publish(7, signer: client);

        await AssertCheckFails(ErrorCodes.UpgInfoSignature);
    }

    [Test]
    public async Task AClientListIsNoLauncherFile()
    {
        _handler.Files[InfoUrl] = _signer.Manifest(7);
        await AssertCheckFails(ErrorCodes.UpgInfoInvalid);

        Publish(7, purpose: "something else");
        await AssertCheckFails(ErrorCodes.UpgInfoInvalid);
    }

    [Test]
    public async Task ALowerSerialIsRefusedAlsoAfterARestart()
    {
        await Updater().CheckAsync();
        Publish(6);

        await AssertCheckFails(ErrorCodes.UpgInfoOld);
    }

    [Test]
    public async Task AnExpiredFileInstallsNothingButKeepsItsMinimum()
    {
        Publish(8, minimum: New, expiresInDays: -1);

        await AssertCheckFails(ErrorCodes.UpgInfoExpired);
        Assert.That(Updater().IsBelowMinimum, Is.True);
    }

    [Test]
    public async Task WithoutANetworkNothingHappens()
    {
        await Updater().CheckAsync();

        using var offline = new HttpClient(new NoNetwork());
        var updater = Updater(http: offline);
        await updater.CheckAsync();

        Assert.That(updater.Failure, Is.EqualTo(ErrorCodes.NetConnectFailed));
        Assert.That(await updater.InstallAsync(), Is.False);
        AssertNothingChanged();
    }

    [Test]
    public async Task AHugeFileIsNotReadToTheEnd()
    {
        _handler.Files[InfoUrl] = new byte[2 * 1024 * 1024];
        await AssertCheckFails(ErrorCodes.UpgInfoInvalid);
    }

    [TestCase("size", 0)]
    [TestCase("size", 9_000_000_000)]
    [TestCase("unpacked", -1)]
    [TestCase("unpacked", 9_000_000_000)]
    [TestCase("sha256", "short")]
    [TestCase("url", "http://updates.test/x.zip")]
    [TestCase("url", "file:///etc/passwd")]
    public void AbsurdPackagesAreRefusedEvenIfSigned(string field, object value)
    {
        var package = new Dictionary<string, object>
        {
            ["url"] = "https://updates.test/x.zip", ["size"] = 1, ["unpacked"] = 1, ["sha256"] = new string('0', 64)
        };

        Assert.DoesNotThrow(() => LauncherInfo.FromSignedText(Text()));
        package[field] = value;
        Assert.Throws<LauncherException>(() => LauncherInfo.FromSignedText(Text()));
        return;

        string Text() => JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["for"] = LauncherInfo.Purpose, ["serial"] = 1, ["expires"] = "2100-01-01T00:00:00Z", ["minimum"] = "0.1.0",
            ["versions"] = new Dictionary<string, object>
            {
                ["0.3.0"] = new { packages = new Dictionary<string, object> { ["win-x64"] = package } }
            }
        });
    }

    // ---- The unsigned rings ----

    [TestCase("everyone", UpdateRing.Everyone, true)]
    [TestCase("everyone", UpdateRing.Staff, true)]
    [TestCase("volunteers", UpdateRing.Everyone, false)]
    [TestCase("volunteers", UpdateRing.Volunteers, true)]
    [TestCase("volunteers", UpdateRing.Staff, true)]
    [TestCase("staff", UpdateRing.Volunteers, false)]
    [TestCase("staff", UpdateRing.Staff, true)]
    [TestCase("stopped", UpdateRing.Staff, false)]
    public async Task RingsDecideWhoGetsIt(string reach, UpdateRing player, bool gets)
    {
        SetRings($$"""{ "versions": { "{{New}}": "{{reach}}" } }""");
        var updater = Updater(ring: player);
        await updater.CheckAsync();

        Assert.That(updater.NewVersion, Is.EqualTo(gets ? New : null));
    }

    [TestCase("")]
    [TestCase("null")]
    [TestCase("[]")]
    [TestCase("{}")]
    [TestCase("""{ "versions": [] }""")]
    [TestCase("""{ "versions": { "0.3.0": 3 } }""")]
    [TestCase("""{ "versions": { "0.3.0": "all" } }""")]
    [TestCase("""{ "versions": { "0.3.0": "Everyone" } }""")]
    [TestCase("""{ "versions": { "0.3.0": "everyone", "../x": "everyone" } }""")]
    [TestCase("""{ "versions": { "0.3.0": "everyone", "0.3.0": "stopped" } }""")]
    [TestCase("""{ "versions": { "0.3.0": "everyone" }, "minimum": "0.0.1" }""")]
    [TestCase("""{ "versions": { "0.3.0": "everyone" }, "versions": {} }""")]
    [TestCase("""{ "versions": { "0.3.0": { "ring": "everyone" } } }""")]
    [TestCase("""{ "versions": { "0.3.0": "everyone" } } more""")]
    [TestCase("""{ /* comment */ "versions": { "0.3.0": "everyone" } }""")]
    public async Task AnythingUnusualInTheRingsInstallsNothing(string text)
    {
        SetRings(text);
        await AssertCheckFails(ErrorCodes.UpgRingsInvalid);
    }

    [Test]
    public async Task TooManyRingsInstallNothing()
    {
        SetRings("{ \"versions\": { " + string.Join(",", Enumerable.Range(0, 201).Select(i => $"\"0.{i}.0\": \"staff\"")) + " } }");
        await AssertCheckFails(ErrorCodes.UpgRingsInvalid);

        SetRings(new string(' ', UpdateRings.MaxSize) + $$"""{ "versions": { "{{New}}": "everyone" } }""");
        await AssertCheckFails(ErrorCodes.UpgInfoInvalid);
    }

    [Test]
    public async Task RingsCannotAddAVersion()
    {
        SetRings("""{ "versions": { "9.9.9": "everyone" } }""");
        var updater = Updater();
        await updater.CheckAsync();

        Assert.That(updater.State, Is.EqualTo(UpdateState.UpToDate));
    }

    /// <summary>
    /// The rings aren't signed, so whoever changes them must not get further than the signed file allows. This tries every combination.
    /// </summary>
    [Test]
    public void NoRingsOfferWhatTheSignedFileDoesNotAllow()
    {
        const string sha = "0000000000000000000000000000000000000000000000000000000000000000";
        var package = new { packages = new Dictionary<string, object> { ["win-x64"] = new { url = "https://x.test/", size = 1, unpacked = 1, sha256 = sha } } };
        var info = LauncherInfo.FromSignedText(JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["for"] = LauncherInfo.Purpose, ["serial"] = 1, ["expires"] = "2100-01-01T00:00:00Z", ["minimum"] = "0.4.0",
            ["versions"] = new Dictionary<string, object> { ["0.1.0"] = package, ["0.3.0"] = package, ["0.4.0"] = package, ["0.5.0"] = package }
        }));

        // 0.3.0 was stopped by the signed minimum, and 0.6.0 is in no signed file (any more).
        string[] versions = ["0.1.0", "0.3.0", "0.4.0", "0.5.0", "0.6.0"];
        string?[] reaches = [null, "stopped", "staff", "volunteers", "everyone"];
        for (var number = 0; number < Math.Pow(reaches.Length, versions.Length); number++)
        {
            var rest = number;
            var entries = new List<string>();
            foreach (var version in versions)
            {
                if (reaches[rest % reaches.Length] is { } reach)
                    entries.Add($"\"{version}\": \"{reach}\"");
                rest /= reaches.Length;
            }

            var text = $$"""{ "versions": { {{string.Join(", ", entries)}} } }""";
            var rings = UpdateRings.Parse(Encoding.UTF8.GetBytes(text))!;
            foreach (var player in new[] { UpdateRing.Staff, UpdateRing.Volunteers, UpdateRing.Everyone })
            {
                foreach (var running in versions)
                {
                    var offered = LauncherUpdater.Choose(info, rings, player, running, null);
                    if (offered == null)
                        continue;

                    var isFine = offered is "0.4.0" or "0.5.0" && string.CompareOrdinal(offered, running) > 0 && !rings.IsStopped(offered);
                    if (!isFine)
                        Assert.Fail($"{running} was offered {offered} by {text}");
                }
            }
        }
    }

    [Test]
    public async Task RingsCannotBringBackAVersionThatIsNoLongerSigned()
    {
        Publish(8, version: "0.4.0");
        SetRings($$"""{ "versions": { "{{New}}": "everyone", "0.4.0": "stopped" } }""");
        var updater = Updater();
        await updater.CheckAsync();
        Assert.That(updater.NewVersion, Is.Null);
        Assert.That(await updater.InstallAsync(), Is.False);
        AssertNothingChanged();
    }

    [Test]
    public async Task RingsCannotLeadToAnOlderVersion()
    {
        Publish(7, version: "0.1.5");
        SetRings("""{ "versions": { "0.1.5": "everyone", "0.2.0": "stopped" } }""");
        var updater = Updater();
        await updater.CheckAsync();

        Assert.That(updater.NewVersion, Is.Null);
        Assert.That(updater.IsStopped, Is.True);
    }

    [Test]
    public async Task BrokenRingsDoNotHideTheMinimum()
    {
        Publish(7, minimum: New);
        SetRings("nonsense");
        var updater = Updater();
        await updater.CheckAsync();

        Assert.That(updater.IsBelowMinimum, Is.True);
        Assert.That(updater.Failure, Is.EqualTo(ErrorCodes.UpgRingsInvalid));
    }

    // ---- The minimum version ----

    [Test]
    public async Task TheMinimumHoldsOfflineAndForEveryOldVersion()
    {
        Publish(7, minimum: New);
        await Updater().CheckAsync();
        _handler.Files.Clear();

        // Whether the player went back to it, the starter did, or it came with the starter.
        Assert.That(Updater().IsBelowMinimum, Is.True);
        Assert.That(Updater("0.1.0").IsBelowMinimum, Is.True);
        Assert.That(Updater(New).IsBelowMinimum, Is.False);
    }

    [Test]
    public async Task GoingBackBelowTheMinimumIsRefused()
    {
        Publish(7, minimum: New);
        var updater = Updater();
        await updater.CheckAsync();
        Assert.That(await updater.InstallAsync(), Is.True);

        Assert.That(Versions(New).GoBack(Updater(New).Minimum), Is.EqualTo(GoBackResult.BelowMinimum));
        Assert.That(NextStart(), Is.EqualTo(New));
    }

    [Test]
    public async Task AVersionSomebodyWentBackFromIsNotOfferedAgain()
    {
        var updater = Updater();
        await updater.CheckAsync();
        await updater.InstallAsync();
        Assert.That(Versions(New).GoBack(null), Is.EqualTo(GoBackResult.Done));

        var again = Updater("0.1.0");
        await again.CheckAsync();
        Assert.That(again.IsHeld, Is.True);

        Publish(8, version: "0.4.0");
        SetRings("""{ "versions": { "0.4.0": "everyone" } }""");
        await again.CheckAsync();
        Assert.That(again.NewVersion, Is.EqualTo("0.4.0"));
        Assert.That(again.IsHeld, Is.False);
    }

    [Test]
    public async Task APlayerCanStillAskForAVersionTheyWentBackFrom()
    {
        var updater = Updater();
        await updater.CheckAsync();
        await updater.InstallAsync();
        Assert.That(Versions(New).GoBack(null), Is.EqualTo(GoBackResult.Done));

        var again = Updater("0.1.0");
        await again.CheckAsync();
        Assert.That(await again.InstallAsync(), Is.True);
        Assert.That(NextStart(), Is.EqualTo(New));
        Assert.That(new VersionFolder(Root).ReadState().Held, Is.Null);
    }

    [Test]
    public async Task TheWayBackNeverLeadsToAStoppedOrTooOldVersion()
    {
        var updater = Updater("0.1.0");
        Publish(7, version: Running);
        SetRings($$"""{ "versions": { "{{Running}}": "everyone" } }""");
        await updater.CheckAsync();
        Assert.That(await updater.InstallAsync(), Is.True);

        Publish(8);
        SetRings($$"""{ "versions": { "{{New}}": "everyone", "{{Running}}": "everyone" } }""");
        updater = Updater();
        await updater.CheckAsync();
        Assert.That(await updater.InstallAsync(), Is.True);
        Assert.That(updater.CheckGoBack(), Is.EqualTo(GoBackResult.Busy), "The new version is not running yet");

        updater = Updater(New);
        Assert.That(updater.PreviousVersion, Is.EqualTo(Running));
        Assert.That(updater.CheckGoBack(), Is.EqualTo(GoBackResult.Done));

        SetRings($$"""{ "versions": { "{{New}}": "stopped", "{{Running}}": "stopped" } }""");
        await updater.CheckAsync();
        Assert.That(updater.IsStopped, Is.True);
        Assert.That(updater.GoBack(), Is.EqualTo(GoBackResult.Stopped));

        Publish(9, minimum: New);
        SetRings($$"""{ "versions": { "{{New}}": "everyone" } }""");
        await updater.CheckAsync();
        Assert.That(updater.GoBack(), Is.EqualTo(GoBackResult.BelowMinimum));
        Assert.That(NextStart(), Is.EqualTo(New));
    }

    [Test]
    public async Task BelowTheMinimumTheHeldVersionIsOfferedAgain()
    {
        // Installed when it was still a choice, and then the starter went back from it.
        var first = Updater();
        await first.CheckAsync();
        Assert.That(await first.InstallAsync(), Is.True);
        GoBackFromNew();

        var held = Updater();
        await held.CheckAsync();
        Assert.That(held.IsHeld, Is.True);

        // Now the minimum rises to exactly that version. The player can try it as often as they like.
        Publish(8, minimum: New);
        for (var i = 0; i < 3; i++)
        {
            var below = Updater();
            await below.CheckAsync();
            Assert.That(below.IsBelowMinimum, Is.True);
            Assert.That(below.NewVersion, Is.EqualTo(New));
            Assert.That(below.IsHeld, Is.False);
            Assert.That(below.CanInstallNow, Is.True);
            Assert.That(await below.InstallAsync(), Is.True);
            GoBackFromNew();
        }
    }

    [Test]
    public async Task ACheckNeverDownloadsAPackage([Values("0.1.0", New)] string minimum)
    {
        Publish(7, minimum: minimum);
        var updater = Updater();
        for (var i = 0; i < 3; i++)
        {
            await updater.CheckAsync();
        }

        Assert.That(updater.CanInstallNow, Is.True);
        Assert.That(_handler.Requests, Does.Not.Contain($"https://updates.test/{New}.zip"));
        AssertNothingChanged();
    }

    [Test]
    public void ANoteOfAnEarlierTestBuildIsIgnored()
    {
        Directory.CreateDirectory(Root);
        File.WriteAllText(Path.Combine(Root, "state"), "current=0.2.0\nautomatic=0.3.0\n");
        Assert.That(new VersionFolder(Root).ReadState(), Is.EqualTo(new VersionState("0.2.0", null, null)));
    }

    /// <summary>What the previous version does after the starter gave up on the new one.</summary>
    private void GoBackFromNew()
    {
        new LauncherVersions(Root, Running, Path.Combine(_data, "starter"), "0.1.0", New).ReportStarted();
        Assert.That(new VersionFolder(Root).ReadState().Held, Is.EqualTo(New));
        Assert.That(NextStart(), Is.Null);
    }

    // ---- The package ----

    [Test]
    public async Task ADamagedPackageIsRefused()
    {
        var url = $"https://updates.test/{New}.zip";
        _handler.Files[url] = _handler.Files[url].Select((b, i) => i == 40 ? (byte)(b ^ 1) : b).ToArray();

        await AssertInstallFails(Updater(), ErrorCodes.UpgPackageDamaged);
    }

    [TestCase(-1)]
    [TestCase(1)]
    public async Task APackageOfAnotherSizeIsRefused(int difference)
    {
        var url = $"https://updates.test/{New}.zip";
        var package = _handler.Files[url];
        Array.Resize(ref package, package.Length + difference);
        _handler.Files[url] = package;

        await AssertInstallFails(Updater(), ErrorCodes.UpgPackageDamaged);
    }

    [Test]
    public async Task AMissingPackageIsReported()
    {
        _handler.Files.Remove($"https://updates.test/{New}.zip", out _);

        await AssertInstallFails(Updater(), ErrorCodes.NetHttp);
    }

    [Test]
    public async Task WithoutSpaceNothingIsDownloaded()
    {
        await AssertInstallFails(Updater(freeSpace: 10), ErrorCodes.IoDiskFull);
        Assert.That(_handler.Requests, Does.Not.Contain($"https://updates.test/{New}.zip"));
    }

    [Test]
    public async Task AFolderWeCannotWriteToIsReported()
    {
        if (OperatingSystem.IsWindows())
            Assert.Ignore("Windows has no simple switch for this");

        Directory.CreateDirectory(Root);
        File.SetUnixFileMode(Root, UnixFileMode.UserRead | UnixFileMode.UserExecute);

        await AssertInstallFails(Updater(), ErrorCodes.IoAccessDenied);
    }

    [Test]
    public async Task AFileInPlaceOfTheFolderIsReported()
    {
        await File.WriteAllTextAsync(Root, "");
        var updater = Updater();
        await updater.CheckAsync();

        Assert.That(await updater.InstallAsync(), Is.False);
        Assert.That(updater.Failure, Is.Not.Null);
    }

    [Test]
    public async Task WhatAKilledUpdateLeftBehindIsRemoved()
    {
        Directory.CreateDirectory(Path.Combine(Root, ".new-0.3.0", "bin_x64"));
        await File.WriteAllTextAsync(Path.Combine(Root, ".new-0.3.0", "bin_x64", "Gantry"), "half");
        await File.WriteAllTextAsync(Path.Combine(Root, ".new-0.3.0.zip"), "half");
        Assert.That(NextStart(), Is.Null);

        Versions().Clean();
        Assert.That(Directory.GetFileSystemEntries(Root, ".*"), Is.Empty);

        var updater = Updater();
        await updater.CheckAsync();
        Assert.That(await updater.InstallAsync(), Is.True);
    }

    [Test]
    public async Task OnlyOneGantryInstalls()
    {
        using (Versions().TryLock())
        {
            await AssertInstallFails(Updater(), ErrorCodes.UpgBusy);
        }

        var updater = Updater();
        await updater.CheckAsync();
        Assert.That(await updater.InstallAsync(), Is.True);
    }

    [Test]
    public async Task TheUpdateWaitsForTheCleanUp()
    {
        var updater = Updater(lockTimeout: TimeSpan.FromSeconds(30));
        await updater.CheckAsync();

        Task<bool> install;
        using (Versions().TryLock())
        {
            install = updater.InstallAsync();
            await Task.Delay(500);
            Assert.That(install.IsCompleted, Is.False);
        }

        Assert.That(await install, Is.True);
    }

    [Test]
    public async Task NothingHappensDuringAGame()
    {
        _gameRuns = true;
        var updater = Updater();
        await updater.CheckAsync();
        Assert.That(_handler.Requests.ToArray(), Is.Empty);

        _gameRuns = false;
        await updater.CheckAsync();
        _gameRuns = true;
        Assert.That(await updater.InstallAsync(), Is.False);
        AssertNothingChanged();
    }

    [Test]
    public async Task StartingAGameStopsTheDownload()
    {
        using var slow = new SlowPackage(_handler.Files);
        using var http = new HttpClient(slow);
        var updater = Updater(http: http);
        await updater.CheckAsync();

        var install = updater.InstallAsync();
        await slow.Started.Task.WaitAsync(TimeSpan.FromSeconds(20));
        updater.PutOff();

        Assert.That(await install.WaitAsync(TimeSpan.FromSeconds(20)), Is.False);
        Assert.That(updater.State, Is.EqualTo(UpdateState.Available));
        Assert.That(updater.Failure, Is.Null);
        AssertNothingChanged();
    }

    // ---- Between the check and the press ----

    private bool HasDownloaded(string version) => _handler.Requests.Contains($"https://updates.test/{version}.zip");

    [Test]
    public async Task AVersionThatWasStoppedInTheMeantimeIsNotInstalled()
    {
        var updater = Updater();
        await updater.CheckAsync();
        SetRings($$"""{ "versions": { "{{New}}": "stopped" } }""");

        Assert.That(await updater.InstallAsync(), Is.False);
        Assert.That(updater.Failure, Is.EqualTo(ErrorCodes.UpgWithdrawn));
        Assert.That((updater.State, updater.NewVersion), Is.EqualTo((UpdateState.UpToDate, (string?)null)));
        Assert.That(HasDownloaded(New), Is.False);
        AssertNothingChanged();
    }

    [Test]
    public async Task AVersionThatFellBelowTheMinimumInTheMeantimeIsNotInstalled()
    {
        var updater = Updater();
        await updater.CheckAsync();
        Publish(8, minimum: "0.4.0");

        Assert.That(await updater.InstallAsync(), Is.False);
        Assert.That(updater.Failure, Is.EqualTo(ErrorCodes.UpgWithdrawn));
        Assert.That(HasDownloaded(New), Is.False);
        AssertNothingChanged();
    }

    [Test]
    public async Task InformationThatExpiredInTheMeantimeInstallsNothing()
    {
        var updater = Updater();
        await updater.CheckAsync();
        Publish(8, expiresInDays: -1);

        Assert.That(await updater.InstallAsync(), Is.False);
        Assert.That(updater.Failure, Is.EqualTo(ErrorCodes.UpgInfoExpired));
        Assert.That(HasDownloaded(New), Is.False);
        AssertNothingChanged();
    }

    [Test]
    public async Task AnotherVersionInTheMeantimeTakesAnotherPress()
    {
        const string newer = "0.4.0";
        var updater = Updater();
        await updater.CheckAsync();
        Publish(8, version: newer);
        SetRings($$"""{ "versions": { "{{New}}": "everyone", "{{newer}}": "everyone" } }""");

        Assert.That(await updater.InstallAsync(), Is.False);
        Assert.That((updater.State, updater.NewVersion, updater.HasChanged, updater.Failure), Is.EqualTo((UpdateState.Available, newer, true, (ErrorCode?)null)));
        Assert.That(HasDownloaded(New) || HasDownloaded(newer), Is.False);
        AssertNothingChanged();

        Assert.That(await updater.InstallAsync(), Is.True);
        Assert.That(updater.HasChanged, Is.False);
        Assert.That(NextStart(), Is.EqualTo(newer));
    }

    [Test]
    public async Task ANewPackageOfTheSameVersionIsTheOneThatIsInstalled()
    {
        var updater = Updater();
        await updater.CheckAsync();
        Publish(8, package: Package(New, ("more", "text", 0x81A4)));

        Assert.That(await updater.InstallAsync(), Is.True, updater.Failure?.ToString());
        Assert.That(File.Exists(Path.Combine(Root, New, "more")), Is.True);
    }

    // ---- Unpacking ----

    [TestCase("../evil")]
    [TestCase("bin_x64/../../evil")]
    [TestCase("/etc/evil")]
    [TestCase("C:/evil")]
    [TestCase("bin_x64\\..\\..\\evil")]
    [TestCase("a//b")]
    [TestCase("./a")]
    [TestCase("a/. ./b")]
    [TestCase("name.")]
    [TestCase("name ")]
    [TestCase("NUL")]
    [TestCase("bin/com1.txt")]
    [TestCase("a\nb")]
    [TestCase("stream:x")]
    public async Task PathsOutOfTheFolderAreRefused(string name)
    {
        Publish(7, package: Package(New, (name, "evil", 0x81A4)));

        await AssertInstallFails(Updater(), ErrorCodes.UpgPackageUnusable);
        Assert.That(Directory.GetFiles(_data, "evil*", SearchOption.AllDirectories), Is.Empty);
    }

    [TestCase(0xA1FF, TestName = "A symbolic link")]
    [TestCase(0x2180, TestName = "A device")]
    [TestCase(0x11A4, TestName = "A pipe")]
    [TestCase(0x41ED, TestName = "A folder that isn't named like one")]
    public async Task LinksAndSpecialFilesAreRefused(int mode)
    {
        Publish(7, package: Package(New, ("thing", "/etc/passwd", mode)));

        await AssertInstallFails(Updater(), ErrorCodes.UpgPackageUnusable);
    }

    [TestCase(-1)]
    [TestCase(1)]
    public async Task AnotherUnpackedSizeIsRefused(int difference)
    {
        var package = Package(New);
        Publish(7, package: package, unpacked: UnpackedSize(package) + difference);

        await AssertInstallFails(Updater(), ErrorCodes.UpgPackageUnusable);
    }

    [Test]
    public async Task AZipBombStopsAtTheSignedSize()
    {
        Publish(7, package: Package(New, ("zeros", new string('0', 50_000_000), 0x81A4)), unpacked: 1000);

        await AssertInstallFails(Updater(), ErrorCodes.UpgPackageUnusable);
    }

    [Test]
    public async Task TooManyFilesAreRefused()
    {
        Publish(7, package: Package(New, Enumerable.Range(0, 5001).Select(i => ($"f{i}", "", 0)).ToArray()));

        await AssertInstallFails(Updater(), ErrorCodes.UpgPackageUnusable);
    }

    [Test]
    public async Task APackageOfAnotherVersionOrPlatformIsRefused()
    {
        Publish(7, package: Package("0.9.0"));
        await AssertInstallFails(Updater(), ErrorCodes.UpgPackageUnusable);

        Publish(8, package: Zip(("version", New, 0), ("bin_arm64/Gantry", "", 0)));
        await AssertInstallFails(Updater(), ErrorCodes.UpgPackageUnusable);
    }

    [Test]
    public void AFileThatIsNoZipIsRefused()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("this is no zip"));

        Assert.Throws<InvalidDataException>(() => PackageUnpacker.Unpack(stream, Path.Combine(_data, "x"), 1));
    }

    private sealed class NoNetwork : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            throw new HttpRequestException("No network", new SocketException((int)SocketError.NetworkUnreachable));
        }
    }

    /// <summary>Sends the package without ever finishing it.</summary>
    private sealed class SlowPackage(IReadOnlyDictionary<string, byte[]> files) : HttpMessageHandler
    {
        public readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.ToString();
            HttpContent content = url.EndsWith(".zip", StringComparison.Ordinal)
                ? new StreamContent(new NeverEnding(Started))
                : new ByteArrayContent(files[url]);

            return Task.FromResult(new HttpResponseMessage { Content = content });
        }
    }

    private sealed class NeverEnding(TaskCompletionSource started) : Stream
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            started.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => 0; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
