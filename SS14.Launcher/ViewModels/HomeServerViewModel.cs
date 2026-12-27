// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using SS14.Launcher.Models.Alerts;
using SS14.Launcher.Models;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;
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
            if (_isShown() || JoinWhenBack || _alerts?.WaitsForServer == true)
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
            _answer = null;
            _milliseconds = null;
            _linksAsked = default;
            Links = [];
            JoinWhenBack = false;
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

    // ---- Details, as far as the server tells them ----

    private const int LongestDetail = 60;
    private static readonly TimeSpan LinksPause = TimeSpan.FromMinutes(15);

    private ServerApi.ServerStatus? _answer;
    private int? _milliseconds;
    private DateTimeOffset _linksAsked;

    /// <summary>The map, the mode and the number of the round, one per line.</summary>
    public string DetailsText
    {
        get
        {
            var lines = new List<string>();
            Add("gantry-home-map", "map", _answer?.Map);
            Add("gantry-home-mode", "mode", _answer?.Preset);
            Add("gantry-home-round", "round", _answer?.RoundId?.ToString(CultureInfo.InvariantCulture));
            return string.Join('\n', lines);

            void Add(string key, string name, string? value)
            {
                if (!string.IsNullOrWhiteSpace(value))
                    lines.Add(_loc.GetString(key, (name, DesktopAlerts.Clean(value, LongestDetail))));
            }
        }
    }

    /// <summary>How long the last answer took. That is the web port, so the game's own way can be a little faster.</summary>
    public string AnswerTimeText => _milliseconds is { } ms ? _loc.GetString("gantry-home-answer-time", ("ms", ms)) : "";

    /// <summary>The server's own links. Only websites, and they are opened after a question.</summary>
    public IReadOnlyList<ServerInfoLink> Links { get; private set; } = [];

    public bool HasLinks => Links.Count > 0;

    private async Task AskForLinks(Uri server)
    {
        if (DateTimeOffset.UtcNow - _linksAsked < LinksPause)
            return;

        _linksAsked = DateTimeOffset.UtcNow;
        using var timeout = new CancellationTokenSource(ConfigConstants.ServerStatusTimeout);
        try
        {
            var info = await _http.GetFromJsonAsync<ServerInfo>(UriHelper.GetServerInfoAddress(server), timeout.Token);
            Links = (info?.Links ?? [])
                .Where(l => !string.IsNullOrWhiteSpace(l.Name) && Uri.TryCreate(l.Url, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http")
                .Take(8)
                .Select(l => l with { Name = DesktopAlerts.Clean(l.Name, 30) })
                .ToList();
            OnPropertyChanged(nameof(Links));
            OnPropertyChanged(nameof(HasLinks));
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or NotSupportedException or IOException)
        {
            Log.Debug("The server's links can't be read: {Reason}", e.Message);
        }
    }

    // ---- Joining as soon as the server is back ----

    private bool _joinWhenBack;

    /// <summary>Starts a join when the server answers again. Switched on by the player, and off again by itself.</summary>
    public bool JoinWhenBack
    {
        get => _joinWhenBack;
        set
        {
            _joinWhenBack = value;
            OnPropertyChanged();
        }
    }

    /// <summary>Set by the window.</summary>
    public Action? JoinNow { get; set; }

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
            var asked = Stopwatch.GetTimestamp();
            var (status, failure) = await AskAsync(server);
            _milliseconds = status == null ? null : (int)Stopwatch.GetElapsedTime(asked).TotalMilliseconds;

            // The address can have changed in the meantime.
            if (address != _address)
                return;

            if (status == null)
            {
                NoteFailure(failure!);
                return;
            }

            NoteAnswer(status);
            await AskForLinks(server);
        }
        finally
        {
            _refreshing = false;
            _timer.Interval = _watch.GetPause(_isMinimized(), JoinWhenBack || _alerts?.WaitsForServer == true);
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
        _answer = status;
        _lastCheck = null;
        var news = _watch.NoteAnswer(status.RoundId);
        OnPropertyChanged(string.Empty);
        _alerts?.OnServerNews(Name, news);
        if (!JoinWhenBack)
            return;

        JoinWhenBack = false;
        JoinNow?.Invoke();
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
