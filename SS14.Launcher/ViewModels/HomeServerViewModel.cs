// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using Serilog;
using Splat;
using SS14.Launcher.Localization;
using SS14.Launcher.Models.ServerStatus;
using SS14.Launcher.Utility;

namespace SS14.Launcher.ViewModels;

/// <summary>
/// The server that Home shows and that the Play button joins.
/// </summary>
public sealed class HomeServerViewModel : ViewModelBase
{
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(1);

    private readonly LocalizationManager _loc = LocalizationManager.Instance;
    private readonly HttpClient _http = Locator.Current.GetRequiredService<HttpClient>();
    private readonly Func<bool> _isShown;
    private readonly DispatcherTimer _timer;

    private string _address;

    // The last answer. It stays up while the next one is on its way, so nothing flickers.
    private ServerStatusData? _status;
    private bool _refreshing;

    /// <param name="address">The server's ss14:// or ss14s:// address.</param>
    /// <param name="isShown">Whether the player can see the state. Nothing is asked while they can't.</param>
    public HomeServerViewModel(string address, Func<bool> isShown)
    {
        _address = address;
        _isShown = isShown;
        _timer = new DispatcherTimer(RefreshInterval, DispatcherPriority.Background, (_, _) =>
        {
            if (_isShown())
                Refresh();
        });
    }

    public string Address
    {
        get => _address;
        internal set
        {
            _address = value;
            _status = null;
            OnPropertyChanged(string.Empty);
        }
    }

    /// <summary>False as long as the address is a placeholder.</summary>
    public bool IsSet => !ConfigConstants.IsPlaceholder(_address);

    public string Name => string.IsNullOrWhiteSpace(_status?.Name) ? _loc.GetString("gantry-home-server") : _status.Name;

    public bool IsOnline => _status?.Status == ServerStatusCode.Online;
    public bool IsOffline => _status?.Status == ServerStatusCode.Offline;
    public bool IsUnknown => !IsOnline && !IsOffline;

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

    public async void Refresh()
    {
        if (!IsSet || _refreshing)
            return;

        _refreshing = true;
        _timer.Start();
        var status = new ServerStatusData(_address);
        try
        {
            await ServerStatusCache.UpdateStatusFor(status, _http, CancellationToken.None);
        }
        catch (FormatException e)
        {
            Log.Warning(e, "The home server sent a time that can't be read");
        }
        finally
        {
            _refreshing = false;
        }

        // The address can have changed in the meantime.
        if (status.Address != _address)
            return;

        _status = status;
        OnPropertyChanged(string.Empty);
    }
}
