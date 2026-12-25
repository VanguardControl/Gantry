# SPDX-License-Identifier: AGPL-3.0-or-later

## The menu

gantry-play = Play
gantry-play-busy = Starting
gantry-quit = Quit
gantry-back = Back
gantry-account = SS14 Account
gantry-account-open = Switch

## Home

# Shown instead of the server's name until it has answered.
gantry-home-server = Server
gantry-home-checking = Asking the server…
gantry-home-not-set = This build has no server yet. Pick one under Servers.
gantry-home-online = Online
gantry-home-offline = Offline
gantry-home-offline-desc = The server doesn't answer. You can still try to join.
gantry-home-players-of = { $players } of { $max } players
gantry-home-players = { $players } { $players ->
    [one] player
   *[other] players
}
# The same words as tab-servers-table-round-time.
gantry-home-shift = Shift Time: { $hours ->
    [0] { $minutes } min
   *[other] { $hours } h { $minutes } min
}
gantry-home-lobby = Shift Time: Lobby

## Starting the game

gantry-connecting-header-1 = Connecting
gantry-connecting-header-2 = Updating
gantry-connecting-header-3 = Starting
gantry-connecting-header-file = Opening a File
gantry-connecting-step = Step { $step } of { $steps }
gantry-connecting-step-1 = Contact the Server
gantry-connecting-step-file = Read the File
gantry-connecting-step-2 = Update the Game
gantry-connecting-step-3 = Start the Game
gantry-connecting-done = Done
gantry-connecting-now = In Progress
gantry-connecting-waiting = Waiting
gantry-connecting-downloaded = Downloaded
gantry-connecting-speed = Speed
gantry-connecting-time-left = Time Left
gantry-connecting-seconds = About { $seconds } s
gantry-connecting-minutes = About { $minutes } min

## Why the game didn't start. A code has its own headline if there is a string gantry-failed-<area>-<number>,
## otherwise it uses the one for its area, and gantry-failed-other if there is none.

gantry-failed-try = What to Try
gantry-failed-again = Try Again
gantry-failed-other = The game couldn't be started.
gantry-failed-net = The connection to the server failed.
gantry-failed-net-004 = That isn't a server address.
gantry-failed-net-006 = The server took too long to answer.
gantry-failed-net-007 = The server's address can't be found.
gantry-failed-net-008 = The server can't be reached.
gantry-failed-net-009 = There is no secure connection to the server.
gantry-failed-net-012 = The download was cut off.
gantry-failed-net-013 = The download was refused.
gantry-failed-net-014 = This PC isn't connected to a network.
gantry-failed-upd = The game couldn't be updated.
gantry-failed-io-004 = The disk is full.
gantry-failed-lup-001 = This server doesn't run Lupine.

## Servers

gantry-servers-search = Search for a Server
gantry-servers-favorites = Favorites
gantry-servers-no-favorites = No favorites yet. Open a server below to add it.
gantry-servers-all = All Servers
# Why the Connect button of a server is off.
gantry-servers-not-lupine-desc = This server doesn't run Lupine, so Gantry can't join it.
gantry-servers-show-18 = Show 18+ Servers
gantry-servers-pick-file = Pick a Replay or Content Bundle
gantry-servers-file-type = Replays and Content Bundles

## Log in

gantry-login-account = Log in with your Space Station 14 account. It is the same one the official launcher uses.

## Settings

gantry-settings-on = On
gantry-settings-off = Off
gantry-settings-open = Open
gantry-settings-clear = Clear
gantry-settings-language-desc = Used in the launcher.
gantry-settings-reduced-motion = Reduced Motion
gantry-settings-reduced-motion-desc = Turns off the launcher's animations. They are also off if your system asks for less motion.
gantry-settings-logs = Log Folder
gantry-settings-logs-desc = Staff may ask for these files if something goes wrong.
gantry-settings-content = Game Files
gantry-settings-content-desc = Deletes the downloaded files of all servers. They are downloaded again when you join.
gantry-settings-engines = Engine Files
gantry-settings-engines-desc = Deletes all installed engine versions. They are downloaded again when you join.
gantry-settings-auto-update = Install Updates Automatically
gantry-settings-auto-update-desc = New versions of Gantry download in the background, never during a game, and run from the next start.
gantry-settings-early = Get New Versions Early
gantry-settings-early-desc = You get new versions of Gantry some days before everybody else, so you may also be the first to run into a problem.
gantry-settings-updates = Updates
gantry-settings-version = Gantry { $version }

