// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;

namespace Gantry.ReleaseTool;

/// <summary>
/// Reads <c>--name value</c> pairs. An empty value counts as missing, which is how a workflow passes an unused input.
/// </summary>
public sealed class Options
{
    private readonly Dictionary<string, string> _values = new();

    public static Options Parse(string[] args)
    {
        if (args.Length % 2 != 0)
            throw new ToolException("Every option needs a value.");

        var options = new Options();
        for (var i = 0; i < args.Length; i += 2)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal) || !options._values.TryAdd(args[i][2..], args[i + 1].Trim()))
                throw new ToolException($"Unexpected or repeated option {args[i]}.");
        }

        return options;
    }

    public string? Get(string name) => _values.TryGetValue(name, out var value) && value.Length > 0 ? value : null;

    public string Require(string name) => Get(name) ?? throw new ToolException($"--{name} is missing.");
}
