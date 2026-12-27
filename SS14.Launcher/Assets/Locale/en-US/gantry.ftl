# SPDX-License-Identifier: AGPL-3.0-or-later

## Strings that only Gantry has. They are kept apart from text.ftl, so upstream's translations can't replace them.

gantry-window-title = Gantry
gantry-not-official = Gantry is a fork of the official launcher. It is not made or endorsed by Space Wizards.

# Shown when a server doesn't run Lupine. The name follows error-hint-<area>-<number>, see error.ftl.
error-hint-lup-001 = You can join this server with the official Space Station 14 launcher.

# Shown while a version that is too old to join servers is replaced.
gantry-updating = Updating Gantry…
gantry-updating-percent = Updating Gantry: { $percent }%

# The window for a version that is too old to join servers.
gantry-out-of-date-title = Gantry Is Out of Date
gantry-out-of-date-update = This version is too old to join servers. After the update to { $version }, Gantry restarts and you can play.
gantry-out-of-date-download = This version is too old to join servers. Download the current one on GitHub.

# Buttons
gantry-update-now = Update Now
gantry-update-later = Later
gantry-update-download = Download
gantry-update-check = Check Now
gantry-update-checking = Checking…
gantry-update-restart = Restart Now

# The notice under the menu.
gantry-update-notice-new = Gantry { $version } Is Out
gantry-update-notice-new-desc = Updating restarts Gantry.
# The player pressed the button for another version, which isn't the newest or was stopped by now.
gantry-update-notice-changed-desc = It took the place of the version you chose. Do you want this one?
gantry-update-notice-new-stopped-desc = There is a problem with the version you have.
gantry-update-notice-download-desc = You can download it on GitHub.
gantry-update-notice-downloading = Downloading Gantry { $version }
gantry-update-notice-downloading-desc = { $percent }%. Gantry restarts when it is done.
gantry-update-notice-ready = Gantry { $version } Is Ready
gantry-update-notice-ready-desc = It runs from the next start.
gantry-update-notice-stopped = This Version Was Stopped
gantry-update-notice-go-back-desc = There is a problem with it. Going back restarts Gantry.
gantry-update-notice-older-desc = There is a problem with it. You can download { $version } instead.

# When a button is pressed while a game runs.
gantry-update-game-title = Close the Game First
gantry-update-game-desc = Gantry doesn't change its version while a game runs.

gantry-update-failed-title = The Update Didn't Work
gantry-update-failed-desc = This version of Gantry is unchanged. You can try again, or download the new version.

# Shown when a server is opened with a version that is too old for that.
error-hint-upg-010 = This version of Gantry is too old to join servers. Download the current one at github.com/VanguardControl/Gantry/releases/latest

# Shown after a new version of the launcher failed to start twice.
gantry-went-back-title = Back to the Previous Version
gantry-went-back-desc = The new version of Gantry didn't start, so the previous one is back. Your accounts and settings are unchanged.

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
