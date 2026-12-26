// SPDX-License-Identifier: AGPL-3.0-or-later
#nullable enable

using System;
using System.IO;
using System.Linq;
using Gantry.ReleaseTool;
using NSec.Cryptography;
using NUnit.Framework;
using SS14.Launcher.Models.Lupine;

namespace SS14.Launcher.Tests;

[TestFixture]
[Parallelizable(ParallelScope.All)]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public class KeyMakerTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gantry-keys-").FullName;
    private readonly StringWriter _output = new();

    private string PrivatePath => Path.Combine(_folder, "gantry-client-PRIVATE.pem");
    private string PublicPath => Path.Combine(_folder, "gantry-client-public.pem");

    public void Dispose()
    {
        _output.Dispose();
        Directory.Delete(_folder, true);
    }

    private void Run(string kind = "client", string? folder = null) => KeyMaker.Run(kind, folder ?? _folder, _output, _ => null);

    [Test]
    public void MakesAWorkingPair()
    {
        Run();

        using var key = Key.Import(SignatureAlgorithm.Ed25519, File.ReadAllBytes(PrivatePath), KeyBlobFormat.PkixPrivateKeyText);
        var signature = Convert.ToHexString(SignatureAlgorithm.Ed25519.Sign(key, "x"u8));

        Assert.That(LupineKey.Verify(LupineKey.Load(PublicPath)!, "x"u8, signature), Is.True);
    }

    [TestCase("client")]
    [TestCase("launcher")]
    public void PrintsThePublicKeyAndNeverThePrivateOne(string kind)
    {
        Run(kind);

        var secret = File.ReadAllLines(Path.Combine(_folder, $"gantry-{kind}-PRIVATE.pem")).Single(l => l.Length > 0 && !l.StartsWith('-'));
        var shown = File.ReadAllLines(Path.Combine(_folder, $"gantry-{kind}-public.pem")).Single(l => l.Length > 0 && !l.StartsWith('-'));

        Assert.That(_output.ToString(), Does.Contain(shown));
        Assert.That(_output.ToString(), Does.Not.Contain(secret));
        Assert.That(_output.ToString(), Does.Not.Contain("PRIVATE KEY-----"));
    }

    [Test]
    public void TheTwoKindsAreDifferentKeys()
    {
        Run();
        Run("launcher");

        Assert.That(
            File.ReadAllText(PublicPath),
            Is.Not.EqualTo(File.ReadAllText(Path.Combine(_folder, "gantry-launcher-public.pem"))));
    }

    [Test]
    public void OnlyTheOwnerCanReadThePrivateFile()
    {
        if (OperatingSystem.IsWindows())
            Assert.Ignore("Windows uses the rights of the folder");

        Run();

        Assert.That(File.GetUnixFileMode(PrivatePath), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));
    }

    [Test]
    public void NeverOverwritesAKey()
    {
        Run();
        var before = File.ReadAllBytes(PrivatePath);

        Assert.Throws<ToolException>(() => Run());
        Assert.That(File.ReadAllBytes(PrivatePath), Is.EqualTo(before));
    }

    [TestCase(".git")]
    [TestCase("OneDrive - Someone")]
    public void RefusesRepositoriesAndSyncedFolders(string name)
    {
        var inside = Directory.CreateDirectory(Path.Combine(_folder, name, "deep", "er")).FullName;
        // For the repository, use a folder next to .git.
        var folder = name == ".git" ? Directory.CreateDirectory(Path.Combine(_folder, "sub", "sub")).FullName : inside;

        Assert.Throws<ToolException>(() => Run(folder: folder));
        Assert.That(Directory.GetFiles(_folder, "*.pem", SearchOption.AllDirectories), Is.Empty);
    }

    [TestCase("CI")]
    [TestCase("GITHUB_ACTIONS")]
    public void RefusesBuildServers(string variable)
    {
        Assert.Throws<ToolException>(() => KeyMaker.Run("client", _folder, _output, v => v == variable ? "true" : null));
        Assert.That(Directory.GetFiles(_folder), Is.Empty);
    }

    [Test]
    public void RefusesUnknownKindsAndMissingFolders()
    {
        Assert.Throws<ToolException>(() => Run("both"));
        Assert.Throws<ToolException>(() => Run(folder: Path.Combine(_folder, "missing")));
    }
}
