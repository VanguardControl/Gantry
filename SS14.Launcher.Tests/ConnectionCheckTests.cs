// SPDX-License-Identifier: AGPL-3.0-or-later
#nullable enable

using System;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using SS14.Launcher.Errors;
using SS14.Launcher.Models.Checks;

namespace SS14.Launcher.Tests;

/// <summary>
/// The connection check against servers on this PC, each with one fault made on purpose.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public class ConnectionCheckTests : IDisposable
{
    private const string TooManyTries =
        "We have detected too many connection attempts from you in a short time, and have temporarily blocked you.\nPlease wait 7 minutes before attempting to connect to this server again.\n"
        + "The duration of this block will be extended if you attempt to connect again before it expired.";

    private readonly HttpClient _http = HappyEyeballsHttp.CreateHttpClient();

    // They stand in for the account service and the server list.
    private readonly FakeGameServer _account = new();
    private readonly FakeGameServer _hub = new();

    public void Dispose()
    {
        _http.Dispose();
        _account.Dispose();
        _hub.Dispose();
    }

    private async Task<(CheckResult Result, CheckVerdict Verdict)> Check(string address, string? account = null, string? hub = null, NetworkResult? network = null)
    {
        var check = new ConnectionCheck(new Uri(address), _http, [account ?? _account.WebAddress], [hub ?? _hub.WebAddress], () => network ?? new NetworkResult(true, false));
        var start = Stopwatch.GetTimestamp();
        var result = await check.RunAsync(null, CancellationToken.None);
        Assert.That(Stopwatch.GetElapsedTime(start), Is.LessThan(ConnectionCheck.TimeLimit + TimeSpan.FromSeconds(3)));
        Assert.That(result.IsFinished, Is.True);
        TestContext.Out.WriteLine(CheckReport.Write(result, CheckVerdicts.Decide(result), new Uri(address), null, DateTimeOffset.UtcNow));
        return (result, CheckVerdicts.Decide(result));
    }

    private static string ClosedPort()
    {
        using var server = new FakeGameServer(hasWeb: false, hasGame: false);
        return server.WebAddress;
    }

    // ---- Each fault ----

    [Test]
    public async Task EverythingAnswers()
    {
        using var server = new FakeGameServer();
        var (result, verdict) = await Check(server.Address);

        Assert.That(verdict, Is.EqualTo(CheckVerdict.AllAnswered));
        Assert.That(result.Port, Is.EqualTo(new PortResult(PortState.Answered, 1)));
        Assert.That(result.Files!.State, Is.EqualTo(FilesState.Answered));
        Assert.That(result.Line, Has.Property("Lost").Zero.And.Property("ThroughGamePort").False);
    }

    [Test]
    public async Task ADeadNameLookup()
    {
        var (result, verdict) = await Check("ss14://gantry-check.invalid");

        Assert.That(verdict, Is.EqualTo(CheckVerdict.ServerNameNotFound));
        Assert.That(result.Port, Is.Null, "Without an address nothing could be tested");
    }

    [Test]
    public async Task NoNameCanBeLookedUp()
    {
        var (_, verdict) = await Check("ss14://gantry-check.invalid", "https://account.invalid/", "https://hub.invalid/");
        Assert.That(verdict, Is.EqualTo(CheckVerdict.NoNames));

        (_, verdict) = await Check("ss14://gantry-check.invalid", "https://account.invalid/", "https://hub.invalid/", new NetworkResult(false, false));
        Assert.That(verdict, Is.EqualTo(CheckVerdict.NoNetwork));
    }

    [Test]
    public async Task NothingAnswersAtAll()
    {
        using var server = new FakeGameServer(hasWeb: false) { Refusal = null };
        var (_, verdict) = await Check(server.Address, ClosedPort(), ClosedPort());
        Assert.That(verdict, Is.EqualTo(CheckVerdict.NothingAnswers));
    }

    [Test]
    public async Task ASystemThatWronglySaysItIsOffline()
    {
        using var server = new FakeGameServer();
        var (_, verdict) = await Check(server.Address, network: new NetworkResult(false, false));
        Assert.That(verdict, Is.EqualTo(CheckVerdict.AllAnswered));
    }

    [Test]
    public async Task AClosedWebPortWithAnOpenGamePort()
    {
        using var server = new FakeGameServer(hasWeb: false);
        var (result, verdict) = await Check(server.Address);

        Assert.That(verdict, Is.EqualTo(CheckVerdict.WebSilent));
        Assert.That(result.Server!.State, Is.EqualTo(WebState.Refused));
        Assert.That(result.Files, Is.Null);
    }

    [Test]
    public async Task AWebPortThatNeverAnswers()
    {
        using var server = new FakeGameServer { AnswersWeb = false };
        var (result, verdict) = await Check(server.Address);

        Assert.That(verdict, Is.EqualTo(CheckVerdict.WebSilent));
        Assert.That(result.Server!.State, Is.EqualTo(WebState.TimedOut));
    }

    [Test]
    public async Task ASilentGamePort()
    {
        using var server = new FakeGameServer { Refusal = null };
        var (result, verdict) = await Check(server.Address);

        Assert.That(verdict, Is.EqualTo(CheckVerdict.PortSilent));
        Assert.That(result.Port, Is.EqualTo(new PortResult(PortState.Silent, 2)));
        Assert.That(server.Questions, Has.Count.EqualTo(2), "The server counts each one as a try");
    }

    [Test]
    public async Task AGamePortWhereNobodyListens()
    {
        using var server = new FakeGameServer(hasGame: false);
        var (_, verdict) = await Check(server.Address);
        Assert.That(verdict, Is.EqualTo(CheckVerdict.PortRefused));
    }

    [Test]
    public async Task AServerThatIsDown()
    {
        using var server = new FakeGameServer(hasWeb: false, hasGame: false);
        var (_, verdict) = await Check(server.Address);
        Assert.That(verdict, Is.EqualTo(CheckVerdict.ServerSilent));
    }

    [TestCase("Server full", CheckVerdict.ServerFull)]
    [TestCase("Too many connections from your network", CheckVerdict.TooManyFromNetwork)]
    [TestCase(TooManyTries, CheckVerdict.TooManyTries)]
    [TestCase("Something new", CheckVerdict.AllAnswered)]
    public async Task WhatTheServerSaysItselfCounts(string refusal, CheckVerdict expected)
    {
        using var server = new FakeGameServer { Refusal = refusal };
        var (result, verdict) = await Check(server.Address);

        Assert.That(verdict, Is.EqualTo(expected));
        Assert.That(result.Port!.WaitMinutes, Is.EqualTo(refusal == TooManyTries ? 7 : 0));
        Assert.That(server.Questions, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task AnAccountServiceThatIsDown()
    {
        using var server = new FakeGameServer();
        var (_, verdict) = await Check(server.Address, account: ClosedPort());
        Assert.That(verdict, Is.EqualTo(CheckVerdict.AccountSilent));

        using var broken = new FakeGameServer { Status = "503 Service Unavailable" };
        (var result, verdict) = await Check(server.Address, account: broken.WebAddress);
        Assert.That(verdict, Is.EqualTo(CheckVerdict.AccountSilent));
        Assert.That(result.Account, Has.Property("HttpStatus").EqualTo(503));
    }

    [Test]
    public async Task TheSecondAddressOfAServiceCounts()
    {
        using var server = new FakeGameServer();
        var check = new ConnectionCheck(new Uri(server.Address), _http, [ClosedPort(), _account.WebAddress], [_hub.WebAddress], () => new NetworkResult(true, false));
        var result = await check.RunAsync(null, CancellationToken.None);
        Assert.That(result.Account!.State, Is.EqualTo(WebState.Good));
    }

    [Test]
    public async Task ABlockedFileChannel()
    {
        using var server = new FakeGameServer { AnswersFiles = false };
        var (result, verdict) = await Check(server.Address);
        Assert.That(verdict, Is.EqualTo(CheckVerdict.FilesCutOff));
        Assert.That(result.Files!.State, Is.EqualTo(FilesState.CutOff));

        using var refused = new FakeGameServer { FilesStatus = "403 Forbidden" };
        (result, verdict) = await Check(refused.Address);
        Assert.That(verdict, Is.EqualTo(CheckVerdict.FilesCutOff));
        Assert.That(result.Files, Is.EqualTo(new FilesResult(FilesState.Refused, 403)));
    }

    [Test]
    public async Task AFileChannelSomewhereElseIsNoFault()
    {
        using var server = new FakeGameServer { FilesStatus = "404 Not Found" };
        var (result, verdict) = await Check(server.Address);
        Assert.That(verdict, Is.EqualTo(CheckVerdict.AllAnswered));
        Assert.That(result.Files!.State, Is.EqualTo(FilesState.NotThere));
    }

    [Test]
    public async Task ASlowLine()
    {
        using var server = new FakeGameServer { StatusDelay = TimeSpan.FromSeconds(1) };
        var (result, verdict) = await Check(server.Address);
        Assert.That(verdict, Is.EqualTo(CheckVerdict.BadLine));
        Assert.That(result.Line!.MedianMilliseconds, Is.InRange(900, 3000));
    }

    [Test]
    public async Task AWebServerWithoutAGameBehindIt()
    {
        using var server = new FakeGameServer { Status = "502 Bad Gateway", Refusal = null };
        var (_, verdict) = await Check(server.Address);
        Assert.That(verdict, Is.EqualTo(CheckVerdict.ServerError));
    }

    [Test]
    public async Task ALoginPageInPlaceOfTheServer()
    {
        using var server = new FakeGameServer { Info = "<html>Welcome to the hotel</html>", Refusal = null };
        var (_, verdict) = await Check(server.Address);
        Assert.That(verdict, Is.EqualTo(CheckVerdict.WrongAnswer));
    }

    // ---- The server's own connection test ----

    [Test]
    public async Task ALossyLineOverTheServersTest()
    {
        using var server = new FakeGameServer { HasEcho = true, LoseEvery = 4 };
        var (result, verdict) = await Check(server.Address);

        Assert.That(verdict, Is.EqualTo(CheckVerdict.BadLine));
        Assert.That(result.Line!.ThroughGamePort, Is.True);
        Assert.That(result.Line.Lost, Is.InRange(4, 6));
        Assert.That(server.Questions.Select(q => q[0]), Has.None.EqualTo(131), "It needs no try of a join");
        Assert.That(server.AnswerSizes, Has.All.LessThan(0), "An answer is never as long as its question");
    }

    [Test]
    public async Task AGoodLineOverTheServersTest()
    {
        using var server = new FakeGameServer { HasEcho = true };
        var (result, verdict) = await Check(server.Address);
        Assert.That(verdict, Is.EqualTo(CheckVerdict.AllAnswered));
        Assert.That(result.Line!.Lost, Is.Zero);
    }

    [Test]
    public async Task AServerThatIsBusy()
    {
        using var server = new FakeGameServer { HasEcho = true, BusyTenths = 95 };
        var (result, verdict) = await Check(server.Address);
        Assert.That(verdict, Is.EqualTo(CheckVerdict.ServerBusy));
        Assert.That(result.Port!.BusySeconds, Is.EqualTo(9.5));
    }

    [Test]
    public async Task OnlyAComparisonShowsThatTheKindOfTrafficGetsThrough()
    {
        using var server = new FakeGameServer { HasEcho = true, IsGamePortDead = true };
        var (result, verdict) = await Check(server.Address);
        Assert.That(verdict, Is.EqualTo(CheckVerdict.PortSilentOthersOpen));
        Assert.That(result.Port!.SecondPort, Is.True);
    }

    // ---- Rules ----

    [Test]
    public async Task ItCanBeCancelled()
    {
        using var server = new FakeGameServer { AnswersWeb = false, Refusal = null };
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        var check = new ConnectionCheck(new Uri(server.Address), _http, [_account.WebAddress], [_hub.WebAddress]);

        var start = Stopwatch.GetTimestamp();
        await Assert.CatchAsync<OperationCanceledException>(() => check.RunAsync(null, cancel.Token));
        Assert.That(Stopwatch.GetElapsedTime(start), Is.LessThan(TimeSpan.FromSeconds(3)));
    }

    [Test]
    public async Task WithoutTheServersWordForThePortSilenceSaysNothing()
    {
        // Its web port is another one, so 1212 is only a guess.
        using var server = new FakeGameServer(hasWeb: false, hasGame: false);
        var (result, _) = await Check(server.Address.Replace("ss14://", "ss14s://"));
        Assert.That(result.Port, Is.Null);
    }

    [Test]
    public void AWrongClockOnlyCountsIfItBrokeSomething()
    {
        var good = new WebResult(WebState.Good, 200, 50);
        var result = new CheckResult
        {
            ClockOff = TimeSpan.FromHours(-9), Account = good, Hub = good, Server = good,
            Port = new PortResult(PortState.Answered, 1), IsFinished = true
        };

        Assert.That(CheckVerdicts.Decide(result), Is.EqualTo(CheckVerdict.AllAnswered));
        Assert.That(CheckVerdicts.Decide(result with { Account = new WebResult(WebState.NoSecureConnection) }), Is.EqualTo(CheckVerdict.ClockWrong));
        Assert.That(
            CheckVerdicts.Decide(result with { ClockOff = TimeSpan.FromMinutes(2), Account = new WebResult(WebState.NoSecureConnection) }),
            Is.EqualTo(CheckVerdict.AccountSilent));
    }

    private static readonly WebResult Fine = new(WebState.Good, 200, 50);

    private static CheckResult Lines(RouterResult? router, LineResult? line) => new()
    {
        Account = Fine, Hub = Fine, Server = Fine, Port = new PortResult(PortState.Answered, 1), Router = router, Line = line, IsFinished = true
    };

    [Test]
    public void TheHomeTheRouteAndTheServerAreToldApart()
    {
        var goodRouter = new RouterResult(10, 0, 2, 6);
        var badLine = new LineResult(20, 6, 300, 900, true);
        var goodLine = new LineResult(20, 0, 40, 70, true);

        Assert.That(CheckVerdicts.Decide(Lines(goodRouter, goodLine)), Is.EqualTo(CheckVerdict.AllAnswered));
        Assert.That(CheckVerdicts.Decide(Lines(new RouterResult(10, 3, 5, 90), badLine)), Is.EqualTo(CheckVerdict.BadHome));
        Assert.That(CheckVerdicts.Decide(Lines(new RouterResult(10, 0, 140, 400), goodLine)), Is.EqualTo(CheckVerdict.BadHome));
        Assert.That(CheckVerdicts.Decide(Lines(goodRouter, badLine)), Is.EqualTo(CheckVerdict.BadRoute));

        // Routers that never answer say nothing.
        Assert.That(CheckVerdicts.Decide(Lines(new RouterResult(10, 10, 0, 0), badLine)), Is.EqualTo(CheckVerdict.BadLine));
        Assert.That(CheckVerdicts.Decide(Lines(null, badLine)), Is.EqualTo(CheckVerdict.BadLine));

        // What the server says about itself comes first.
        var busy = Lines(new RouterResult(10, 3, 5, 90), badLine) with { Port = new PortResult(PortState.Answered, 20, BusySeconds: 9) };
        Assert.That(CheckVerdicts.Decide(busy), Is.EqualTo(CheckVerdict.ServerBusy));
    }

    [Test]
    public void WhereTheTroubleIs()
    {
        const PlaceState fine = PlaceState.Fine, problem = PlaceState.Problem, unknown = PlaceState.Unknown;
        var goodRouter = new RouterResult(10, 0, 2, 6);
        var badRouter = new RouterResult(10, 3, 5, 90);
        var silentRouter = new RouterResult(10, 10, 0, 0);
        var badLine = new LineResult(20, 6, 300, 900, true);
        var goodLine = new LineResult(20, 0, 40, 70, true);
        var silent = new WebResult(WebState.TimedOut);

        Places(Lines(goodRouter, goodLine), fine, fine, fine);
        Places(Lines(silentRouter, goodLine), fine, fine, fine);
        Places(Lines(badRouter, badLine), problem, unknown, unknown);
        Places(Lines(goodRouter, badLine), fine, problem, unknown);
        Places(Lines(silentRouter, badLine), unknown, unknown, unknown);
        Places(Lines(goodRouter, goodLine) with { Port = new PortResult(PortState.Answered, 20, BusySeconds: 9) }, fine, fine, problem);
        Places(Lines(goodRouter, goodLine) with { Port = new PortResult(PortState.Silent, 2) }, fine, unknown, unknown);

        // One PC can't tell a server that is down from one it can't reach.
        Places(Lines(goodRouter, null) with { Server = silent, Port = new PortResult(PortState.Silent, 2) }, fine, unknown, unknown);
        Places(new CheckResult { Network = new NetworkResult(false, false), Account = silent, Hub = silent, Server = silent }, problem, unknown, unknown);

        static void Places(CheckResult result, PlaceState home, PlaceState way, PlaceState server)
            => Assert.That(CheckPlaces.Look(result), Is.EqualTo(new CheckPlaces(home, way, server)));
    }

    [Test]
    public void PingsAreSummedUp()
    {
        Assert.That(LocalNetwork.Summarize([3, null, 9, 1, 2]), Is.EqualTo(new RouterResult(5, 1, 3, 9)));
        Assert.That(LocalNetwork.Summarize([null, null]).HasAnswer, Is.False);
    }

    [Test]
    public async Task TheRouterIsPartOfTheResult()
    {
        using var server = new FakeGameServer();
        var router = new RouterResult(10, 0, 2, 6);
        var check = new ConnectionCheck(new Uri(server.Address), _http, [_account.WebAddress], [_hub.WebAddress],
            () => new NetworkResult(true, false, true), _ => Task.FromResult<RouterResult?>(router));
        var result = await check.RunAsync(null, CancellationToken.None);
        Assert.That(result.Router, Is.EqualTo(router));

        var report = CheckReport.Write(result, CheckVerdicts.Decide(result), new Uri(server.Address), null, DateTimeOffset.UtcNow, "K7Q2-9XWM");
        Assert.That(report, Does.Contain("Number: K7Q2-9XWM"));
        Assert.That(report, Does.Contain("Where: home Fine, way Fine, server Fine"));
        Assert.That(report, Does.Contain("connected over Wi-Fi, VPN no"));
        Assert.That(report, Does.Contain("Router: 10 of 10 answered, median 2 ms, slowest 6 ms"));
    }

    // ---- With and without a VPN ----

    private static PastCheck Past(bool hasVpn, CheckVerdict verdict, DateTimeOffset time, string server = "ss14s://a.test", LineResult? line = null)
        => new(new Uri(server), new CheckResult { Network = new NetworkResult(true, hasVpn), Line = line, IsFinished = true }, verdict, time, "N");

    [TestCase(CheckVerdict.PortSilent, CheckVerdict.AllAnswered, VpnEffect.OnlyWithoutWorks)]
    [TestCase(CheckVerdict.AllAnswered, CheckVerdict.PortSilent, VpnEffect.OnlyWithWorks)]
    [TestCase(CheckVerdict.PortSilent, CheckVerdict.PortSilent, VpnEffect.SameProblem)]
    [TestCase(CheckVerdict.PortSilent, CheckVerdict.BadLine, VpnEffect.OtherProblem)]
    [TestCase(CheckVerdict.AllAnswered, CheckVerdict.AllAnswered, VpnEffect.BothWork)]
    public void AVpnIsCompared(CheckVerdict with, CheckVerdict without, VpnEffect expected)
    {
        var now = DateTimeOffset.UnixEpoch;
        var past = new PastChecks(() => now);
        past.Note(Past(true, with, now));
        var comparison = past.Compare(Past(false, without, now));
        Assert.That(comparison!.Effect, Is.EqualTo(expected));
        Assert.That(comparison.Medians, Is.Null);

        // The other way around it says the same.
        past = new PastChecks(() => now);
        past.Note(Past(false, without, now));
        Assert.That(past.Compare(Past(true, with, now))!.Effect, Is.EqualTo(expected));
    }

    [Test]
    public void OnlyWhatFitsIsCompared()
    {
        var now = DateTimeOffset.UnixEpoch;
        var past = new PastChecks(() => now);
        var line = new LineResult(5, 0, 90, 120, false);
        past.Note(Past(true, CheckVerdict.AllAnswered, now, line: line));

        Assert.That(past.Compare(Past(true, CheckVerdict.AllAnswered, now)), Is.Null, "Both with a VPN");
        Assert.That(past.Compare(Past(false, CheckVerdict.AllAnswered, now, "ss14s://b.test")), Is.Null, "Another server");
        Assert.That(past.Compare(Past(false, CheckVerdict.AllAnswered, now, line: line with { MedianMilliseconds = 40 }))!.Medians, Is.EqualTo((90, 40)));
        Assert.That(past.Compare(Past(false, CheckVerdict.AllAnswered, now, line: line with { ThroughGamePort = true }))!.Medians, Is.Null);

        now += TimeSpan.FromMinutes(31);
        Assert.That(past.Compare(Past(false, CheckVerdict.AllAnswered, now)), Is.Null, "Too long ago");
    }

    [Test]
    public void WhatWasNotTestedIsNotCalledFine()
    {
        var good = new WebResult(WebState.Good, 200, 50);
        Assert.That(CheckVerdicts.Decide(new CheckResult { IsFinished = true }), Is.EqualTo(CheckVerdict.Unclear));
        Assert.That(CheckVerdicts.Decide(new CheckResult { Account = good, Hub = good, Server = good, IsFinished = true }), Is.EqualTo(CheckVerdict.Unclear));
    }

    [TestCase(NetworkInterfaceType.Ethernet, "Ethernet", "Realtek PCIe GbE Family Controller", false)]
    [TestCase(NetworkInterfaceType.Tunnel, "Teredo", "Teredo Tunneling Pseudo-Interface", false)]
    [TestCase(NetworkInterfaceType.Ppp, "Work", "Work", true)]
    [TestCase((NetworkInterfaceType)53, "home", "WireGuard Tunnel", true)]
    [TestCase(NetworkInterfaceType.Ethernet, "Ethernet 3", "TAP-Windows Adapter V9", true)]
    public void VpnsAreRecognized(NetworkInterfaceType type, string name, string description, bool expected)
    {
        Assert.That(LocalNetwork.LooksLikeVpn(type, name, description), Is.EqualTo(expected));
    }

    [Test]
    public void TheSameServerIsCheckedOnceAMinute()
    {
        var now = DateTimeOffset.UnixEpoch;
        var pacing = new CheckPacing(() => now);
        var server = new Uri("ss14://play.example.org");
        Assert.That(pacing.GetWait(server), Is.EqualTo(TimeSpan.Zero));

        pacing.Note(server);
        now += TimeSpan.FromSeconds(40);
        Assert.That(pacing.GetWait(new Uri("ss14://PLAY.example.org/")), Is.EqualTo(TimeSpan.FromSeconds(20)));
        Assert.That(pacing.GetWait(new Uri("ss14://other.example.org")), Is.EqualTo(TimeSpan.Zero));

        now += TimeSpan.FromSeconds(20);
        Assert.That(pacing.GetWait(server), Is.EqualTo(TimeSpan.Zero));
    }

    // ---- What is copied ----

    [Test]
    public async Task TheReportHoldsNothingAboutThePlayer()
    {
        using var server = new FakeGameServer { Refusal = "Hello Juno at 203.0.113.7" };
        var (result, verdict) = await Check(server.Address);
        var report = CheckReport.Write(result, verdict, new Uri(server.Address), ErrorCodes.NetTimeout, DateTimeOffset.UtcNow);

        Assert.That(report, Does.Contain("Failed join: SS14L-NET-006"));
        Assert.That(report, Does.Contain("Server: given as a number"));
        foreach (var secret in new[] { "127.0.0.1", "203.0.113", "Juno", Environment.UserName, Environment.MachineName })
        {
            Assert.That(report, Does.Not.Contain(secret).IgnoreCase);
        }
    }

    [TestCase("ss14s://play.example.org/server", "ss14s://play.example.org")]
    [TestCase("ss14://play.example.org:1213", "ss14://play.example.org:1213")]
    [TestCase("ss14://192.0.2.4", "given as a number")]
    [TestCase("ss14://[2001:db8::1]:1212", "given as a number")]
    [TestCase("ss14://junos-pc", "in a local network")]
    [TestCase("ss14://junos-pc.local", "in a local network")]
    public void OnlyAPublicServerNameIsCopied(string address, string expected)
    {
        Assert.That(CheckReport.GetServer(new Uri(address)), Is.EqualTo(expected));
    }

    [Test]
    public async Task TheServerGetsTheNumberOfTheCheck()
    {
        using var server = new FakeGameServer();
        var check = new ConnectionCheck(new Uri(server.Address), _http, [_account.WebAddress], [_hub.WebAddress],
            () => new NetworkResult(true, false, true), number: "K7Q2-9XWM");
        await check.RunAsync(null, CancellationToken.None);

        // The name of the game with its length, eight bytes, and four of the time.
        var payload = GamePortProbe.GetPayload(server.Questions.Single(q => q[0] == 131), 131);
        Assert.That(Encoding.ASCII.GetString(payload.Slice(1 + payload[0], 8)), Is.EqualTo("K7Q29XWM"));
    }

    [Test]
    public void TheQuestionIsAtLeastAsLongAsTheUsualAnswer()
    {
        var answer = GamePortProbe.MakePacket(135, Encoding.UTF8.GetBytes("x" + FakeGameServer.WrongGame));
        Assert.That(GamePortProbe.MakeQuestion(), Has.Length.GreaterThanOrEqualTo(answer.Length));
    }

    /// <summary>Only for checks/connection.py, which runs it against a real server and breaks the way to it.</summary>
    [Test]
    [Explicit]
    public async Task AgainstARealServer()
    {
        var address = Environment.GetEnvironmentVariable("GANTRY_CHECK_SERVER")!;
        var (_, verdict) = await Check(address);
        TestContext.Progress.WriteLine($"VERDICT={verdict}");
        Assert.That(verdict.ToString(), Is.EqualTo(Environment.GetEnvironmentVariable("GANTRY_CHECK_EXPECTED")));
    }
}
