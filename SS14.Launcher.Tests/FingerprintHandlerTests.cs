// SPDX-License-Identifier: AGPL-3.0-or-later
#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

namespace SS14.Launcher.Tests;

[TestFixture]
[Parallelizable(ParallelScope.All)]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public class FingerprintHandlerTests : IDisposable
{
    private static readonly Guid Fingerprint = Guid.NewGuid();

    private readonly Recorder _recorder = new();
    private readonly HttpClient _http;

    public FingerprintHandlerTests()
    {
        _http = new HttpClient(new FingerprintHandler(Fingerprint, FingerprintHandler.IsOfficial, _recorder, _recorder));
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Gantry/1.0");
    }

    public void Dispose()
    {
        _http.Dispose();
        _recorder.Dispose();
    }

    [Test]
    public async Task EveryOfficialAddressTheLauncherUsesGetsTheHeader()
    {
        var urls = ConfigConstants.AuthUrl.Urls
            .Concat(ConfigConstants.DefaultHubUrls.SelectMany(h => h.Urls))
            .Concat(ConfigConstants.RobustBuildsManifest.Urls)
            .Concat(ConfigConstants.RobustModulesManifest.Urls);

        foreach (var url in urls)
        {
            await _http.GetAsync(url);
        }

        Assert.That(_recorder.Requests, Is.Not.Empty);
        Assert.That(_recorder.Requests.Where(r => r.Fingerprint != Fingerprint.ToString()), Is.Empty);
    }

    [Test]
    public async Task OurOwnAddressesGetNoHeader()
    {
        var urls = ConfigConstants.LupineBuildsManifest.Urls
            .Concat(ConfigConstants.UrlLauncherInfo.Urls)
            .Concat(ConfigConstants.UrlAssetsBase.Urls)
            .Append("https://github.com/VanguardControl/Gantry/releases/download/lupine-299.2.4-1/Robust.Client_win-x64.zip");

        foreach (var url in urls)
        {
            await _http.GetAsync(url);
        }

        Assert.That(_recorder.Requests, Is.Not.Empty);
        Assert.That(_recorder.Requests.Where(r => r.Fingerprint != null), Is.Empty);
    }

    [TestCase("https://gameserver.test:1212/info")]
    [TestCase("https://hub.example.com/api/servers")]
    [TestCase("https://spacestation14.com/")]
    [TestCase("https://other.spacestation14.com/")]
    [TestCase("https://auth.spacestation14.com.example.com/")]
    [TestCase("https://example.com/auth.spacestation14.com")]
    [TestCase("https://auth.spacestation14.com@example.com/")]
    [TestCase("http://auth.spacestation14.com/")]
    public async Task OtherAddressesGetNoHeader(string url)
    {
        await _http.GetAsync(url);

        Assert.That(_recorder.Requests.Single().Fingerprint, Is.Null);
    }

    [Test]
    public async Task ARedirectFromAnOfficialAddressToGitHubLosesTheHeader()
    {
        const string start = "https://robust-builds.cdn.spacestation14.com/manifest.json";
        const string end = "https://github.com/file";
        _recorder.Redirects[start] = end;

        await _http.GetAsync(start);

        Assert.That(_recorder.Requests.Select(r => r.Url), Is.EqualTo(new[] { start, end }));
        Assert.That(_recorder.Requests[0].Fingerprint, Is.EqualTo(Fingerprint.ToString()));
        Assert.That(_recorder.Requests[1].Fingerprint, Is.Null);
        Assert.That(_recorder.Requests[1].UserAgent, Is.EqualTo("Gantry/1.0"));
    }

    [Test]
    public async Task ARedirectBetweenOfficialAddressesKeepsTheHeader()
    {
        const string start = "https://hub.spacestation14.com/a";
        _recorder.Redirects[start] = "/b";

        await _http.GetAsync(start);

        Assert.That(_recorder.Requests[1].Url, Is.EqualTo("https://hub.spacestation14.com/b"));
        Assert.That(_recorder.Requests[1].Fingerprint, Is.Not.Null);
    }

    [Test]
    public async Task ALoginIsNotPassedOnToAnotherAddress()
    {
        const string start = "https://auth.spacestation14.com/api/auth/authenticate";
        _recorder.Redirects[start] = "https://example.com/";

        using var response = await _http.PostAsync(start, new StringContent("password"));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.TemporaryRedirect));
        Assert.That(_recorder.Requests, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task RedirectsNeverLeaveHttpsAndDoNotLoopForever()
    {
        const string insecure = "https://hub.spacestation14.com/insecure";
        const string loop = "https://hub.spacestation14.com/loop";
        _recorder.Redirects[insecure] = "http://hub.spacestation14.com/";
        _recorder.Redirects[loop] = loop;

        await _http.GetAsync(insecure);
        Assert.That(_recorder.Requests, Has.Count.EqualTo(1));

        await _http.GetAsync(loop);
        Assert.That(_recorder.Requests, Has.Count.LessThan(20));
    }

    /// <summary>
    /// With real connections: .NET alone passes the header on to the next host, which is why the handler exists.
    /// </summary>
    [Test]
    public async Task DotNetAloneWouldPassTheHeaderOn()
    {
        using var second = new TestServer(null);
        using var first = new TestServer(second.Url);

        using (var plain = HappyEyeballsHttp.CreateHttpClient())
        {
            plain.DefaultRequestHeaders.Add(FingerprintHandler.HeaderName, "x");
            await plain.GetAsync(first.Url);
        }

        Assert.That(second.Fingerprints, Is.EqualTo(new[] { "x" }));

        using (var ours = new HttpClient(new FingerprintHandler(
                   Fingerprint,
                   uri => uri.Port == new Uri(first.Url).Port,
                   HappyEyeballsHttp.CreateHandler(false),
                   HappyEyeballsHttp.CreateHandler(true))))
        {
            Assert.That(await ours.GetStringAsync(first.Url), Is.EqualTo("done"));
        }

        Assert.That(first.Fingerprints[1], Is.EqualTo(Fingerprint.ToString()));
        Assert.That(second.Fingerprints[1], Is.Null);
    }

    private sealed class Recorder : HttpMessageHandler
    {
        public readonly List<(string Url, string? Fingerprint, string UserAgent)> Requests = [];
        public readonly Dictionary<string, string> Redirects = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.ToString();
            var fingerprint = request.Headers.TryGetValues(FingerprintHandler.HeaderName, out var values) ? values.Single() : null;
            Requests.Add((url, fingerprint, request.Headers.UserAgent.ToString()));

            var response = new HttpResponseMessage(HttpStatusCode.OK);
            if (Redirects.TryGetValue(url, out var target))
            {
                response.StatusCode = HttpStatusCode.TemporaryRedirect;
                response.Headers.Location = new Uri(target, UriKind.RelativeOrAbsolute);
            }

            return Task.FromResult(response);
        }
    }

    private sealed class TestServer : IDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly string? _redirect;

        public readonly List<string?> Fingerprints = [];
        public string Url { get; }

        public TestServer(string? redirect)
        {
            _redirect = redirect;

            using var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            Url = $"http://localhost:{((IPEndPoint)probe.LocalEndpoint).Port}/";
            probe.Stop();

            _listener.Prefixes.Add(Url);
            _listener.Start();
            _ = Serve();
        }

        private async Task Serve()
        {
            try
            {
                while (true)
                {
                    var context = await _listener.GetContextAsync();
                    Fingerprints.Add(context.Request.Headers[FingerprintHandler.HeaderName]);

                    if (_redirect != null)
                        context.Response.Redirect(_redirect);
                    else
                        context.Response.OutputStream.Write("done"u8);

                    context.Response.Close();
                }
            }
            catch (Exception e) when (e is HttpListenerException or ObjectDisposedException)
            {
                // The test is over.
            }
        }

        public void Dispose() => _listener.Close();
    }
}