# The Updates row says what there is, and in the next line when Gantry last checked.
gantry-update-status-off = This build of Gantry doesn't look for new versions.
gantry-update-status-newest = You have the newest version.
gantry-update-status-stopped = There is a problem with this version, so it was stopped. There is no newer one yet.
gantry-update-status-available = Gantry { $version } is out.
gantry-update-status-held = Gantry { $version } is out. You already went back from it, so it is only installed if you ask for it.
gantry-update-status-downloading = Downloading Gantry { $version }: { $percent }%
gantry-update-status-ready = Gantry { $version } runs from the next start.
gantry-update-status-check-failed = The last check failed.
gantry-update-status-install-failed = Gantry { $version } couldn't be installed.
gantry-update-last-check = Last Check: { $time }
gantry-update-never-checked = Not checked yet.

# Why a check or an update failed. A code has its own text if there is a string gantry-update-reason-<area>-<number>,
# otherwise it uses the one for its area, and gantry-update-reason-other if there is none.
gantry-update-reason-other = Something unexpected happened.
gantry-update-reason-net = GitHub couldn't be reached.
gantry-update-reason-net-006 = GitHub took too long to answer.
gantry-update-reason-net-012 = The download was cut off.
gantry-update-reason-net-014 = This PC isn't connected to a network.
gantry-update-reason-io = Gantry couldn't write its files.
gantry-update-reason-io-004 = The disk is full.
gantry-update-reason-upg = The information about new versions can't be used.
gantry-update-reason-upg-002 = The information about new versions isn't signed by us.
gantry-update-reason-upg-004 = GitHub answered with old information.
gantry-update-reason-upg-005 = The information about new versions has expired. We have to renew it.
gantry-update-reason-upg-007 = The download was damaged.
gantry-update-reason-upg-008 = The download has something in it that doesn't belong there.
gantry-update-reason-upg-009 = Another Gantry is changing versions right now.

gantry-go-back = Go Back
gantry-go-back-title = Go Back to the Previous Version
gantry-go-back-to = Go Back to { $version }
gantry-go-back-desc = Restarts Gantry with version { $version }. Your accounts and settings stay. Version { $running } isn't installed again by itself.
gantry-go-back-none = There is no other version on this PC.
gantry-go-back-too-old = Version { $version } is too old to join servers.
gantry-go-back-stopped = Version { $version } was stopped because there is a problem with it.
gantry-go-back-busy = This isn't possible while a new version is being installed.

## Credits

gantry-credits-title = Credits
gantry-credits-source = Source
gantry-credits-source-of = Source of { $name }
gantry-credits-license-of = License of { $name }: { $license }
gantry-credits-gantry = Gantry
gantry-credits-gantry-by = By Vanguard Control.
gantry-credits-upstream = Space Station 14 Launcher
gantry-credits-upstream-by = By Space Wizards and its contributors. Gantry is a fork of it.
gantry-credits-sky = Background
gantry-credits-sky-by = By Drift for Wolfgate. Put together from three pictures and cropped.
gantry-credits-frames = Window Frames
gantry-credits-frames-by = Redrawn after the Wolfgate Retro skin by Vanguard Control.
gantry-credits-logo = Logo and Icon
gantry-credits-logo-by = By Vanguard Control.
gantry-credits-roboto-mono = Roboto Mono
gantry-credits-roboto-mono-by = Font by the Roboto Mono Project Authors.
gantry-credits-noto-sans = Noto Sans
gantry-credits-noto-sans-by = Font by Google.
