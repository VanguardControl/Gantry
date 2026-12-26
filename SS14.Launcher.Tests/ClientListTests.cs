// SPDX-License-Identifier: AGPL-3.0-or-later
#nullable enable

using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using Gantry.ReleaseTool;
using NSec.Cryptography;
using NUnit.Framework;

namespace SS14.Launcher.Tests;

/// <summary>
/// Runs the release commands from start to end, with a key that only exists while the test runs.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public class ClientListTests : IDisposable
{
    private const string One = "lupine-299.2.4-1";
    private const string Two = "lupine-299.2.4-2";

    private readonly string _folder = Directory.CreateTempSubdirectory("gantry-list-").FullName;
    private readonly StringWriter _output = new();
    private readonly StringWriter _error = new();
    private string? _secret;

    public ClientListTests()
    {
        var parameters = new KeyCreationParameters { ExportPolicy = KeyExportPolicies.AllowPlaintextArchiving };
        using var key = Key.Create(SignatureAlgorithm.Ed25519, parameters);
        _secret = Encoding.UTF8.GetString(key.Export(KeyBlobFormat.PkixPrivateKeyText));
        File.WriteAllBytes(At("public"), key.PublicKey.Export(KeyBlobFormat.PkixPublicKeyText));

        foreach (var platform in ClientList.Platforms)
        {
            File.WriteAllText(At($"Robust.Client_{platform}.zip"), platform);
        }
    }

    public void Dispose()
    {
        _output.Dispose();
        _error.Dispose();
        Directory.Delete(_folder, true);
    }

    private string At(string name) => Path.Combine(_folder, name);

    private int Run(string command, params string[] options)
    {
        return Gantry.ReleaseTool.Program.Run(
            [command, "--public", At("public"), .. options],
            _output,
            _error,
            name => name == ClientListCommands.KeyVariable ? _secret : null);
    }

    private int Add(string build, string output, string? live, string protocol = "1", string fixes = "")
    {
        string[] from = live == null ? ["--first", "yes"] : ["--live", At(live)];
        return Run("add-build", [.. from, "--out", At(output), "--build", build, "--protocol", protocol, "--zips", _folder, "--fixes", fixes]);
    }

    private JsonNode Content(string name) => JsonNode.Parse((string)JsonNode.Parse(File.ReadAllText(At(name)))!["manifest"]!)!;

    private void AssertStopped(int result, string message)
    {
        Assert.That(result, Is.EqualTo(1));
        Assert.That(_error.ToString(), Does.Contain(message));
        Assert.That(_error.ToString() + _output, Does.Not.Contain(_secret ?? "-"));
    }

    [Test]
    public void AFirstAndASecondRelease()
    {
        Assert.That(Add(One, "1", null), Is.Zero, _error.ToString());
        Assert.That(Add(Two, "2", "1", fixes: "299.2.5, 299.2.6"), Is.Zero, _error.ToString());

        var content = Content("2");
        Assert.That((long)content["serial"]!, Is.EqualTo(2));
        Assert.That((DateTimeOffset)content["expires"]!, Is.EqualTo(DateTimeOffset.UtcNow.AddDays(60)).Within(TimeSpan.FromMinutes(5)));
        Assert.That(content["builds"]![Two]!["fixes"]!.AsArray().Select(f => (string?)f), Is.EqualTo(new[] { "299.2.5", "299.2.6" }));
        Assert.That(JsonNode.DeepEquals(content["builds"]![One], Content("1")["builds"]![One]), Is.True);
        Assert.That(
            (string?)content["builds"]![Two]!["platforms"]!["win-x64"]!["url"],
            Is.EqualTo("https://github.com/VanguardControl/Gantry/releases/download/lupine-299.2.4-2/Robust.Client_win-x64.zip"));

        Assert.That(Run("check", "--list", At("2"), "--live", At("1"), "--build", Two, "--zips", _folder), Is.Zero, _error.ToString());
    }

    [Test]
    public void WithoutAKeyNothingIsSigned()
    {
        _secret = null;

        AssertStopped(Add(One, "1", null), "There is no signing key");
        Assert.That(File.Exists(At("1")), Is.False);
    }

    [Test]
    public void AKeyThatIsNoneOrAnotherOneIsRefused()
    {
        _secret = "something that must not be printed";
        AssertStopped(Add(One, "1", null), "is not a private key");

        using var other = Key.Create(
            SignatureAlgorithm.Ed25519,
            new KeyCreationParameters { ExportPolicy = KeyExportPolicies.AllowPlaintextArchiving });
        _secret = Encoding.UTF8.GetString(other.Export(KeyBlobFormat.PkixPrivateKeyText));
        AssertStopped(Add(One, "1", null), "doesn't belong to the public key");
    }

    [Test]
    public void ThePlaceholderInTheLauncherIsRefused()
    {
        File.Copy(LauncherPaths.PathLupinePublicKey, At("public"), true);

        AssertStopped(Add(One, "1", null), "only the placeholder");
    }

    [Test]
    public void AMissingLiveListIsNotTakenForAFirstRelease()
    {
        var result = Run("add-build", "--live", "", "--out", At("1"), "--build", One, "--protocol", "1", "--zips", _folder);

        AssertStopped(result, "Give either the current list");
    }

    [Test]
    public void APublishedBuildIsNeverChanged()
    {
        Add(One, "1", null);

        AssertStopped(Add(One, "2", "1"), "already published");
    }

    [Test]
    public void AMissingZipStopsTheRelease()
    {
        File.Delete(At("Robust.Client_osx-arm64.zip"));

        AssertStopped(Add(One, "1", null), "Robust.Client_osx-arm64.zip is missing");
    }

    [Test]
    public void AChangedZipIsNoticed()
    {
        Add(One, "1", null);
        File.WriteAllText(At("Robust.Client_linux-x64.zip"), "changed");

        AssertStopped(Run("check", "--list", At("1"), "--build", One, "--zips", _folder), "Robust.Client_linux-x64.zip doesn't match");
    }

    [Test]
    public void WithdrawingWithAndWithoutAReplacement()
    {
        Add(One, "1", null);
        Assert.That(Run("withdraw", "--live", At("1"), "--out", At("2"), "--build", One, "--replacement", ""), Is.Zero, _error.ToString());
        Assert.That(_output.ToString(), Does.Contain("players get the official client"));

        Add(Two, "3", "2");
        Assert.That(Run("withdraw", "--live", At("3"), "--out", At("4"), "--build", One, "--replacement", Two), Is.Zero, _error.ToString());
        Assert.That(_output.ToString(), Does.Contain($"players get {Two}"));
        Assert.That(
            JsonNode.DeepEquals(Content("4")["builds"]![One]!["platforms"], Content("1")["builds"]![One]!["platforms"]),
            Is.True);
    }

    [Test]
    public void AReplacementHasToFit()
    {
        Add(One, "1", null);
        Add(Two, "2", "1", protocol: "2");
        Add("lupine-299.2.5-1", "3", "2");

        AssertStopped(Run("withdraw", "--live", At("3"), "--out", At("4"), "--build", One, "--replacement", Two), "another base or protocol");
        AssertStopped(
            Run("withdraw", "--live", At("3"), "--out", At("4"), "--build", One, "--replacement", "lupine-299.2.5-1"),
            "another base or protocol");
        AssertStopped(Run("withdraw", "--live", At("3"), "--out", At("4"), "--build", "lupine-1.1.1-1"), "is not in the list");
    }

    [Test]
    public void RenewingOnlyChangesNumberAndDate()
    {
        Add(One, "1", null);
        Assert.That(Run("renew", "--live", At("1"), "--out", At("2")), Is.Zero, _error.ToString());

        Assert.That((long)Content("2")["serial"]!, Is.EqualTo(2));
        Assert.That(JsonNode.DeepEquals(Content("2")["builds"], Content("1")["builds"]), Is.True);
    }

    [Test]
    public void OfTwoDraftsOnlyOneCanBePublished()
    {
        Add(One, "1", null);
        Add(Two, "draft-a", "1");
        Run("withdraw", "--live", At("1"), "--out", At("draft-b"), "--build", One);

        Assert.That(Run("check", "--list", At("draft-a"), "--live", At("1")), Is.Zero);
        AssertStopped(Run("check", "--list", At("draft-b"), "--live", At("draft-a")), "another release came in between");
    }

    [Test]
    public void AListWithoutTheLiveOneHasToBeTheFirst()
    {
        Add(One, "1", null);
        Add(Two, "2", "1");

        Assert.That(Run("check", "--list", At("1"), "--first", "yes"), Is.Zero);
        AssertStopped(Run("check", "--list", At("2"), "--first", "yes"), "Only list 1 can be the first");
    }

    [Test]
    public void AnExpiryDateThatComesCloseIsReported()
    {
        Add(One, "1", null);

        Assert.That(Run("check", "--list", At("1"), "--min-days", "30"), Is.Zero);
        AssertStopped(Run("check", "--list", At("1"), "--min-days", "61"), "\"renew\"");
    }

    [Test]
    public void WrongNamesAndFixesAreRefused()
    {
        AssertStopped(Add("299.2.4", "1", null), "is not a build name");
        AssertStopped(Add(One, "1", null, fixes: "the new one"), "is not an upstream version");
    }
}
