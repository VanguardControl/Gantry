// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NSec.Cryptography;
using SS14.Launcher.Updates;

namespace SS14.Launcher.ScreenTests;

/// <summary>
/// A player with this version of Gantry and what GitHub answers, signed with a key that is gone afterwards.
/// </summary>
internal sealed class UpdateScenario : HttpMessageHandler
{
    public const string New = "0.99.0";
    public const string Previous = "0.40.0";
    private const string BuiltIn = "0.39.0";

    /// <summary>Between the running one and <see cref="New"/>.</summary>
    public const string Second = "0.98.0";
    private const string Host = "https://updates.test";

    public static readonly string Running = LauncherVersion.Version!.ToString(3);

    private readonly Key _key = Key.Create(SignatureAlgorithm.Ed25519);
    private readonly byte[] _package = MakePackage();
    private readonly string _folder = Path.Combine(LauncherPaths.DirUserData, $"updates-{Guid.NewGuid():N}");

    /// <summary>How far each version goes. The running one is open to everyone if it isn't in here.</summary>
    public Dictionary<string, string> Rings { get; init; } = new();

    public string Minimum { get; init; } = "0.0.0";
    public int ExpiresInDays { get; init; } = 1;
    public string? Held { get; init; }

    /// <summary>False for macOS, where Gantry can only show a link.</summary>
    public bool CanInstall { get; init; } = true;

    /// <summary>Whether there is an earlier version on this PC.</summary>
    public bool WasUpdated { get; init; } = true;

    public bool HasKey { get; init; } = true;
    public bool IsOffline { get; set; }
    public bool IsPackageDamaged { get; init; }

    /// <summary>Lets the download stop in the middle until the updater gives up.</summary>
    public bool HangsAtHalf { get; init; }

    public bool GameRuns { get; set; }
    public UpdateRing Ring { get; set; } = UpdateRing.Everyone;

    /// <summary>Every address that was asked for.</summary>
    public readonly ConcurrentQueue<string> Requests = new();

    public bool HasDownloaded => Requests.Contains("/package");

    public string? NextStart => new VersionFolder(Path.Combine(_folder, "versions")).ReadState().Current;

    public LauncherUpdater CreateUpdater()
    {
        var root = Path.Combine(_folder, "versions");
        Directory.CreateDirectory(root);
        var starter = Path.Combine(_folder, "starter");
        File.WriteAllText(starter, "");

        if (WasUpdated)
        {
            Directory.CreateDirectory(Path.Combine(root, Running));
            Directory.CreateDirectory(Path.Combine(root, Previous));
        }

        var state = new VersionFolder(root);
        state.WriteState(state.ReadState() with { Current = WasUpdated ? Running : null, Previous = WasUpdated ? Previous : null, Held = Held });

        var http = new HttpClient(this);
        var platform = CanInstall ? new LauncherPlatform("test", Path.Combine("bin", "Gantry")) : null;
        var versions = new LauncherVersions(root, Running, CanInstall ? starter : null, WasUpdated ? BuiltIn : Running, null);
        return new LauncherUpdater(
            versions,
            new LauncherInfoStore(http, $"{Host}/info", $"{Host}/rings", Path.Combine(_folder, "info"), HasKey ? _key.PublicKey : null),
            platform == null ? null : new PackageInstaller(versions, http, platform),
            platform,
            () => Ring,
            () => GameRuns);
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
    {
        Requests.Enqueue(request.RequestUri!.AbsolutePath);
        if (IsOffline)
            throw new HttpRequestException("There is no network in this test");

        HttpContent content = request.RequestUri.AbsolutePath switch
        {
            "/info" => new ByteArrayContent(MakeInfo()),
            "/rings" => new StringContent(MakeRings()),
            _ when HangsAtHalf => new StreamContent(new HalfStream(_package)),
            _ => new ByteArrayContent(IsPackageDamaged ? _package.Reverse().ToArray() : _package)
        };
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
    }

    private string MakeRings()
    {
        var versions = new Dictionary<string, string>(Rings);
        versions.TryAdd(Running, "everyone");
        versions.TryAdd(Previous, "everyone");
        return JsonSerializer.Serialize(new { versions });
    }

    private byte[] MakeInfo()
    {
        var versions = new[] { New, Second, Running, Previous }.ToDictionary(v => v, _ => new
        {
            packages = new Dictionary<string, object>
            {
                ["test"] = new
                {
                    url = $"{Host}/package",
                    size = _package.Length,
                    unpacked = New.Length + "program".Length,
                    sha256 = Convert.ToHexString(SHA256.HashData(_package))
                }
            }
        });
        var text = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["for"] = LauncherInfo.Purpose,
            ["serial"] = 1,
            ["expires"] = DateTimeOffset.UtcNow.AddDays(ExpiresInDays),
            ["minimum"] = Minimum,
            ["versions"] = versions
        });
        return JsonSerializer.SerializeToUtf8Bytes(new
        {
            sig = Convert.ToHexString(SignatureAlgorithm.Ed25519.Sign(_key, Encoding.UTF8.GetBytes(text))),
            manifest = text
        });
    }

    private static byte[] MakePackage()
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, text) in new[] { ("version", New), ("bin/Gantry", "program") })
            {
                using var entry = archive.CreateEntry(name).Open();
                entry.Write(Encoding.UTF8.GetBytes(text));
            }
        }

        return stream.ToArray();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _key.Dispose();
        base.Dispose(disposing);
    }

    /// <summary>Gives the first half and then nothing more.</summary>
    private sealed class HalfStream(byte[] data) : MemoryStream(data)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancel = default)
        {
            var left = (int)(Length / 2 - Position);
            if (left > 0)
                return Read(buffer.Span[..Math.Min(left, buffer.Length)]);

            await Task.Delay(Timeout.Infinite, cancel);
            return 0;
        }
    }
}
