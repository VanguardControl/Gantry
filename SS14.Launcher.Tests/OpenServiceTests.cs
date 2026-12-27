// SPDX-License-Identifier: AGPL-3.0-or-later
#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using SS14.Launcher.Models.Service;

namespace SS14.Launcher.Tests;

/// <summary>The client against a stand-in that keeps to SERVICE.md, and against ones that don't.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public sealed class OpenServiceTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 18, 0, 0, TimeSpan.Zero);

    private readonly FakeService _fake = new();
    private readonly OpenService _service;

    public OpenServiceTests()
    {
        _service = new OpenService(_fake.Address);
    }

    public void Dispose()
    {
        _service.Dispose();
        _fake.Dispose();
    }

    private sealed class FakeService : IDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly Dictionary<string, (string Key, JsonNode Report)> _reports = [];

        public Uri Address { get; }
        public readonly List<(string Line, NameValueCollection Headers)> Requests = [];

        /// <summary>Answers everything with this instead.</summary>
        public (int Status, string Body, string? Header)? Instead;
        public string Messages = """{ "messages": [] }""";
        public string Status = """{ "servers": [] }""";
        public int ReportsLeft = 5;

        public IReadOnlyCollection<JsonNode> Reports => _reports.Values.Select(r => r.Report).ToList();

        public FakeService()
        {
            using var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            Address = new Uri($"http://127.0.0.1:{((IPEndPoint)probe.LocalEndpoint).Port}/base/");
            probe.Stop();
            _listener.Prefixes.Add(Address.ToString());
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
                    var request = context.Request;
                    Requests.Add(($"{request.HttpMethod} {request.Url!.AbsolutePath}", request.Headers));
                    using var reader = new StreamReader(request.InputStream);
                    var body = await reader.ReadToEndAsync();
                    var (status, answer, header) = Instead ?? Answer($"{request.HttpMethod} {request.Url.AbsolutePath["/base".Length..]}", body, request.Headers);
                    if (header != null)
                        context.Response.Headers.Add(header);
                    context.Response.StatusCode = status;
                    if (status != 204)
                    {
                        context.Response.ContentType = "application/json";
                        await context.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(answer));
                    }

                    context.Response.Close();
                }
            }
            catch (Exception e) when (e is HttpListenerException or ObjectDisposedException)
            {
                // The test is over.
            }
        }

        private (int, string, string?) Answer(string line, string body, NameValueCollection headers)
        {
            switch (line)
            {
                case "GET /v1/messages":
                    return (200, Messages, null);
                case "GET /v1/status":
                    return (200, Status, null);
                case "POST /v1/reports":
                    if (ReportsLeft-- <= 0)
                        return (429, "", "Retry-After: 90");
                    var report = JsonNode.Parse(body)!;
                    if (_reports.Values.Any(r => (string?)r.Report["number"] == (string?)report["number"]))
                        return (409, "", null);
                    var id = $"r{_reports.Count + 1}";
                    _reports[id] = ("key-" + id, report);
                    return (201, $$"""{ "id": "{{id}}", "delete_key": "key-{{id}}", "more": 1 }""", null);
                case var _ when line.StartsWith("DELETE /v1/reports/"):
                    var wanted = line["DELETE /v1/reports/".Length..];
                    if (!_reports.TryGetValue(wanted, out var found) || found.Key != headers["X-Delete-Key"])
                        return (404, "", null);
                    _reports.Remove(wanted);
                    return (204, "", null);
                default:
                    return (404, "", null);
            }
        }

        public void Dispose() => _listener.Close();
    }

    [Test]
    public void WithoutAnAddressThereIsNoService()
    {
        Assert.That(OpenService.Create(ConfigConstants.ServiceUrl), Is.Null);
        Assert.That(OpenService.Create("http://plain.test/"), Is.Null);
        Assert.That(OpenService.Create("nonsense"), Is.Null);
        using var service = OpenService.Create("https://service.test/");
        Assert.That(service, Is.Not.Null);
    }

    [Test]
    public async Task MessagesAreShortTextWithSafeLinks()
    {
        _fake.Messages = $$"""
            { "new_field": 1, "messages": [
              { "id": "a", "time": "2026-12-27T17:00:00Z", "title": "Re\u0007start", "text": "One\r\ntwo\u0000", "link": "https://x.test/a", "important": true, "other": {} },
              { "id": "b", "time": "2026-12-27T17:00:00Z", "title": "Old", "text": "x", "expires": "2026-12-27T17:59:00Z" },
              { "id": "c", "time": "2026-12-27T17:00:00Z", "title": "Links", "text": "x", "link": "file:///x", "expires": "2026-12-27T19:00:00Z" },
              { "id": "d", "time": "2026-12-27T17:00:00Z", "title": "{{new string('t', 300)}}", "text": "{{new string('x', 5000)}}", "link": "http://plain.test" },
              { "id": "e", "time": "2026-12-27T17:00:00Z", "title": "No text" },
              null
            ] }
            """;
        var messages = (await _service.GetMessagesAsync(Now))!;
        Assert.That(messages.Select(m => m.Id), Is.EqualTo(new[] { "a", "c", "d" }));
        Assert.That((messages[0].Title, messages[0].Text, messages[0].Important, messages[0].Link), Is.EqualTo(("Re start", "One\ntwo", true, "https://x.test/a")));
        Assert.That(messages[1].Link, Is.Null);
        Assert.That((messages[2].Title.Length, messages[2].Text.Length, messages[2].Link), Is.EqualTo((100, 2000, (string?)null)));
    }

    [Test]
    public async Task TheStateOfTheServers()
    {
        _fake.Status = """
            { "servers": [
              { "address": "ss14s://a.test", "state": "down", "since": "2026-12-27T17:00:00Z", "note": "We are on it.",
                "planned": { "from": "2026-12-28T22:00:00Z", "until": "2026-12-28T22:30:00Z" } },
              { "address": "ss14s://b.test", "state": "on fire", "planned": { "from": "2026-12-28T22:00:00Z", "until": "2026-12-28T21:00:00Z" } },
              { "address": "https://c.test", "state": "up" },
              { "state": "up" }
            ] }
            """;
        var servers = (await _service.GetStatusAsync())!;
        Assert.That(servers.Select(s => (s.Address.Host, s.State)), Is.EqualTo(new[] { ("a.test", KnownState.Down), ("b.test", KnownState.Unknown) }));
        Assert.That(servers[0].Note, Is.EqualTo("We are on it."));
        Assert.That(servers[0].Planned!.Until - servers[0].Planned!.From, Is.EqualTo(TimeSpan.FromMinutes(30)));
        Assert.That(servers[1].Planned, Is.Null);
    }

    [Test]
    public async Task AReportIsSentAsItIsAndDeletedAgain()
    {
        const string text = "Gantry crash report\nNumber: K7Q2-9XWM\n\"quotes\" and ü";
        var result = await _service.SendAsync("K7Q2-9XWM", ReportKind.Crash, text);
        Assert.That(result.Outcome, Is.EqualTo(SendOutcome.Sent));

        var report = _fake.Reports.Single();
        Assert.That((string?)report["text"], Is.EqualTo(text), "Exactly what the player has read");
        Assert.That(((string?)report["number"], (string?)report["kind"]), Is.EqualTo(("K7Q2-9XWM", "crash")));
        Assert.That(report.AsObject().Select(f => f.Key), Is.EquivalentTo(new[] { "number", "kind", "version", "text" }), "And nothing else");

        Assert.That((await _service.SendAsync("K7Q2-9XWM", ReportKind.Crash, text)).Outcome, Is.EqualTo(SendOutcome.AlreadyThere));
        Assert.That(await _service.DeleteAsync(result.Report! with { DeleteKey = "wrong" }), Is.True, "It can't be told apart from outside");
        Assert.That(_fake.Reports, Has.Count.EqualTo(1));
        Assert.That(await _service.DeleteAsync(result.Report!), Is.True);
        Assert.That(_fake.Reports, Is.Empty);
    }

    [Test]
    public async Task NothingAboutThePlayerGoesAlong()
    {
        await _service.GetMessagesAsync(Now);
        await _service.SendAsync("A", ReportKind.Connection, "text");
        foreach (var (line, headers) in _fake.Requests)
        {
            Assert.That(headers.AllKeys, Is.SubsetOf(new[] { "Host", "User-Agent", "Content-Type", "Content-Length", "Transfer-Encoding", "Connection" }), line);
            Assert.That(headers["User-Agent"], Does.Match(@"^Gantry/\d+\.\d+\.\d+$"));
        }
    }

    [Test]
    public async Task TooManyReportsHaveToWait()
    {
        _fake.ReportsLeft = 0;
        Assert.That(await _service.SendAsync("A", ReportKind.Crash, "text"), Is.EqualTo(new SendResult(SendOutcome.Wait, Wait: TimeSpan.FromSeconds(90))));
        _fake.Instead = (429, "", "Retry-After: 99999999");
        Assert.That((await _service.SendAsync("A", ReportKind.Crash, "text")).Wait, Is.EqualTo(TimeSpan.FromDays(1)));
        _fake.Instead = (429, "", null);
        Assert.That((await _service.SendAsync("A", ReportKind.Crash, "text")).Wait, Is.EqualTo(TimeSpan.FromMinutes(10)));
    }

    [TestCase(400, SendOutcome.Refused)]
    [TestCase(413, SendOutcome.TooLong)]
    [TestCase(500, SendOutcome.Failed)]
    [TestCase(302, SendOutcome.Failed)]
    public async Task OtherAnswers(int status, SendOutcome expected)
    {
        _fake.Instead = (status, "", status == 302 ? "Location: /elsewhere" : null);
        Assert.That((await _service.SendAsync("A", ReportKind.Crash, "text")).Outcome, Is.EqualTo(expected));
        Assert.That(_fake.Requests, Has.Count.EqualTo(1), "No redirect is followed, and nothing is sent twice");
    }

    [Test]
    public async Task ATooLongReportStaysHere()
    {
        Assert.That((await _service.SendAsync("A", ReportKind.Crash, new string('x', OpenService.MaxReport + 1))).Outcome, Is.EqualTo(SendOutcome.TooLong));
        Assert.That(_fake.Requests, Is.Empty);
    }

    [TestCase(200, "not json")]
    [TestCase(200, "[]")]
    [TestCase(200, "{}")]
    [TestCase(200, "null")]
    [TestCase(200, "{ \"messages\": 5, \"servers\": \"x\" }")]
    [TestCase(302, "{ \"messages\": [], \"servers\": [] }")]
    [TestCase(500, "")]
    public async Task AWrongAnswerIsNoAnswer(int status, string body)
    {
        _fake.Instead = (status, body, null);
        Assert.That(await _service.GetMessagesAsync(Now), Is.Null);
        Assert.That(await _service.GetStatusAsync(), Is.Null);
    }

    [Test]
    public async Task AHugeAnswerIsNotRead()
    {
        _fake.Messages = "{ \"messages\": [], \"x\": \"" + new string('x', OpenService.MaxAnswer) + "\" }";
        Assert.That(await _service.GetMessagesAsync(Now), Is.Null);
    }

    [Test]
    public async Task WithoutTheServiceNothingBreaks()
    {
        _fake.Dispose();
        Assert.That(await _service.GetMessagesAsync(Now), Is.Null);
        Assert.That((await _service.SendAsync("A", ReportKind.Crash, "text")).Outcome, Is.EqualTo(SendOutcome.Failed));
        Assert.That(await _service.DeleteAsync(new SentReport("r1", "key")), Is.False);

        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        await Assert.CatchAsync<OperationCanceledException>(() => _service.GetMessagesAsync(Now, cancel.Token));
    }
}
