// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Net.NetworkInformation;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using Serilog;
using Splat;
using SS14.Launcher.Api;
using SS14.Launcher.Localization;
using SS14.Launcher.Models.Checks;
using SS14.Launcher.Models.ServerStatus;
using SS14.Launcher.Utility;

namespace SS14.Launcher.ViewModels;

/// <summary>
/// The server that Home shows and that the Play button joins.
/// </summary>
public sealed class HomeServerViewModel : ViewModelBase
{
    // Going back and forth between the tabs asks no more often than this.
    private static readonly TimeSpan ShortestPause = TimeSpan.FromSeconds(4);

    private readonly LocalizationManager _loc = LocalizationManager.Instance;
    private readonly HttpClient _http = Locator.Current.GetRequiredService<HttpClient>();
    private readonly Func<bool> _isShown;
    private readonly Func<bool> _isMinimized;
    private readonly AlertsViewModel? _alerts;
    private readonly DispatcherTimer _timer;

    private string _address;

    // The last answer. It stays up while the next one is on its way, so nothing flickers.
    private ServerStatusData? _status;
    private ServerWatch _watch = MakeWatch();
    private string? _lastCheck;
    private bool _refreshing;
    private DateTimeOffset _lastAsked;

    /// <param name="address">The server's ss14:// or ss14s:// address.</param>
    /// <param name="isShown">Whether the player can see the state. Nothing is asked while they can't, unless they want an alert.</param>
    /// <param name="isMinimized">Whether the window is minimized. Then the questions are rare.</param>
    /// <param name="alerts">Gets the news. Null in tests that don't need it.</param>
    public HomeServerViewModel(string address, Func<bool> isShown, Func<bool> isMinimized, AlertsViewModel? alerts = null)
    {
        _address = address;
        _isShown = isShown;
        _isMinimized = isMinimized;
        _alerts = alerts;
        _timer = new DispatcherTimer(TimeSpan.FromMinutes(1), DispatcherPriority.Background, (_, _) =>
        {
            if (_isShown() || _alerts?.WaitsForServer == true)
                Refresh();
        });
    }

    private static ServerWatch MakeWatch() => new(() => DateTimeOffset.Now, Random.Shared.NextDouble);

    public string Address
    {
        get => _address;
        internal set
        {
            _address = value;
            _status = null;
            _watch = MakeWatch();
            _lastCheck = null;
            _lastAsked = default;
            OnPropertyChanged(string.Empty);
        }
    }

    /// <summary>False as long as the address is a placeholder.</summary>
    public bool IsSet => !ConfigConstants.IsPlaceholder(_address);

    public string Name => string.IsNullOrWhiteSpace(_status?.Name) ? _loc.GetString("gantry-home-server") : _status.Name;

    public bool IsOnline => _watch.State == WatchState.Online;
    public bool IsOffline => _watch.State == WatchState.Silent;
    public bool IsUnknown => _watch.State == WatchState.Unknown;

    public string UnknownText => _loc.GetString(IsSet ? "gantry-home-checking" : "gantry-home-not-set");

    public string PlayersText => _status switch
    {
        null => "",
        { SoftMaxPlayerCount: 0 } => _loc.GetString("gantry-home-players", ("players", _status.PlayerCount)),
        _ => _loc.GetString("gantry-home-players-of", ("players", _status.PlayerCount), ("max", _status.SoftMaxPlayerCount))
    };

    public string ShiftText
    {
        get
        {
            if (_status is not { RoundStatus: GameRoundStatus.InRound, RoundStartTime: { } start })
                return _status?.RoundStatus == GameRoundStatus.InLobby ? _loc.GetString("gantry-home-lobby") : "";

            var time = DateTime.UtcNow - start.ToUniversalTime();
            if (time < TimeSpan.Zero)
                time = TimeSpan.Zero;

            return _loc.GetString("gantry-home-shift", ("hours", (int) time.TotalHours), ("minutes", time.Minutes));
        }
    }

    // ---- While the server is silent, and just after that ----

