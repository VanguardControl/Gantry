// SPDX-License-Identifier: AGPL-3.0-or-later

using System;

namespace Gantry.ReleaseTool;

/// <summary>
/// Stops the tool with a message that says what is wrong and what to do.
/// </summary>
public sealed class ToolException(string message) : Exception(message);
