// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;

namespace SS14.Launcher.Models.Checks;

/// <summary>
/// Keeps a minute between two checks of the same server, because each one counts as a try in the server's limit on joins.
/// </summary>
public sealed class CheckPacing(Func<DateTimeOffset> now)
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);
    public static readonly CheckPacing Shared = new(() => DateTimeOffset.UtcNow);

    private readonly Dictionary<string, DateTimeOffset> _last = new(StringComparer.OrdinalIgnoreCase);

    public TimeSpan GetWait(Uri server)
    {
        if (!_last.TryGetValue(server.Authority, out var last))
            return TimeSpan.Zero;

        var wait = last + Interval - now();
        return wait > TimeSpan.Zero ? wait : TimeSpan.Zero;
    }

    public void Note(Uri server) => _last[server.Authority] = now();
}