    /// <summary>Why there is no answer, as far as the last question showed it.</summary>
    public string OfflineReason
    {
        get
        {
            if (_watch.Reason is not { } reason)
                return "";

            return reason.HasAnswer || NetworkInterface.GetIsNetworkAvailable()
                ? _loc.GetString($"gantry-home-offline-{reason.State.ToString().ToLowerInvariant()}", ("status", reason.HttpStatus))
                : _loc.GetString("gantry-home-offline-nonetwork");
        }
    }

    public string OfflineSince => _watch switch
    {
        { LastAnswer: { } last } => _loc.GetString("gantry-home-offline-last", ("time", Format(last))),
        { SilentSince: { } since } => _loc.GetString("gantry-home-offline-since", ("time", Format(since))),
        _ => ""
    };

    /// <summary>What the last connection check found. Only as long as the server stays silent.</summary>
    public string LastCheckText => _lastCheck ?? "";

    public string BackText => _watch.BackSince is not { } back
        ? ""
        : _loc.GetString(_watch.HasNewRound switch
        {
            true => "gantry-home-back-new-shift",
            false => "gantry-home-back-same-shift",
            null => "gantry-home-back"
        }, ("time", Format(back)));

    private static string Format(DateTimeOffset time)
        => time.ToString(time.Date == DateTimeOffset.Now.Date ? "t" : "g", CultureInfo.CurrentCulture);

    /// <summary>Remembers what a connection check found, if it was about this server.</summary>
    public void NoteCheck(Uri server, string verdict)
    {
        if (!IsOffline || !UriHelper.TryParseSs14Uri(_address, out var own) || own.Authority != server.Authority)
            return;

        _lastCheck = _loc.GetString("gantry-home-offline-check", ("time", Format(DateTimeOffset.Now)), ("verdict", verdict));
        OnPropertyChanged(string.Empty);
    }

    // ---- Asking ----

    public async void Refresh()
    {
        if (!IsSet || _refreshing || DateTimeOffset.UtcNow - _lastAsked < ShortestPause
            || !UriHelper.TryParseSs14Uri(_address, out var server))
        {
            return;
        }

        _refreshing = true;
        _lastAsked = DateTimeOffset.UtcNow;
        _timer.Stop();
        var address = _address;
        try
        {
            var (status, failure) = await AskAsync(server);

            // The address can have changed in the meantime.
            if (address != _address)
                return;

            if (status != null)
                NoteAnswer(status);
            else
                NoteFailure(failure!);
        }
        finally
        {
            _refreshing = false;
            _timer.Interval = _watch.GetPause(_isMinimized(), _alerts?.WaitsForServer == true);
            _timer.Start();
        }
    }

    internal void NoteAnswer(ServerApi.ServerStatus status)
    {
        var data = new ServerStatusData(_address);
        try
        {
            ServerStatusCache.ApplyStatus(data, status);
        }
        catch (FormatException e)
        {
            Log.Warning(e, "The home server sent a time that can't be read");
        }

        _status = data;
        _lastCheck = null;
        var news = _watch.NoteAnswer(status.RoundId);
        OnPropertyChanged(string.Empty);
        _alerts?.OnServerNews(Name, news);
    }

    internal void NoteFailure(WebResult reason)
    {
        _watch.NoteFailure(reason);
        OnPropertyChanged(string.Empty);
    }

    private async Task<(ServerApi.ServerStatus? Status, WebResult? Failure)> AskAsync(Uri server)
    {
        using var timeout = new CancellationTokenSource(ConfigConstants.ServerStatusTimeout);
        try
        {
            using var response = await _http.GetAsync(UriHelper.GetServerStatusAddress(server), timeout.Token);
            if (!response.IsSuccessStatusCode)
                return (null, new WebResult(WebState.HttpError, (int) response.StatusCode));

            var status = await response.Content.ReadFromJsonAsync<ServerApi.ServerStatus>(timeout.Token);
            return status == null ? (null, new WebResult(WebState.WrongAnswer)) : (status, null);
        }
        catch (OperationCanceledException)
        {
            return (null, new WebResult(WebState.TimedOut));
        }
        catch (Exception e) when (e is JsonException or NotSupportedException)
        {
            return (null, new WebResult(WebState.WrongAnswer));
        }
        catch (Exception e) when (e is HttpRequestException or IOException)
        {
            return (null, new WebResult(ConnectionCheck.Classify(e)));
        }
    }
}
