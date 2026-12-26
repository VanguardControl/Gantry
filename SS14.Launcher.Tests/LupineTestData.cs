// SPDX-License-Identifier: AGPL-3.0-or-later
#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NSec.Cryptography;

namespace SS14.Launcher.Tests;

/// <summary>
/// Signs manifests and builds with a key that only exists while the test runs.
/// </summary>
internal sealed class TestSigner : IDisposable
{
    private readonly Key _key = Key.Create(SignatureAlgorithm.Ed25519);

    public PublicKey PublicKey => _key.PublicKey;

    public string Sign(byte[] data) => Convert.ToHexString(SignatureAlgorithm.Ed25519.Sign(_key, data));

    public byte[] Manifest(long serial, params (string Name, object Build)[] builds)
    {
        return Manifest(serial, DateTimeOffset.UtcNow.AddDays(1), builds);
    }

    public byte[] Manifest(long serial, DateTimeOffset expires, params (string Name, object Build)[] builds)
    {
        var dict = new Dictionary<string, object>();
        foreach (var (name, build) in builds)
        {
            dict.Add(name, build);
        }

        return SignText(JsonSerializer.Serialize(new { serial, expires, builds = dict }));
    }

    public byte[] SignText(string text)
    {
        return JsonSerializer.SerializeToUtf8Bytes(new { sig = Sign(Encoding.UTF8.GetBytes(text)), manifest = text });
    }

    public void Dispose() => _key.Dispose();
}

/// <summary>
/// Answers requests from a table and writes down what was asked for. Everything else is a 404.
/// </summary>
internal sealed class TestHttp : HttpMessageHandler
{
    public readonly ConcurrentDictionary<string, byte[]> Files = new();
    public readonly ConcurrentQueue<string> Requests = new();

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var url = request.RequestUri!.ToString();
        Requests.Enqueue(request.Method == HttpMethod.Get ? url : $"{request.Method} {url}");

        var found = Files.TryGetValue(url, out var data);
        return Task.FromResult(new HttpResponseMessage(found ? HttpStatusCode.OK : HttpStatusCode.NotFound)
        {
            Content = new ByteArrayContent(data ?? [])
        });
    }
}
