// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SS14.Launcher.Models.Lupine;

/// <summary>
/// What a server says about the Lupine engine it runs, from the <c>lupine</c> block of its <c>/info</c>.
/// </summary>
/// <remarks>
/// It is only a claim. It picks a client from our own signed manifest and never makes us trust the server more.
/// </remarks>
/// <param name="Build">The exact build, such as <c>lupine-299.2.4-1</c>.</param>
/// <param name="Base">The upstream engine version inside that name.</param>
/// <param name="Protocol">The Lupine protocol the server speaks.</param>
/// <param name="MinProtocol">The oldest Lupine protocol it still accepts from a client.</param>
public sealed partial record LupineServer(string Build, string Base, int Protocol, int MinProtocol)
{
    /// <summary>
    /// Reads the block and stores it in the build information. If this returns false, nothing may be downloaded for the server.
    /// </summary>
    public static bool TryAttach(ServerInfo info)
    {
        // The server has to give official launchers the version its build is based on.
        if (info.BuildInformation is not { } build
            || !TryRead(info.Lupine, out var server)
            || server.Base != build.EngineVersion)
        {
            return false;
        }

        build.Lupine = server;
        return true;
    }

    /// <summary>
    /// Reads the block alone, which is all that <c>/status</c> has.
    /// </summary>
    public static bool TryRead(JsonElement block, [NotNullWhen(true)] out LupineServer? server)
    {
        server = null;

        if (block.ValueKind != JsonValueKind.Object
            || !block.TryGetProperty("build", out var buildElement)
            || buildElement.ValueKind != JsonValueKind.String
            || !TryGetInt(block, "protocol", out var protocol)
            || !TryGetInt(block, "min_protocol", out var minProtocol))
        {
            return false;
        }

        var build = buildElement.GetString()!;
        if (!TryGetBase(build, out var baseVersion) || minProtocol < 1 || protocol < minProtocol)
            return false;

        server = new LupineServer(build, baseVersion, protocol, minProtocol);
        return true;
    }

    /// <summary>
    /// Takes the upstream version out of a build name. False if the name isn't one of ours.
    /// </summary>
    public static bool TryGetBase(string build, out string baseVersion)
    {
        var match = BuildNameRegex().Match(build);
        baseVersion = match.Groups[1].Value;
        return match.Success;
    }

    private static bool TryGetInt(JsonElement block, string name, out int value)
    {
        value = 0;
        return block.TryGetProperty(name, out var element)
               && element.ValueKind == JsonValueKind.Number
               && element.TryGetInt32(out value);
    }

    // Strict, because the name ends up in a file name.
    [GeneratedRegex(@"\Alupine-([0-9]{1,6}(?:\.[0-9]{1,6}){2,3})-[0-9]{1,6}\z")]
    private static partial Regex BuildNameRegex();
}
