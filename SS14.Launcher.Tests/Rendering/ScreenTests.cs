// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Threading.Tasks;
using NUnit.Framework;
using SS14.Launcher.Errors;
using static SS14.Launcher.Tests.Rendering.LauncherSession;

namespace SS14.Launcher.Tests.Rendering;

/// <summary>
/// Draws the launcher's screens into pictures, which CI keeps as "screens". They are there to be looked at:
/// the tests only fail if a screen can't be shown at all.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class ScreenTests
{
    private static readonly double[] TextScales = [1, 1.25];

    [Test]
    public Task Tabs([ValueSource(nameof(TextScales))] double scale) => Run(async () =>
    {
        SignIn();
        var (window, viewModel) = OpenWindow(scale);
        for (var i = 0; i < viewModel.Tabs.Count; i++)
        {
            viewModel.SelectedIndex = i;
            await Save(window, $"tab-{i}-{Percent(scale)}");
        }

        window.Close();
    });

    [Test]
    public Task SignInScreen([ValueSource(nameof(TextScales))] double scale) => Run(async () =>
    {
        SignIn(false);
        var (window, _) = OpenWindow(scale);
        await Save(window, $"sign-in-{Percent(scale)}");
        window.Close();
    });

    [Test]
    public Task Messages([ValueSource(nameof(TextScales))] double scale) => Run(async () =>
    {
        SignIn();
        var (window, viewModel) = OpenWindow(scale, dismissed: "EarlyAccess");
        await Save(window, $"warning-{Percent(scale)}");

        viewModel.WarningAcceptPressed();
        viewModel.ShowErrorOverlay("error-overlay-title-offline", "error-overlay-desc-offline", ErrorCodes.NetNoConnection);
        await Save(window, $"error-{Percent(scale)}");
        window.Close();
    });

    internal static string Percent(double scale) => $"{scale * 100:0}";
}
