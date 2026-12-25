// SPDX-License-Identifier: AGPL-3.0-or-later

namespace SS14.Launcher.ViewModels.Login;

public partial class ExpiredLoginViewModel
{
    // Upstream's button calls a method that doesn't exist, so it did nothing.
    public void ForgotPasswordPressed()
    {
        Helpers.OpenUri(ConfigConstants.AccountForgotPasswordUrl.GetPreferredUrl());
    }
}
