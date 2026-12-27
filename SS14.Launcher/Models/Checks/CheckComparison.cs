// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Linq;

namespace SS14.Launcher.Models.Checks;

/// <summary>What two checks of the same server say about the VPN, one with it and one without.</summary>
public enum VpnEffect
{
    /// <summary>Only the check without the VPN was good.</summary>
    OnlyWithoutWorks,
    OnlyWithWorks,

    /// <summary>Both found the same problem.</summary>
    SameProblem,

    /// <summary>Both found a problem, but not the same one.</summary>
    OtherProblem,

    /// <summary>Both were good.</summary>
    BothWork
}

/// <summary>A finished check to compare with.</summary>
public sealed record PastCheck(Uri Server, CheckResult Result, CheckVerdict Verdict, DateTimeOffset Time, string Number)
{
    public bool? HasVpn => Result.Network?.HasVpn;
}

public sealed record CheckComparison(PastCheck With, PastCheck Without)
{
    public VpnEffect Effect => (With.Verdict == CheckVerdict.AllAnswered, Without.Verdict == CheckVerdict.AllAnswered) switch
    {
        (true, true) => VpnEffect.BothWork,
        (false, true) => VpnEffect.OnlyWithoutWorks,
        (true, false) => VpnEffect.OnlyWithWorks,
        _ => With.Verdict == Without.Verdict ? VpnEffect.SameProblem : VpnEffect.OtherProblem
    };

    /// <summary>The usual time of an answer with the VPN and without it. Null if one of them has none, or they were measured in different ways.</summary>
    public (int With, int Without)? Medians
        => With.Result.Line is { } with && Without.Result.Line is { } without
           && with.Lost < with.Count && without.Lost < without.Count && with.ThroughGamePort == without.ThroughGamePort
            ? (with.MedianMilliseconds, without.MedianMilliseconds)
            : null;
}

/// <summary>
/// Remembers the last checks while Gantry is open, so that one with a VPN can be compared with one without.
/// </summary>
public sealed class PastChecks(Func<DateTimeOffset> now)
{
    // Longer ago, much else can have changed.
    private static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(30);

    public static readonly PastChecks Shared = new(() => DateTimeOffset.UtcNow);

    private readonly List<PastCheck> _checks = [];

    public void Note(PastCheck check)
    {
        _checks.RemoveAll(c => now() - c.Time > MaxAge || (c.Server == check.Server && c.HasVpn == check.HasVpn));
        _checks.Add(check);
    }

    /// <summary>The comparison with the last check of the same server in the other state. Null if there is none.</summary>
    public CheckComparison? Compare(PastCheck check)
    {
        if (check.HasVpn is not { } hasVpn)
            return null;

        var other = _checks.LastOrDefault(c => c.Server == check.Server && c.HasVpn == !hasVpn && now() - c.Time <= MaxAge);
        return other == null ? null : hasVpn ? new CheckComparison(check, other) : new CheckComparison(other, check);
    }
}
