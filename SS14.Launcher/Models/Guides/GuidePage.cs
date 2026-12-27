// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.Generic;

namespace SS14.Launcher.Models.Guides;

public enum GuideLinkKind
{
    /// <summary>Another page, with the id of its entry.</summary>
    Page,

    /// <summary>A website. It is only opened after a yes.</summary>
    Website
}

public sealed record GuideLink(GuideLinkKind Kind, string Target);

/// <summary>A piece of text that looks the same from its start to its end.</summary>
public sealed record GuideText(string Text, bool IsBold = false, bool IsItalic = false, bool IsMono = false, GuideLink? Link = null);

public abstract record GuideBlock;

public sealed record GuideHeading(int Level, string Text) : GuideBlock;

/// <param name="Level">0 for a paragraph, 1 for an item of a list, 2 for one below it.</param>
/// <param name="Kind">"tip", "warning" or "note" for a box that stands out. Null for usual text.</param>
public sealed record GuideParagraph(IReadOnlyList<GuideText> Texts, int Level = 0, string? Kind = null) : GuideBlock;

/// <param name="State">The picture's name in a sprite folder. Null for a single picture.</param>
public sealed record GuidePicture(string Path, string? State, string Caption) : GuideBlock;

/// <param name="HasMissingParts">Whether something was left out that only the game can show.</param>
public sealed record GuidePage(IReadOnlyList<GuideBlock> Blocks, bool HasMissingParts);
