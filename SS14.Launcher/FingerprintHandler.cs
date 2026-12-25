// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace SS14.Launcher;

/// <summary>
/// Sends the launcher's fingerprint, a random ID of this installation, to the official services and to nobody else.
/// </summary>
/// <remarks>
/// .NET keeps such a header when it follows a redirect, even to another host. So requests with the header go through a
/// handler that doesn't follow redirects, and this class follows them itself.
/// </remarks>
public sealed class FingerprintHandler : HttpMessageHandler
{
    public const string HeaderName = "SS14-Launcher-Fingerprint";

    private const int MaxRedirects = 10;

    // Exact names. Game servers, added hubs, download servers and our own addresses don't belong here.
    private static readonly string[] OfficialHosts =
    [
        "auth.spacestation14.com",
        "auth.fallback.spacestation14.com",
        "hub.spacestation14.com",
        "hub.fallback.spacestation14.com",
        "robust-builds.cdn.spacestation14.com",
        "robust-builds.fallback.cdn.spacestation14.com",
    ];

    private readonly string _fingerprint;
    private readonly Func<Uri, bool> _isOfficial;
    private readonly HttpMessageInvoker _official;
    private readonly HttpMessageInvoker _others;

    /// <param name="fingerprint">The ID to send.</param>
    /// <param name="isOfficial">Which addresses get it.</param>
    /// <param name="official">Sends the requests with the header. Must not follow redirects.</param>
    /// <param name="others">Sends all other requests.</param>
    internal FingerprintHandler(Guid fingerprint, Func<Uri, bool> isOfficial, HttpMessageHandler official, HttpMessageHandler others)
    {
        _fingerprint = fingerprint.ToString();
        _isOfficial = isOfficial;
        _official = new HttpMessageInvoker(official);
        _others = new HttpMessageInvoker(others);
    }

    public static HttpClient CreateHttpClient(Guid fingerprint)
    {
        return new HttpClient(new FingerprintHandler(
            fingerprint,
            IsOfficial,
            HappyEyeballsHttp.CreateHandler(autoRedirect: false),
            HappyEyeballsHttp.CreateHandler(autoRedirect: true)));
    }

    public static bool IsOfficial(Uri uri)
    {
        return uri.Scheme == Uri.UriSchemeHttps && OfficialHosts.Contains(uri.IdnHost, StringComparer.OrdinalIgnoreCase);
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        for (var redirects = 0; ; redirects++)
        {
            request.Headers.Remove(HeaderName);

            if (!_isOfficial(request.RequestUri!))
                return await _others.SendAsync(request, cancellationToken).ConfigureAwait(false);

            request.Headers.Add(HeaderName, _fingerprint);
            var response = await _official.SendAsync(request, cancellationToken).ConfigureAwait(false);

            if (redirects >= MaxRedirects || GetRedirect(request, response) is not { } target)
                return response;

            response.Dispose();
            request = CopyFor(request, target);
        }
    }

    private static Uri? GetRedirect(HttpRequestMessage request, HttpResponseMessage response)
    {
        // Anything else carries a login or a token, which must not travel on to an address the answer names.
        if (request.Method != HttpMethod.Get && request.Method != HttpMethod.Head)
            return null;

        if (response.StatusCode is not (HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect))
        {
            return null;
        }

        if (response.Headers.Location is not { } location)
            return null;

        var target = new Uri(request.RequestUri!, location);

        // Like .NET, never from https to http.
        return target.Scheme == Uri.UriSchemeHttps || target.Scheme == request.RequestUri!.Scheme ? target : null;
    }

    private static HttpRequestMessage CopyFor(HttpRequestMessage request, Uri target)
    {
        var copy = new HttpRequestMessage(request.Method, target)
        {
            Version = request.Version,
            VersionPolicy = request.VersionPolicy
        };

        foreach (var (name, values) in request.Headers)
        {
            // Like .NET, a redirect loses the authorization. The host belongs to the old address.
            if (!name.Equals("Authorization", StringComparison.OrdinalIgnoreCase) && !name.Equals("Host", StringComparison.OrdinalIgnoreCase))
                copy.Headers.TryAddWithoutValidation(name, values);
        }

        return copy;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _official.Dispose();
            _others.Dispose();
        }

        base.Dispose(disposing);
    }
}
