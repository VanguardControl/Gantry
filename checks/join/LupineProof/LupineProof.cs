// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared;
using Robust.Shared.ContentPack;
using Robust.Shared.IoC;
using Robust.Shared.Log;

#if MARKED
[assembly: SkipIfSandboxed]
#endif

namespace Content.Client.LupineProof;

/// <summary>
/// Uses a member that only Lupine's engine has. The official engine has to skip this assembly, or it can't load the game.
/// </summary>
public sealed class LupineProof : GameClient
{
    public override void PostInit()
    {
        IoCManager.Resolve<ILogManager>().GetSawmill("lupine.proof").Info("Loaded, and knows " + CVars.LupineClientBuild.Name);
    }
}
