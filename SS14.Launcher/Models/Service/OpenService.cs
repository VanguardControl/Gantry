// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using SS14.Launcher.Models.Alerts;
using SS14.Launcher.Utility;

namespace SS14.Launcher.Models.Service;

/// <summary>
/// Talks to the open service of SERVICE.md. There is none yet, so <see cref="Create"/> returns null and nothing is ever asked or sent.
/// </summary>
public sealed class OpenService : IDisposable
{
    internal const int MaxAnswer = 64 * 1024;
    internal const int MaxReport = 32_000;
    private const int MaxMessages = 20;
    private const int MaxServers = 50;
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan LongestWait = TimeSpan.FromDays(1);

    private readonly HttpClient _http;
    private readonly Uri _address;

    /// <param name="address">Where the service is, with a slash at the end.</param>
    /// <param name="handler">Tests replace this.</param>
    internal OpenService(Uri address, HttpMessageHandler? handler = null)
    {
        _address = address;

        // A client of its own: without cookies, without the fingerprint that the official services get, and without redirects.
        _http = new HttpClient(handler ?? new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = Limit, MaxResponseContentBufferSize = MaxAnswer };
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Gantry", LauncherVersion.Version?.ToString(3)));
    }

    /// <summary>Null as long as this build has no address, or one without HTTPS.</summary>
    public static OpenService? Create(string address)
        => !ConfigConstants.IsPlaceholder(address) && Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
            ? new OpenService(uri)
            : null;

    public void Dispose() => _http.Dispose();

    // ---- Asking ----

    /// <summary>The messages that are still valid. Null if the service didn't answer as it should.</summary>
    public async Task<IReadOnlyList<StaffMessage>?> GetMessagesAsync(DateTimeOffset now, CancellationToken cancel = default)
    {
        var answer = await GetAsync<StaffMessages>("v1/messages", cancel);
        return answer?.Messages?
            .OfType<StaffMessage>()
            .Where(m => !string.IsNullOrWhiteSpace(m.Id) && !string.IsNullOrWhiteSpace(m.Title) && !string.IsNullOrWhiteSpace(m.Text))
            .Where(m => m.Expires is not { } expires || expires > now)
            .Take(MaxMessages)
            .Select(m => m with
            {
                Title = DesktopAlerts.Clean(m.Title, 100),
                Text = CleanText(m.Text, 2000),
                Link = Uri.TryCreate(m.Link, UriKind.Absolute, out var link) && link.Scheme == Uri.UriSchemeHttps ? link.AbsoluteUri : null
            })
            .ToList();
    }

    /// <summary>What is known about the servers. Null if the service didn't answer as it should.</summary>
    public async Task<IReadOnlyList<KnownServer>?> GetStatusAsync(CancellationToken cancel = default)
    {
        var answer = await GetAsync<RawServers>("v1/status", cancel);
        if (answer?.Servers == null)
            return null;

        var servers = new List<KnownServer>();
        foreach (var server in answer.Servers.OfType<RawServer>().Take(MaxServers))
        {
            if (!UriHelper.TryParseSs14Uri(server.Address ?? "", out var address))
                continue;

            var state = server.State switch
            {
                "up" => KnownState.Up,
                "down" => KnownState.Down,
                "planned" => KnownState.Planned,
                _ => KnownState.Unknown
            };
            var planned = server.Planned is { } p && p.Until > p.From ? p : null;
            servers.Add(new KnownServer(address, state, server.Since, DesktopAlerts.Clean(server.Note ?? "", 300), planned));
        }

        return servers;
    }

    private async Task<T?> GetAsync<T>(string path, CancellationToken cancel) where T : class
    {
        try
        {
            using var response = await _http.GetAsync(new Uri(_address, path), cancel);
            if (response.StatusCode == HttpStatusCode.OK)
                return await response.Content.ReadFromJsonAsync<T>(cancel);

            Log.Warning("The service answered {Path} with {Status}", path, (int)response.StatusCode);
        }
        catch (Exception e) when (IsFailure(e, cancel))
        {
            Log.Warning("The service can't be asked for {Path}: {Reason}", path, e.Message);
        }

        return null;
    }

    private static bool IsFailure(Exception e, CancellationToken cancel) => e switch
    {
        OperationCanceledException => !cancel.IsCancellationRequested,
        HttpRequestException or IOException or JsonException or NotSupportedException or InvalidOperationException => true,
        _ => false
    };

    // Lines stay lines, and everything else that can't be seen goes.
    private static string CleanText(string text, int length)
    {
        var clean = string.Concat(text.ReplaceLineEndings("\n").Where(c => c == '\n' || !char.IsControl(c))).Trim();
        return clean.Length <= length ? clean : clean[..(char.IsHighSurrogate(clean[length - 2]) ? length - 2 : length - 1)] + "…";
    }

    // ---- Sending ----

    /// <summary>
    /// Sends a report. Only call this after the player has read exactly this text and pressed "Send".
    /// </summary>
    public async Task<SendResult> SendAsync(string number, ReportKind kind, string text, CancellationToken cancel = default)
    {
        if (text.Length > MaxReport)
            return new SendResult(SendOutcome.TooLong);

        var report = new RawReport(number, kind.ToString().ToLowerInvariant(), LauncherVersion.Version?.ToString(3) ?? "", text);
        try
        {
            using var response = await _http.PostAsJsonAsync(new Uri(_address, "v1/reports"), report, cancel);
            switch ((int)response.StatusCode)
            {
                case 201:
                    var sent = await response.Content.ReadFromJsonAsync<SentReport>(cancel);
                    return new SendResult(SendOutcome.Sent, sent is { Id.Length: > 0, DeleteKey.Length: > 0 } ? sent : null);
                case 409:
                    return new SendResult(SendOutcome.AlreadyThere);
                case 413:
                    return new SendResult(SendOutcome.TooLong);
                case 429:
                    return new SendResult(SendOutcome.Wait, Wait: ReadWait(response));
                case >= 400 and < 500:
                    return new SendResult(SendOutcome.Refused);
                default:
                    return new SendResult(SendOutcome.Failed);
            }
        }
        catch (Exception e) when (IsFailure(e, cancel))
        {
            Log.Warning("The report can't be sent: {Reason}", e.Message);
            return new SendResult(SendOutcome.Failed);
        }
    }

    private static TimeSpan ReadWait(HttpResponseMessage response)
    {
        var wait = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromMinutes(10);
        return wait > LongestWait ? LongestWait : wait;
    }

    /// <summary>Deletes a report that was sent. False if the service couldn't be reached. One that isn't there any more counts as deleted.</summary>
    public async Task<bool> DeleteAsync(SentReport report, CancellationToken cancel = default)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Delete, new Uri(_address, $"v1/reports/{Uri.EscapeDataString(report.Id)}"));
            request.Headers.Add("X-Delete-Key", report.DeleteKey);
            using var response = await _http.SendAsync(request, cancel);
            return response.StatusCode is HttpStatusCode.NoContent or HttpStatusCode.NotFound;
        }
        catch (Exception e) when (IsFailure(e, cancel) || e is FormatException)
        {
            Log.Warning("The report can't be deleted: {Reason}", e.Message);
            return false;
        }
    }
}
