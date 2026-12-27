using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using SS14.Launcher.Models.Lupine;

namespace SS14.Launcher.Models;

/// <summary>
///     Basic data type to deserialize from the /info API endpoint on the server.
/// </summary>
public sealed class ServerInfo
{
    [JsonPropertyName("connect_address")]
    public string? ConnectAddress { get; set; }

    [JsonInclude, JsonPropertyName("build")] public ServerBuildInformation? BuildInformation;
    [JsonPropertyName("auth")] public ServerAuthInformation AuthInformation { get; set; } = default!;

    [JsonPropertyName("desc")] public string? Desc { get; set; }
    /// <summary>Only the ones with a name and an address, whatever the server sent.</summary>
    [JsonPropertyName("links")]
    public ServerInfoLink[]? Links
    {
        get => _links;
        set => _links = value?.Where(l => l is { Name: not null, Url: not null }).ToArray();
    }

    private ServerInfoLink[]? _links;

    [JsonPropertyName("privacy_policy")] public ServerPrivacyPolicyInfo? PrivacyPolicy { get; set; }

    // Kept raw, so a malformed block is refused like a missing one and doesn't break the rest. See LupineServer.
    [JsonPropertyName("lupine")] public JsonElement Lupine { get; set; }
}

public sealed record ServerInfoLink(string Name, string? Icon, string Url);

public class ServerAuthInformation
{
    [JsonPropertyName("mode")] public AuthMode Mode { get; set; }

    [JsonPropertyName("public_key")]
    public string PublicKey { get; set; } = default!;
}

public class ServerBuildInformation
{
    [JsonInclude, JsonPropertyName("download_url")]
    public string? DownloadUrl = default!;

    [JsonInclude, JsonPropertyName("manifest_url")]
    public string? ManifestUrl;

    [JsonInclude, JsonPropertyName("manifest_download_url")]
    public string? ManifestDownloadUrl;

    [JsonInclude, JsonPropertyName("engine_version")]
    public string EngineVersion = default!;

    [JsonInclude, JsonPropertyName("version")]
    public string Version = default!;

    [JsonInclude, JsonPropertyName("fork_id")]
    public string ForkId = default!;

    [JsonInclude, JsonPropertyName("hash")]
    public string? Hash;

    [JsonInclude, JsonPropertyName("manifest_hash")]
    public string? ManifestHash;

    [JsonInclude, JsonPropertyName("acz")]
    public bool Acz;

    /// <summary>Set by <see cref="LupineServer.TryAttach"/>, never by the server.</summary>
    [JsonIgnore] public LupineServer? Lupine;
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AuthMode
{
    Optional = 0,
    Required = 1,
    Disabled = 2
}

public sealed record ServerPrivacyPolicyInfo(
    [property: JsonPropertyName("link")] string Link,
    [property: JsonPropertyName("identifier")]
    string Identifier,
    [property: JsonPropertyName("version")]
    string Version);
