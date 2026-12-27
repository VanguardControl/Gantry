// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using SS14.Launcher.Errors;
using SS14.Launcher.Models.Reports;

namespace SS14.Launcher.Models.Checks;

/// <summary>
/// Tests the way to a server step by step. It contacts the server, the account service, the official server list
/// and the player's own router, and nobody else.
/// </summary>
public sealed class ConnectionCheck
{
    /// <summary>Whatever isn't done by then counts as not tested.</summary>
    public static readonly TimeSpan TimeLimit = TimeSpan.FromSeconds(20);

    private static readonly TimeSpan WebTimeout = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan NameTimeout = TimeSpan.FromSeconds(5);

    // The usual path of the channel for files. The server only tells the game after the login where it really is.
    private const string FilesPath = "rt_transfer_init";
    private const int LineQuestions = 5;
    private const int MaxInfoSize = 1024 * 1024;

    private readonly Uri _server;
    private readonly HttpClient _http;
    private readonly IReadOnlyList<string> _accountUrls;
    private readonly IReadOnlyList<string> _hubUrls;
    private readonly Func<NetworkResult> _lookAtNetwork;
    private readonly Func<CancellationToken, Task<RouterResult?>>? _askRouter;
    private readonly byte[]? _identifier;

    private readonly Lock _lock = new();
    private CheckResult _result = new();
    private Action<CheckResult>? _changed;

    /// <param name="server">The server's ss14:// or ss14s:// address.</param>
    /// <param name="http">Sends the requests.</param>
    /// <param name="accountUrls">The account service, and where else it can be reached.</param>
    /// <param name="hubUrls">The same for the official server list.</param>
    /// <param name="lookAtNetwork">Tests replace this.</param>
    /// <param name="askRouter">Tests the way to the player's router. Null in tests that don't need it.</param>
    public ConnectionCheck(
        Uri server,
        HttpClient http,
        IReadOnlyList<string> accountUrls,
        IReadOnlyList<string> hubUrls,
        Func<NetworkResult>? lookAtNetwork = null,
        Func<CancellationToken, Task<RouterResult?>>? askRouter = null,
        string? number = null)
    {
        _server = server;
        _http = http;
        _accountUrls = accountUrls;
        _hubUrls = hubUrls;
        _lookAtNetwork = lookAtNetwork ?? LocalNetwork.Look;
        _askRouter = askRouter;
        _identifier = number == null ? null : JoinNumber.ToIdentifier(number);
    }

    /// <summary>The check that players run.</summary>
    /// <param name="number">The number of the check, which goes to the server's game port too.</param>
    public static ConnectionCheck Create(Uri server, HttpClient http, string number)
        => new(server, http, ConfigConstants.AuthUrl.Urls, ConfigConstants.DefaultHubUrls[0].Urls, askRouter: LocalNetwork.AskRouterAsync, number: number);

    /// <param name="changed">Gets every intermediate result, from any thread.</param>
    /// <param name="cancel">Stops the check. Then this throws.</param>
    public async Task<CheckResult> RunAsync(Action<CheckResult>? changed, CancellationToken cancel)
    {
        _changed = changed;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TimeLimit);

        Update(r => r with { Network = _lookAtNetwork() });

        await Task.WhenAll(
            Step("account service", async () =>
            {
                var result = await AskWebAsync(_accountUrls, limit.Token);
                Update(r => r with { Account = result });
            }),
            Step("server list", async () =>
            {
                var result = await AskWebAsync(_hubUrls, limit.Token);
                Update(r => r with { Hub = result });
            }),
            Step("router", async () =>
            {
                if (_askRouter != null && await _askRouter(limit.Token) is { } result)
                    Update(r => r with { Router = result });
            }),
            Step("server", () => TestServerAsync(limit.Token)));

        cancel.ThrowIfCancellationRequested();
        Update(r => r with { IsFinished = true });
        return _result;

