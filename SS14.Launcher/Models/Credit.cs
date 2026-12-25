// SPDX-License-Identifier: AGPL-3.0-or-later

using SS14.Launcher.Localization;

namespace SS14.Launcher.Models;

/// <summary>
/// One entry of the credits. Keep it in step with Assets/attribution.yml.
/// </summary>
/// <param name="Key">Part of the names of the entry's strings, gantry-credits-[key] and gantry-credits-[key]-by.</param>
/// <param name="License">Name of the license. Names aren't translated.</param>
public sealed record Credit(string Key, string License, string LicenseUrl, string SourceUrl)
{
    public static readonly Credit[] All =
    [
        new("gantry", "AGPL-3.0-or-later", "https://www.gnu.org/licenses/agpl-3.0.html", "https://github.com/VanguardControl/Gantry"),
        new("upstream", "MIT", "https://github.com/space-wizards/SS14.Launcher/blob/master/LICENSE.txt",
            "https://github.com/space-wizards/SS14.Launcher"),
        new("sky", "CC BY-SA 3.0", "https://creativecommons.org/licenses/by-sa/3.0/",
            "https://github.com/VanguardControl/Wolfgate/tree/main/Resources/Textures/_WG/Rests/Parallaxes"),
        new("frames", "CC BY-SA 3.0", "https://creativecommons.org/licenses/by-sa/3.0/",
            "https://github.com/VanguardControl/Wolfgate/tree/main/Resources/Textures/_WG/Stylesheets/Interface/WolfgateRetro"),
        new("logo", "CC BY-SA 4.0", "https://creativecommons.org/licenses/by-sa/4.0/",
            "https://github.com/VanguardControl/Gantry/tree/master/Assets/gantry"),
        new("roboto-mono", "Apache 2.0", "https://www.apache.org/licenses/LICENSE-2.0", "https://github.com/googlefonts/robotomono"),
        new("noto-sans", "Apache 2.0", "https://www.apache.org/licenses/LICENSE-2.0", "https://fonts.google.com/noto/specimen/Noto+Sans")
    ];

    public string Name => LocalizationManager.Instance.GetString($"gantry-credits-{Key}");
    public string By => LocalizationManager.Instance.GetString($"gantry-credits-{Key}-by");

    // For screen readers, which would otherwise only say "Source" seven times.
    public string SourceLabel => LocalizationManager.Instance.GetString("gantry-credits-source-of", ("name", Name));
    public string LicenseLabel => LocalizationManager.Instance.GetString("gantry-credits-license-of", ("name", Name), ("license", License));

    public void OpenLicense() => Helpers.OpenUri(LicenseUrl);
    public void OpenSource() => Helpers.OpenUri(SourceUrl);
}
