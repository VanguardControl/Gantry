// SPDX-License-Identifier: AGPL-3.0-or-later
#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Gantry.ReleaseTool;
using NSec.Cryptography;
using NUnit.Framework;
using SS14.Launcher.Updates;

namespace SS14.Launcher.Tests;

/// <summary>
/// Signs versions of the launcher with a stand-in for GitHub and a key that only exists while the test runs.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public class LauncherSigningTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gantry-signing-").FullName;
    private readonly StringWriter _output = new();
    private readonly StringWriter _error = new();
    private readonly FakeGitHub _github = new();
    private readonly string _secret;
    private bool _isBuildServer;

    public LauncherSigningTests()
    {
        _secret = MakeKey("launcher");
        MakeKey("client");
        Draft("0.42.0");
    }

    public void Dispose()
    {
        _output.Dispose();
        _error.Dispose();
        Directory.Delete(_folder, true);
    }

    private string At(string name) => Path.Combine(_folder, name);

    private string MakeKey(string name)
    {
        var parameters = new KeyCreationParameters { ExportPolicy = KeyExportPolicies.AllowPlaintextArchiving };
        using var key = Key.Create(SignatureAlgorithm.Ed25519, parameters);
        var secret = Encoding.UTF8.GetString(key.Export(KeyBlobFormat.PkixPrivateKeyText));
        File.WriteAllText(At($"{name}.private"), secret);
        File.WriteAllBytes(At($"{name}.public"), key.PublicKey.Export(KeyBlobFormat.PkixPublicKeyText));
        return secret;
    }

    private byte[] Package(string version, string[] programs, string? key = null)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add("version", version);
            foreach (var program in programs)
            {
                Add(program, "program");
                Add($"{program.Split('/')[0]}/launcher_signing_key", key ?? File.ReadAllText(At("launcher.public")));
                Add($"{program.Split('/')[0]}/lupine_signing_key", File.ReadAllText(At("client.public")));
            }

            void Add(string name, string text)
            {
                using var entry = archive.CreateEntry(name).Open();
                entry.Write(Encoding.UTF8.GetBytes(text));
            }
        }

        return stream.ToArray();
    }

    private Dictionary<string, byte[]> Draft(string version, string? inside = null, string? key = null)
    {
        var files = new Dictionary<string, byte[]>
        {
            ["Gantry_Windows.zip"] = Package(inside ?? version, ["bin_x64/Gantry.exe"], key),
            ["Gantry_Linux.zip"] = Package(inside ?? version, ["bin_x64/Gantry", "bin_arm64/Gantry"], key),
            ["Gantry_macOS.zip"] = [1, 2, 3]
        };
        files["SHA256SUMS"] = Encoding.UTF8.GetBytes(
            string.Concat(files.Select(f => $"{Convert.ToHexString(SHA256.HashData(f.Value)).ToLowerInvariant()}  {f.Key}\n")));
        _github.Drafts[$"v{version}"] = files;
        return files;
    }

    private int Run(string command, string typed, params string[] options)
    {
        return Gantry.ReleaseTool.Program.Run(
            [command, "--public", At("launcher.public"), "--client-key", At("client.public"), .. options],
            _output,
            _error,
            name => name == "CI" && _isBuildServer ? "true" : null,
            new StringReader(typed),
            _github);
    }

    private int Sign(string version, params string[] options)
        => Run("sign-launcher", version, ["--release", $"v{version}", "--key", At("launcher.private"), .. options]);

    private int Renew(string typed, params string[] options) => Run("renew-launcher", typed, ["--key", At("launcher.private"), .. options]);

    /// <summary>What the publishing workflow does, including its check.</summary>
    private void Publish(string tag, string? openTo = null)
    {
        File.WriteAllBytes(At("new.json"), _github.Drafts[tag]["launcher.json"]);
        _github.Public[ConfigConstants.LauncherInfoUrl] = _github.Drafts[tag]["launcher.json"];
        if (openTo != null)
            SetRings($$"""{ "versions": { "{{tag[1..]}}": "{{openTo}}" } }""");
    }

    private void SetRings(string text) => _github.Public[ConfigConstants.LauncherRingsUrl] = Encoding.UTF8.GetBytes(text);

    private LauncherInfo Live()
        => LauncherInfo.Parse(_github.Public[ConfigConstants.LauncherInfoUrl], LauncherKey.Load(At("launcher.public"), At("client.public"))!);

    private void AssertStopped(int result, string message)
    {
        Assert.That(result, Is.EqualTo(1));
        Assert.That(_error.ToString(), Does.Contain(message));
        Assert.That(_error + _output.ToString(), Does.Not.Contain(_secret.Split('\n')[1].Trim()));
        Assert.That(_github.Drafts.Values.Any(d => d.ContainsKey("launcher.json") && !_github.Public.ContainsKey(ConfigConstants.LauncherInfoUrl)), Is.False);
    }

    [Test]
    public void SignsADraftAndTheNextOne()
    {
        Assert.That(Sign("0.42.0", "--first", "yes"), Is.Zero, _error.ToString());
        Publish("v0.42.0");
        Assert.That(Live().Versions["0.42.0"].Packages!.Keys, Is.EquivalentTo(new[] { "win-x64", "linux-x64", "linux-arm64" }));
        Assert.That(
            Live().Versions["0.42.0"].Packages!["win-x64"].Url,
            Is.EqualTo("https://github.com/VanguardControl/Gantry/releases/download/v0.42.0/Gantry_Windows.zip"));
        Assert.That(_output.ToString(), Does.Contain(Convert.ToHexString(SHA256.HashData(_github.Drafts["v0.42.0"]["Gantry_macOS.zip"]))));

        Draft("0.43.0");
        Assert.That(Sign("0.43.0"), Is.Zero, _error.ToString());
        Publish("v0.43.0");
        Assert.That(Live().Serial, Is.EqualTo(2));
        Assert.That(Live().Versions.Keys, Is.EquivalentTo(new[] { "0.42.0", "0.43.0" }));
        Assert.That(Live().Expires, Is.EqualTo(DateTimeOffset.UtcNow.AddDays(120)).Within(TimeSpan.FromMinutes(5)));
    }

    [Test]
    public void OnlyTheLastFewVersionsStayInTheList()
    {
        Sign("0.42.0", "--first", "yes");
        Publish("v0.42.0");
        for (var i = 43; i < 50; i++)
        {
            Draft($"0.{i}.0");
            Assert.That(Sign($"0.{i}.0"), Is.Zero, _error.ToString());
            Publish($"v0.{i}.0");
        }

        Assert.That(Live().Versions.Keys, Is.EquivalentTo(new[] { "0.45.0", "0.46.0", "0.47.0", "0.48.0", "0.49.0" }));
    }

    [Test]
    public void NothingIsSignedWithoutTheTypedVersion()
    {
        AssertStopped(Run("sign-launcher", "yes", "--release", "v0.42.0", "--first", "yes", "--key", At("launcher.private")), "Nothing was signed");
    }

    [Test]
    public void ABuildServerNeverSigns()
    {
        _isBuildServer = true;
        AssertStopped(Sign("0.42.0", "--first", "yes"), "never signed on a build server");
    }

    [Test]
    public void TheClientKeyIsRefused()
    {
        File.Copy(At("client.private"), At("launcher.private"), true);
        AssertStopped(Sign("0.42.0", "--first", "yes"), "doesn't belong to the public key");
    }

    [Test]
    public void AMissingStickIsNamed()
    {
        File.Delete(At("launcher.private"));
        AssertStopped(Sign("0.42.0", "--first", "yes"), "Is the stick plugged in");
    }

    [Test]
    public void AForgottenOrWrongFirstIsRefused()
    {
        AssertStopped(Sign("0.42.0"), "--first yes");

        Sign("0.42.0", "--first", "yes");
        Publish("v0.42.0");
        Draft("0.43.0");
        Assert.That(Sign("0.43.0", "--first", "yes"), Is.EqualTo(1));
    }

    [Test]
    public void APublishedOrSignedReleaseIsRefused()
    {
        _github.Published.Add("v0.42.0");
        AssertStopped(Sign("0.42.0", "--first", "yes"), "already published");

        Draft("0.43.0")["launcher.json"] = [];
        Assert.That(Sign("0.43.0", "--first", "yes"), Is.EqualTo(1));
        Assert.That(_error.ToString(), Does.Contain("already signed"));
    }

    [Test]
    public void AnExchangedPackageIsNoticed()
    {
        _github.Drafts["v0.42.0"]["Gantry_Linux.zip"] = Package("0.42.0", ["bin_x64/Gantry"]);
        AssertStopped(Sign("0.42.0", "--first", "yes"), "doesn't match SHA256SUMS");
    }

    [Test]
    public void APackageThatWasNotBuiltByUsIsRefused()
    {
        _github.OriginProblem = "no attestation";
        AssertStopped(Sign("0.42.0", "--first", "yes"), "no attestation");
    }

    [Test]
    public void AMovedTagOrACommitOutsideOfMasterIsRefused()
    {
        _github.BuiltFrom = new string('b', 40);
        AssertStopped(Sign("0.42.0", "--first", "yes"), "Somebody moved the tag");

        _github.BuiltFrom = _github.Commit;
        _github.OnMaster = false;
        AssertStopped(Sign("0.42.0", "--first", "yes"), "is not on master");
    }

    [Test]
    public void APackageWithAnotherVersionIsRefused()
    {
        Draft("0.43.0", inside: "0.42.0");
        AssertStopped(Sign("0.43.0", "--first", "yes"), "contains version 0.42.0 instead of 0.43.0");
    }

    [Test]
    public void APackageThatCouldNotUpdateItselfIsRefused()
    {
        Draft("0.42.0", key: "PLACEHOLDER");
        AssertStopped(Sign("0.42.0", "--first", "yes"), "doesn't contain the public launcher key");

        Draft("0.42.0", key: File.ReadAllText(At("client.public")));
        AssertStopped(Sign("0.42.0", "--first", "yes"), "doesn't contain the public launcher key");
    }

    [Test]
    public void ALowerVersionIsRefused()
    {
        Sign("0.42.0", "--first", "yes");
        Publish("v0.42.0");
        Draft("0.41.0");

        Assert.That(Sign("0.41.0"), Is.EqualTo(1));
        Assert.That(_error.ToString(), Does.Contain("Players only ever move up"));
    }

    // ---- The minimum version ----

    [Test]
    public void TheMinimumWaitsUntilTheVersionIsOpenToEveryone()
    {
        Assert.That(Sign("0.42.0", "--first", "yes", "--minimum", "0.42.0"), Is.EqualTo(1));
        Assert.That(_error.ToString(), Does.Contain("could neither update nor join"));

        Assert.That(Sign("0.42.0", "--first", "yes"), Is.Zero, _error.ToString());
        Publish("v0.42.0", "volunteers");
        Assert.That(Renew("list 2", "--minimum", "0.42.0"), Is.EqualTo(1));

        Publish("v0.42.0", "everyone");
        Assert.That(Renew("list 2", "--minimum", "0.42.1"), Is.EqualTo(1), "No version is as high as that");
        Assert.That(Renew("list 2", "--minimum", "0.42.0"), Is.Zero, _error.ToString());
        Assert.That(_output.ToString(), Does.Contain("THE MINIMUM VERSION GOES UP from 0.0.0 to 0.42.0"));

        Publish("launcher-info-2");
        Assert.That(Live().Minimum, Is.EqualTo("0.42.0"));
        Assert.That(Renew("list 3", "--minimum", "0.41.0"), Is.EqualTo(1), "It never goes down");
    }

    [Test]
    public void EveryPlatformNeedsAWayUp()
    {
        var info = LauncherInfo.FromSignedText(Text("win-x64", "linux-x64"));
        var rings = UpdateRings.Parse("""{ "versions": { "0.2.0": "everyone" } }"""u8.ToArray());
        Assert.That(MinimumRule.FindProblem(info, rings), Does.Contain("linux-arm64"));

        info = LauncherInfo.FromSignedText(Text("win-x64", "linux-x64", "linux-arm64"));
        Assert.That(MinimumRule.FindProblem(info, rings), Is.Null);
        Assert.That(MinimumRule.FindProblem(info, null), Is.Not.Null);
        Assert.That(MinimumRule.FindProblem(info, UpdateRings.Parse("""{ "versions": { "0.2.0": "stopped" } }"""u8.ToArray())), Is.Not.Null);

        static string Text(params string[] platforms)
        {
            var package = $$"""{ "url": "https://x.test/", "size": 1, "unpacked": 1, "sha256": "{{new string('0', 64)}}" }""";
            var packages = string.Join(",", platforms.Select(p => $"\"{p}\": {package}"));
            return $$"""
                { "for": "gantry-launcher", "serial": 1, "expires": "2100-01-01T00:00:00Z", "minimum": "0.2.0",
                  "versions": { "0.2.0": { "packages": { {{packages}} } } } }
                """;
        }
    }

    [Test]
    public void ThePublishingCheckRefusesALockedOutRing()
    {
        Sign("0.42.0", "--first", "yes");
        Publish("v0.42.0", "everyone");
        Assert.That(Renew("list 2", "--minimum", "0.42.0"), Is.Zero, _error.ToString());
        File.WriteAllBytes(At("list"), _github.Drafts["launcher-info-2"]["launcher.json"]);
        File.WriteAllBytes(At("live"), _github.Public[ConfigConstants.LauncherInfoUrl]);

        Assert.That(Run("check-launcher", "", "--list", At("list"), "--live", At("live")), Is.Zero, _error.ToString());

        SetRings("""{ "versions": { "0.42.0": "stopped" } }""");
        Assert.That(Run("check-launcher", "", "--list", At("list"), "--live", At("live")), Is.EqualTo(1));
        Assert.That(_error.ToString(), Does.Contain("could neither update nor join"));
    }

    // ---- Opening and stopping ----

    private int SetRing(string version, string to, params string[] more)
    {
        File.WriteAllBytes(At("list"), _github.Public[ConfigConstants.LauncherInfoUrl]);
        var result = Run("set-ring", "", ["--list", At("list"), "--version", version, "--to", to, "--out", At("rings"), .. more]);
        if (result == 0)
            SetRings(File.ReadAllText(At("rings")));

        return result;
    }

    private UpdateRing RingOf(string version)
        => UpdateRings.Parse(_github.Public[ConfigConstants.LauncherRingsUrl])!.Versions[version];

    [Test]
    public void AVersionIsOpenedAndStopped()
    {
        Sign("0.42.0", "--first", "yes");
        Publish("v0.42.0");

        foreach (var ring in new[] { "staff", "volunteers", "everyone", "stopped" })
        {
            Assert.That(SetRing("0.42.0", ring), Is.Zero, _error.ToString());
            Assert.That(RingOf("0.42.0").ToString().ToLowerInvariant(), Is.EqualTo(ring));
        }

        Assert.That(SetRing("0.43.0", "staff"), Is.EqualTo(1));
        Assert.That(_error.ToString(), Does.Contain("0.43.0 is not published"));
        Assert.That(SetRing("0.42.0", "all"), Is.EqualTo(1));
    }

    [Test]
    public void PublishingAgainDoesNotOpenAStoppedVersion()
    {
        Sign("0.42.0", "--first", "yes");
        Publish("v0.42.0");
        SetRing("0.42.0", "staff", "--only-new", "yes");
        Assert.That(RingOf("0.42.0"), Is.EqualTo(UpdateRing.Staff));

        SetRing("0.42.0", "stopped");
        Assert.That(SetRing("0.42.0", "staff", "--only-new", "yes"), Is.Zero, _error.ToString());
        Assert.That(RingOf("0.42.0"), Is.EqualTo(UpdateRing.Stopped));
    }

    [Test]
    public void AStopThatLocksPlayersOutIsRefusedWithAWayOut()
    {
        Sign("0.42.0", "--first", "yes");
        Publish("v0.42.0", "everyone");
        Renew("list 2", "--minimum", "0.42.0");
        Publish("launcher-info-2");

        foreach (var ring in new[] { "stopped", "staff", "volunteers" })
        {
            Assert.That(SetRing("0.42.0", ring), Is.EqualTo(1));
        }

        Assert.That(_error.ToString(), Does.Contain("release a fixed, higher version"));

        Draft("0.43.0");
        Assert.That(Sign("0.43.0"), Is.Zero, _error.ToString());
        Publish("v0.43.0");
        SetRing("0.43.0", "staff");
        Assert.That(SetRing("0.42.0", "stopped"), Is.EqualTo(1));
        Assert.That(_error.ToString(), Does.Contain("set 0.43.0 to everyone, then try 0.42.0 again"));
        Assert.That(RingOf("0.42.0"), Is.EqualTo(UpdateRing.Everyone));

        Assert.That(SetRing("0.43.0", "everyone"), Is.Zero, _error.ToString());
        Assert.That(SetRing("0.42.0", "stopped"), Is.Zero, _error.ToString());
    }

    [Test]
    public void ThePublishingCheckComparesThePackages()
    {
        Sign("0.42.0", "--first", "yes");
        var draft = _github.Drafts["v0.42.0"];
        File.WriteAllBytes(At("list"), draft["launcher.json"]);
        var packages = Directory.CreateDirectory(At("packages")).FullName;
        _github.Download("v0.42.0", draft.Keys, packages);
        string[] options = ["--list", At("list"), "--first", "yes", "--version", "0.42.0", "--packages", packages];

        Assert.That(Run("check-launcher", "", options), Is.Zero, _error.ToString());

        File.WriteAllBytes(Path.Combine(packages, "Gantry_Windows.zip"), Package("0.42.0", ["bin_x64/Gantry.exe", "more/more"]));
        Assert.That(Run("check-launcher", "", options), Is.EqualTo(1));
    }

    private sealed class FakeGitHub : IGitHub
    {
        public readonly Dictionary<string, Dictionary<string, byte[]>> Drafts = new();
        public readonly HashSet<string> Published = [];
        public readonly Dictionary<string, byte[]> Public = new();

        public string Commit = new('a', 40);
        public string BuiltFrom = new('a', 40);
        public bool OnMaster = true;
        public string? OriginProblem;

        public (bool IsDraft, IReadOnlyList<string> Files) ReadRelease(string tag) => (!Published.Contains(tag), Drafts[tag].Keys.ToList());

        public void Download(string tag, IEnumerable<string> files, string folder)
        {
            foreach (var file in files)
            {
                File.WriteAllBytes(Path.Combine(folder, file), Drafts[tag][file]);
            }
        }

        public string VerifyOrigin(string file, string tag) => OriginProblem == null ? BuiltFrom : throw new ToolException(OriginProblem);
        public string ReadCommit(string tag) => Commit;
        public bool IsOnMaster(string commit) => OnMaster;
        public void Upload(string tag, string file) => Drafts[tag].Add(Path.GetFileName(file), File.ReadAllBytes(file));

        public void CreateDraft(string tag, string title, string notes, string file)
            => Drafts.Add(tag, new Dictionary<string, byte[]> { [Path.GetFileName(file)] = File.ReadAllBytes(file) });

        public byte[]? Fetch(string url) => Public.GetValueOrDefault(url);
    }
}