        async Task Step(string name, Func<Task> test)
        {
            try
            {
                await Task.Run(test, CancellationToken.None);
            }
            catch (OperationCanceledException) when (limit.IsCancellationRequested)
            {
                // Out of time, or the player has seen enough.
            }
            catch (Exception e)
            {
                // One broken test must not cost the others.
                Log.Warning(e, "The connection check couldn't finish the test of the {Step}", name);
            }
        }
    }

    private void Update(Func<CheckResult, CheckResult> change)
    {
        lock (_lock)
        {
            _result = change(_result);
            _changed?.Invoke(_result);
        }
    }

    private void NoteTime(HttpResponseMessage response)
    {
        if (response.Headers.Date is { } date)
            Update(r => r with { ClockOff = DateTimeOffset.UtcNow - date });
    }

    // ---- Web ----

    /// <summary>Asks one address after the other until one answers. What the answer says doesn't matter here.</summary>
    private async Task<WebResult> AskWebAsync(IReadOnlyList<string> urls, CancellationToken cancel)
    {
        var last = new WebResult(WebState.Failed);
        foreach (var url in urls)
        {
            last = await TryWebAsync(url, (response, ms, _) => Task.FromResult(
                (int)response.StatusCode >= 500
                    ? new WebResult(WebState.HttpError, (int)response.StatusCode, ms)
                    : new WebResult(WebState.Good, (int)response.StatusCode, ms)), cancel);

            if (last.State == WebState.Good)
                break;
        }

        return last;
    }

    private async Task<WebResult> TryWebAsync(string url, Func<HttpResponseMessage, int, CancellationToken, Task<WebResult>> read, CancellationToken cancel)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(WebTimeout);
        var start = Stopwatch.GetTimestamp();
        try
        {
            using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            NoteTime(response);
            return await read(response, Since(start), timeout.Token);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            return new WebResult(WebState.TimedOut);
        }
        catch (Exception e) when (e is HttpRequestException or IOException)
        {
            return new WebResult(Classify(e));
        }
    }

    internal static WebState Classify(Exception exception)
    {
        for (var e = exception; e != null; e = e.InnerException)
        {
            if (e is SocketException { SocketErrorCode: SocketError.ConnectionRefused })
                return WebState.Refused;
        }

        if (exception is HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError })
            return WebState.NameNotFound;

        var code = ErrorClassifier.ClassifyPrecisely(exception);
        return code == ErrorCodes.NetDnsFailed ? WebState.NameNotFound
            : code == ErrorCodes.NetTls ? WebState.NoSecureConnection
            : code == ErrorCodes.NetTimeout ? WebState.TimedOut
            : WebState.Failed;
    }

    private static int Since(long start) => (int)Stopwatch.GetElapsedTime(start).TotalMilliseconds;

    // ---- The server ----

    private async Task TestServerAsync(CancellationToken cancel)
    {
        var addresses = await LookUpAsync(_server.DnsSafeHost, isServer: true, cancel);
        if (addresses.Count == 0)
            return;

        ServerInfo? info = null;
        var web = await TryWebAsync(UriHelper.GetServerInfoAddress(_server).ToString(), async (response, ms, token) =>
        {
            if (!response.IsSuccessStatusCode)
                return new WebResult(WebState.HttpError, (int)response.StatusCode, ms);

            info = await ReadInfoAsync(response, token);
            return new WebResult(info == null ? WebState.WrongAnswer : WebState.Good, (int)response.StatusCode, ms);
        }, cancel);
        Update(r => r with { Server = web });

        var offer = info == null ? null : EchoOffer.Read(info.Lupine);
        var tests = new List<Task> { TestPortAsync(info, addresses, offer, cancel) };
        if (web.State == WebState.Good)
        {
            tests.Add(TestFilesAsync(cancel));
            if (offer == null)
                tests.Add(TestLineOverWebAsync(cancel));
        }

        await Task.WhenAll(tests);
    }

    private static async Task<ServerInfo?> ReadInfoAsync(HttpResponseMessage response, CancellationToken cancel)
    {
        if (response.Content.Headers.ContentLength > MaxInfoSize)
            return null;

        try
        {
            var info = await response.Content.ReadFromJsonAsync<ServerInfo>(cancel);
            return info is { BuildInformation: not null } or { AuthInformation: not null } ? info : null;
        }
        catch (Exception e) when (e is JsonException or NotSupportedException)
        {
            return null;
        }
    }

    private async Task<List<IPAddress>> LookUpAsync(string host, bool isServer, CancellationToken cancel)
    {
        var state = NameState.NotNeeded;
        List<IPAddress> addresses = [];
        if (IPAddress.TryParse(host, out var literal))
        {
            addresses.Add(literal);
        }
        else
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(NameTimeout);
            try
            {
                addresses.AddRange(await Dns.GetHostAddressesAsync(host, timeout.Token).WaitAsync(timeout.Token));
            }
            catch (Exception e) when (e is SocketException || (e is OperationCanceledException && !cancel.IsCancellationRequested))
            {
                Log.Information("The connection check couldn't look up the server's name: {Reason}", e.GetType().Name);
            }

            state = addresses.Count > 0 ? NameState.Found : NameState.NotFound;
        }

        if (isServer)
        {
            var result = new NameResult(
                state,
                addresses.Any(a => a.AddressFamily == AddressFamily.InterNetwork),
                addresses.Any(a => a.AddressFamily == AddressFamily.InterNetworkV6));
            Update(r => r with { Name = result });
        }

        return addresses;
    }

    private async Task TestPortAsync(ServerInfo? info, List<IPAddress> addresses, EchoOffer? offer, CancellationToken cancel)
    {
        var api = UriHelper.GetServerInfoAddress(_server);

        // Only a server without a web port of its own uses the same number for both.
        var isGuess = info == null && _server.Scheme == UriHelper.SchemeSs14s;
        var port = isGuess ? Global.DefaultServerPort : api.Port;

        if (!string.IsNullOrEmpty(info?.ConnectAddress))
        {
            if (!Uri.TryCreate(info.ConnectAddress, UriKind.Absolute, out var connect) || connect.Port <= 0)
                return;

            port = connect.Port;
            if (!connect.DnsSafeHost.Equals(_server.DnsSafeHost, StringComparison.OrdinalIgnoreCase))
                addresses = await LookUpAsync(connect.DnsSafeHost, isServer: false, cancel);
        }

        // The game tries one address of each kind too.
        var targets = addresses.DistinctBy(a => a.AddressFamily).Select(a => new IPEndPoint(a, port)).ToList();
        if (targets.Count == 0)
            return;

        if (offer != null && await TestWithEchoAsync(targets, cancel))
            return;

        var answers = await Task.WhenAll(targets.Select(t => GamePortProbe.AskAsync(t, cancel, _identifier)));
        var best = answers.FirstOrDefault(a => a.HasAnswer)
                   ?? answers.FirstOrDefault(a => a.State == PortState.Refused)
                   ?? answers[0] with { Questions = answers.Max(a => a.Questions) };

        // We don't know the port, so silence says nothing.
        if (isGuess && !best.HasAnswer)
            return;

        if (!best.HasAnswer && offer?.SecondPort is { } second)
            best = best with { SecondPort = await AnswersHelloAsync(targets, second, cancel) };

        Update(r => r with { Port = best });
    }

    private static async Task<bool> AnswersHelloAsync(List<IPEndPoint> targets, int port, CancellationToken cancel)
    {
        var answers = await Task.WhenAll(targets.Select(t => EchoProbe.AskAsync(new IPEndPoint(t.Address, port), onlyHello: true, cancel)));
        return answers.Any(a => a != null);
    }

    private async Task<bool> TestWithEchoAsync(List<IPEndPoint> targets, CancellationToken cancel)
    {
        var answers = await Task.WhenAll(targets.Select(t => EchoProbe.AskAsync(t, onlyHello: false, cancel)));
        if (answers.FirstOrDefault(a => a != null) is not { } echo)
            return false;

        var line = MakeLine(echo.Milliseconds, echo.Count, throughGamePort: true);
        Update(r => r with { Port = new PortResult(PortState.Answered, echo.Count, BusySeconds: echo.BusySeconds), Line = line });
        return true;
    }

    private async Task TestLineOverWebAsync(CancellationToken cancel)
    {
        var url = UriHelper.GetServerStatusAddress(_server).ToString();
        var times = new List<int>();
        for (var i = 0; i < LineQuestions; i++)
        {
            var answer = await TryWebAsync(url, async (response, ms, token) =>
            {
                await response.Content.LoadIntoBufferAsync(MaxInfoSize, token);
                return new WebResult(WebState.Good, Milliseconds: ms);
            }, cancel);

            if (answer.State != WebState.Good)
            {
                // Two that hang would use up the time for everything else.
                if (i + 1 - times.Count >= 2)
                {
                    Update(r => r with { Line = MakeLine(times, i + 1, throughGamePort: false) });
                    return;
                }

                continue;
            }

            times.Add(answer.Milliseconds);
        }

        Update(r => r with { Line = MakeLine(times, LineQuestions, throughGamePort: false) });
    }

    private static LineResult MakeLine(List<int> times, int count, bool throughGamePort)
    {
        var sorted = times.Order().ToList();
        return new LineResult(
            count,
            count - sorted.Count,
            sorted.Count == 0 ? 0 : sorted[sorted.Count / 2],
            sorted.Count == 0 ? 0 : sorted[^1],
            throughGamePort);
    }

    /// <summary>
    /// Asks for the channel for files without a login. A server turns that down, which shows that the request got there.
    /// </summary>
    private async Task TestFilesAsync(CancellationToken cancel)
    {
        var api = new UriBuilder(new Uri(UriHelper.GetServerApiAddress(_server), FilesPath));
        api.Scheme = api.Scheme == Uri.UriSchemeHttps ? "wss" : "ws";

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(WebTimeout);
        using var socket = new ClientWebSocket();
        socket.Options.CollectHttpResponseDetails = true;

        FilesResult result;
        try
        {
            await socket.ConnectAsync(api.Uri, timeout.Token);
            result = new FilesResult(FilesState.Answered, 101);
        }
        catch (Exception e) when (e is WebSocketException || (e is OperationCanceledException && !cancel.IsCancellationRequested))
        {
            var status = (int)socket.HttpStatusCode;
            result = status switch
            {
                0 => new FilesResult(FilesState.CutOff),
                400 or 401 => new FilesResult(FilesState.Answered, status),
                404 => new FilesResult(FilesState.NotThere, status),
                _ => new FilesResult(FilesState.Refused, status)
            };
        }

        Update(r => r with { Files = result });
    }
}
