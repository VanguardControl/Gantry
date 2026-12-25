# SPDX-License-Identifier: AGPL-3.0-or-later

## Strings that only Gantry has. They are kept apart from text.ftl, so upstream's translations can't replace them.

gantry-window-title = Gantry
gantry-not-official = Gantry is a fork of the official launcher. It is not made or endorsed by Space Wizards.
gantry-art-credit = The logo and the window icon are by AftrLite and used under CC BY-SA 4.0 (creativecommons.org/licenses/by-sa/4.0). Source: github.com/space-wizards/SS14.Launcher/pull/290

# Shown when a server doesn't run Lupine. The name follows error-hint-<area>-<number>, see error.ftl.
error-hint-lup-001 = This server doesn't run Lupine, so Gantry can't join it. You can join it with the official Space Station 14 launcher.

# Shown next to the server's name in the server lists.
gantry-server-not-lupine = Doesn't Run Lupine

# Used instead of connecting-status-client-crashed.
gantry-client-crashed =
    The game seems to have crashed while starting. If this keeps happening, report it here:
    github.com/VanguardControl/Gantry/issues

# Used instead of connecting-status-update-error, which sends players to the official Discord and forums.
gantry-update-error =
    There was an error while downloading server content. If this persists try some of the following:
    - Try connecting to another game server to see if the problem persists.
    - Try disabling or enabling software such as VPNs, if you have any.

    If you are still having issues, ask the staff of the server you are trying to join.

    Technical error: { $err }
