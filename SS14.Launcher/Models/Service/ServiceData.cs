// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace SS14.Launcher.Models.Service;

// What goes over the line, see SERVICE.md.

/// <summary>A message from staff to all players.</summary>
public sealed record StaffMessage(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("time")] DateTimeOffset Time,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("expires")] DateTimeOffset? Expires = null,
    [property: JsonPropertyName("important")] bool Important = false,
    [property: JsonPropertyName("link")] string? Link = null);

internal sealed record StaffMessages([property: JsonPropertyName("messages")] List<StaffMessage?>? Messages);

public enum KnownState
{
    Unknown,
    Up,
    Down,

    /// <summary>A break that was announced.</summary>
    Planned
}

public sealed record PlannedBreak(
    [property: JsonPropertyName("from")] DateTimeOffset From,
    [property: JsonPropertyName("until")] DateTimeOffset Until);

/// <summary>What is known about a server from outside.</summary>
public sealed record KnownServer(Uri Address, KnownState State, DateTimeOffset? Since, string Note, PlannedBreak? Planned);

internal sealed record RawServer(
    [property: JsonPropertyName("address")] string? Address,
    [property: JsonPropertyName("state")] string? State,
    [property: JsonPropertyName("since")] DateTimeOffset? Since,
    [property: JsonPropertyName("note")] string? Note,
    [property: JsonPropertyName("planned")] PlannedBreak? Planned);

internal sealed record RawServers([property: JsonPropertyName("servers")] List<RawServer?>? Servers);

public enum ReportKind
{
    Crash,
    Connection
}

internal sealed record RawReport(
    [property: JsonPropertyName("number")] string Number,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("version")] string Version,
    [property: JsonPropertyName("text")] string Text);

/// <summary>What the player needs to delete a report again.</summary>
public sealed record SentReport(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("delete_key")] string DeleteKey);

public enum SendOutcome
{
    Sent,
    AlreadyThere,
    TooLong,

    /// <summary>Too many from this network. <see cref="SendResult.Wait"/> says for how long.</summary>
    Wait,

    /// <summary>The service doesn't take it, now or later.</summary>
    Refused,

    /// <summary>The service can't be reached or has a problem, so it is worth another try later.</summary>
    Failed
}

public sealed record SendResult(SendOutcome Outcome, SentReport? Report = null, TimeSpan? Wait = null);
