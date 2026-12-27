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
# Why the server is offline. Only what one question showed, so most of them say "may".
gantry-home-offline-nonetwork = This PC isn't connected to a network.
gantry-home-offline-timedout = Nothing comes back. The server may be down, or it can't be reached from here.
gantry-home-offline-refused = It refuses the connection. It may be down or starting.
gantry-home-offline-httperror = It answers with the error { $status }. The game behind it may be down or starting.
gantry-home-offline-wronganswer = Something answers that isn't a game server.
gantry-home-offline-namenotfound = Its address can't be found.
gantry-home-offline-nosecureconnection = There is no secure connection to it.
gantry-home-offline-failed = The connection fails. The server may be down, or it can't be reached from here.
gantry-home-offline-last = The last answer came at { $time }.
gantry-home-offline-since = No answer since Gantry first asked at { $time }.
gantry-home-offline-check = Connection check at { $time }: { $verdict }
gantry-home-back = Back since { $time }.
gantry-home-back-new-shift = Back since { $time }, with a new shift.
gantry-home-back-same-shift = Back since { $time }, still with the same shift.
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
gantry-home-map = Map: { $map }
gantry-home-mode = Mode: { $mode }
gantry-home-round = Round: { $round }
gantry-home-answer-time = The server answered in { $ms } ms.
gantry-home-join-when-back = Join When the Server Is Back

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
gantry-connecting-retry = The connection broke off. This is try { $try } of { $tries }, and what has arrived is kept.

## The question before a download, if the game itself asked to join again

gantry-download-title = New Files
gantry-download-desc = The game wants to join again, and the server needs something that isn't on this PC yet.
gantry-download-game = Game Files
gantry-download-engine = Engine { $version }
gantry-download-module = Part of the Engine: { $name }
gantry-download-files = { $files ->
    [one] 1 new file
   *[other] { $files } new files
}, size not known yet
gantry-download-size-unknown = Size not known yet
gantry-download-accept = Download and Join

## Why the game didn't start. A code has its own headline if there is a string gantry-failed-<area>-<number>,
## otherwise it uses the one for its area, and gantry-failed-other if there is none.

gantry-failed-try = What to Try
gantry-failed-again = Try Again
# The number of this try. It is in the connection history and in the text for staff too.
gantry-failed-number = Number of this try: { $number }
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

## After the game crashed

gantry-crash-title = Game Crashed
gantry-crash-headline = The game ended without closing.
gantry-crash-about = { $minutes ->
    [0] It ran for { $seconds } s. That is a crash, or somebody ended it in the Task Manager.
   *[other] It ran for { $minutes } min. That is a crash, or somebody ended it in the Task Manager.
}
gantry-crash-early = It had only just started, so it would most likely happen again. The connection check and the logs can help to find the reason.
gantry-crash-again = It also crashed a few minutes ago, so Gantry doesn't join again by itself.
gantry-crash-countdown = Joining again in { $seconds } s
gantry-crash-stop = Stop
gantry-crash-join-now = Join Now
gantry-crash-join-again = Join Again
gantry-crash-logs = Open Log Folder
gantry-crash-show-report = Show the Crash Report
gantry-crash-report = Crash Report
gantry-crash-report-desc = This report is only on your PC, and Gantry doesn't send it. It has your system, the versions, how the game ended and the last errors it wrote. Accounts, logins, addresses and your user name are taken out. Read it before you give it to staff, because the game's errors can name other players.

## The connection history

gantry-history-title = Connection History
gantry-history-desc = Your last 100 tries to join and connection checks, for 30 days. The list is only on this PC. The number of each one is also in its report.
gantry-history-empty = There is nothing yet.
gantry-history-clear = Delete the History
gantry-history-show = Report
gantry-history-show-name = Report { $number }
gantry-history-report-desc = Only this text is copied. Read it before you give it to staff.
gantry-history-started = The game was started.
gantry-history-ended = { $minutes ->
    [0] Played for less than a minute.
   *[other] Played for { $minutes } min.
}
gantry-history-crashed = { $minutes ->
    [0] The game crashed in the first minute.
   *[other] The game crashed after { $minutes } min.
}
gantry-history-failed = The join failed. { $code }
gantry-history-cancelled = Cancelled.
gantry-history-checked = Connection check.

## The connection check. It may only say what was measured, see CONNECTION_CHECK.md.

gantry-check-title = Connection Check
gantry-check-button = Check the Connection
gantry-check-again = Check Again
gantry-check-about = This tests the way to the server step by step, in 20 seconds at most. It asks the server, the account service, the official server list and your own router. Nobody else is contacted, and nothing is sent to us.
gantry-check-running = Testing the way to { $server }…
gantry-check-wait = You can check this server once a minute, because each check counts as a try to join.
gantry-check-vpn = A VPN seems to be on. Turn it off and check again, and Gantry compares the two checks.
gantry-check-compare-title = With and Without the VPN
gantry-check-compare-onlywithoutworks = Everything answered without the VPN, but not with it. So the VPN is most likely the reason.
gantry-check-compare-onlywithworks = Everything answered with the VPN, but not without it. So the reason is most likely on your usual way to the server.
gantry-check-compare-sameproblem = Both checks found the same problem, so the VPN is most likely not the reason.
gantry-check-compare-otherproblem = The two checks found different problems. That doesn't say whether the VPN is the reason.
gantry-check-compare-bothwork = Everything answered, with and without the VPN.
gantry-check-compare-times = An answer usually took { $with } ms with the VPN and { $without } ms without it.
gantry-check-show-report = Show the Text for Staff
gantry-check-report = Text for Staff
gantry-check-report-desc = You can send this to the server's staff. Nothing else is copied, and it has no address, name or login of yours in it.
gantry-check-copy = Copy

gantry-check-places = Where the Trouble Is
gantry-check-place-home = Your Home
gantry-check-place-way = The Way There
gantry-check-place-server = The Server
gantry-check-row-network = Your Network
gantry-check-row-router = Your Router
gantry-check-row-name = Server Name
gantry-check-row-account = Account Service
gantry-check-row-hub = Official Server List
gantry-check-row-server = Server
gantry-check-row-port = Game Port
gantry-check-row-files = File Channel
gantry-check-row-line = Line

gantry-check-state-testing = Testing
gantry-check-state-fine = Fine
gantry-check-state-problem = Problem
gantry-check-state-noanswer = No Answer
gantry-check-state-unclear = Unclear
gantry-check-state-unknown = Can't Tell
gantry-check-state-nottested = Not Tested

gantry-check-network-connected = Connected.
gantry-check-network-connected-vpn = Connected. A VPN seems to be on.
gantry-check-network-wifi = Connected over Wi-Fi.
gantry-check-network-wifi-vpn = Connected over Wi-Fi. A VPN seems to be on.
gantry-check-network-cable = Connected by cable.
gantry-check-network-cable-vpn = Connected by cable. A VPN seems to be on.
gantry-check-network-offline = This PC says that it isn't connected.
gantry-check-router-answered = { $answered } of { $count } answers, usually after { $median } ms and { $slowest } ms at most.
gantry-check-router-silent = It didn't answer. Many routers never do, so that says nothing.
gantry-check-name-found = The address was found.
gantry-check-name-notfound = The address can't be found.
gantry-check-name-notneeded = The address is a number, so there is nothing to look up.
gantry-check-web-good = Answered in { $ms } ms.
gantry-check-web-httperror = Answered with the error { $status }.
gantry-check-web-wronganswer = Something answered that isn't a game server.
gantry-check-web-namenotfound = The address can't be found.
gantry-check-web-refused = The connection was refused.
gantry-check-web-nosecureconnection = There is no secure connection.
gantry-check-web-timedout = Nothing came back within 4 seconds.
gantry-check-web-failed = The connection failed.
gantry-check-port-answered = Answered.
gantry-check-port-full = The server is full.
gantry-check-port-toomanyfromnetwork = Too many connections from your network.
gantry-check-port-toomanytries = Too many tries.
gantry-check-port-refused = Closed, or something on the way turns us away.
gantry-check-port-silent = Nothing came back to { $questions } questions.
gantry-check-files-answered = Answered.
gantry-check-files-notthere = Not at the usual address. The server may have it elsewhere.
gantry-check-files-refused = Refused with the error { $status }.
gantry-check-files-cutoff = The request was cut off.
gantry-check-line-answered = { $answered } of { $count } answers, usually after { $median } ms and { $slowest } ms at most.
gantry-check-line-lost = None of { $count } questions was answered.

gantry-check-allanswered = Everything we tested answered.
gantry-check-allanswered-tip = If you still can't join, the reason is something this check can't see, such as the game itself. The text for staff helps them to find it.
gantry-check-nonetwork = This PC isn't connected to a network.
gantry-check-nonetwork-tip = Check the cable or the Wi-Fi.
gantry-check-nothinganswers = Nothing answered, neither the server nor the official services.
gantry-check-nothinganswers-tip = Check your internet connection. If websites work, a firewall may keep Gantry from the internet.
gantry-check-nonames = This PC can't look up any address.
gantry-check-nonames-tip = Restart the router. If that doesn't help, try another DNS service.
gantry-check-serverfull = The server is full.
gantry-check-serverfull-tip = Try again in a few minutes.
gantry-check-toomanyfromnetwork = The server has too many connections from your network.
gantry-check-toomanyfromnetwork-tip = They can come from other people on the same network or VPN. Try again when some of them have left.
gantry-check-toomanytries = The server turned us down after too many tries.
gantry-check-toomanytries-tip = Wait some minutes. Every try before that makes it longer.
gantry-check-toomanytries-tip-minutes = Wait { $minutes } min. Every try before that makes it longer.
gantry-check-clockwrong = The clock of this PC is wrong, and secure connections fail.
gantry-check-clockwrong-tip = The one usually causes the other. Set the time to automatic in the settings of your system.
gantry-check-servernamenotfound = The server's address can't be found.
gantry-check-servernamenotfound-tip = Look for a typo in it. If other people can join, restart the router or try another DNS service.
gantry-check-serversilent = The server didn't answer.
gantry-check-serversilent-tip = It may be down, or it can't be reached from your network. We can't tell which from here. Try again later, or ask others if they can join.
gantry-check-servererror = The server's web address answers with an error.
gantry-check-servererror-tip = The game behind it may be down or starting. Try again in a few minutes.
gantry-check-wronganswer = Something else answered in the server's place.
gantry-check-wronganswer-tip = Some networks, such as in hotels, want you to log in first. Open any website in your browser to see if that is it.
gantry-check-websilent = The game's port answers, but the server's web port doesn't.
gantry-check-websilent-tip = Gantry needs both. That part of the server may be down, or something on the way blocks it.
gantry-check-portsilent = The game's port didn't answer.
gantry-check-portsilent-tip = Other parts of the server did. The game may be down or busy, or this kind of traffic may be blocked on the way. Try once with another connection, such as a phone hotspot. If that works, it is most likely your network.
gantry-check-portsilentothersopen = Only the game's own port didn't answer.
gantry-check-portsilentothersopen-tip = The same kind of traffic gets through to another port of the server. So this one port is blocked on the way, or the game is down.
gantry-check-portrefused = The game's port turned us away.
gantry-check-portrefused-tip = The game may be down or starting, or a firewall is in the way. Try again in a few minutes.
gantry-check-serverbusy = The server is busy.
gantry-check-serverbusy-tip = It answers, but the game hasn't moved for { $seconds } s. That can happen when a round starts. Try again in a minute.
gantry-check-accountsilent = The account service didn't answer as it should.
gantry-check-accountsilent-tip = The server does answer. You need the account service to log in, and it belongs to Space Wizards. Try again in a few minutes.
gantry-check-filescutoff = The request for the file channel didn't get through.
gantry-check-filescutoff-tip = On our servers the game works without it, but joining takes longer. A security program or a proxy can be the reason.
gantry-check-badline = The server answers slowly or not every time.
gantry-check-badline-tip = Downloads, streams or weak Wi-Fi in your home can be the reason. Pause them or use a cable, and check again.
gantry-check-badhome = Already the way to your own router is bad.
gantry-check-badhome-tip = So the problem is in your home, before the internet. Restart the router, and pause downloads on your network.
gantry-check-badhome-tip-wifi = So the problem is your Wi-Fi, before the internet. Move closer to the router or use a cable, and pause downloads on your network.
gantry-check-badhome-tip-cable = So the problem is in your home, before the internet. Try another cable or restart the router, and pause downloads on your network.
gantry-check-badroute = The server answers slowly or not every time, but your own router is fine.
gantry-check-badroute-tip = So it isn't your Wi-Fi or cable. The reason is on the way after your router, or at the server. Try again later. If other people have no trouble, it is most likely the way there.
gantry-check-unclear = We couldn't test enough to say what is wrong.
gantry-check-unclear-tip = Check again in a minute.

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

## The guidebook, the rules and the lore

gantry-guide-title = Guidebook
gantry-guide-section-guide = Guide
gantry-guide-section-rules = Rules
gantry-guide-section-lore = Lore
# Read out for the section that is open.
gantry-guide-section-open = { $name }, open
gantry-guide-search = Search
gantry-guide-changes = What's New in the Game
gantry-guide-no-changes = This game has no list of changes.
# The kinds of changes in the game's list.
gantry-changes-add = New
gantry-changes-remove = Removed
gantry-changes-tweak = Changed
gantry-changes-fix = Fixed
gantry-changes-other = Changed
gantry-guide-loading = Reading the game's files…
gantry-guide-nothing = Nothing found.
gantry-guide-children = More Pages
gantry-guide-missing = Some parts of this page only show up in the game.
gantry-guide-no-game = The guidebook comes with the game's files, and there are none on this PC yet. Join a server once, and it is here.
gantry-guide-none = This game has no guidebook that Gantry can read.
# Above everything if the pages aren't from the server on Home. The game's name is what its server calls it, so it proves nothing.
gantry-guide-source-other = These pages aren't from the server on Home. They are from { $game }, version { $version }, which you last played on { $time }. The rules can be different. You get the right pages when you join.
gantry-guide-source-unknown = Gantry can't tell which files the server on Home has. These pages are from { $game }, version { $version }, which you last played on { $time }.
gantry-guide-source-nameless = a game without a name
gantry-guide-bad-page = That page can't be read.
gantry-guide-failed = The game's files can't be read right now.
gantry-guide-no-page = That page isn't in these game files.

## Before a website is opened from a text that we didn't write

gantry-link-title = Open a Website?
gantry-link-desc = This link is from the server's texts, not from Gantry. It opens in your browser.
gantry-link-open = Open

## Devices that react to the game. See DEVICES.md for the rules behind these texts.

gantry-devices-title = Devices
gantry-devices-desc = Vibration that follows the game.
gantry-devices-about = What happens to your character can drive a device. The test device only writes down what it would have done, so that you can try the limits first. What you set stays on this PC, and nobody can see that you use a device.
gantry-devices-on = Devices
gantry-devices-on-desc = Off again each time you start Gantry.
gantry-devices-stop-title = Stop Everything
gantry-devices-stop-key = The { $key } key does the same, from every window. It also stops by itself if the game freezes or loses the connection.
gantry-devices-no-stop-key = The { $key } key can't be used on this PC, because another program has it or the system doesn't allow it. Without it, no real device can be used.
gantry-devices-stop = Stop
gantry-devices-resume = Switch On Again
gantry-devices-stopped = Everything is stopped.
gantry-devices-other-copy = Another open Gantry uses the devices, so only the test device works here. Close it, then switch Devices off and on again.
gantry-devices-unsaved = Your last change couldn't be saved. It counts until you close Gantry. Is the disk full, or is the folder write-protected?
gantry-devices-key = Stop Key
gantry-devices-key-desc = While Gantry uses it, no other program gets this key. Choosing another one stops everything.
gantry-devices-key-pause = Pause
gantry-devices-key-scrolllock = Scroll Lock
gantry-devices-key-end = End
gantry-devices-key-f9 = F9
gantry-devices-key-f10 = F10
gantry-devices-key-f11 = F11
gantry-devices-connect-title = What Drives What
gantry-devices-connect-desc = Nothing is connected at first. Choose what sets off the effect above. It only does something within the limits below.
gantry-devices-connect-event = Event
gantry-devices-device = Device
gantry-devices-device-test = Test Device
gantry-devices-device-test-desc = It isn't real and only writes down what it was asked for.
gantry-devices-device-gamepad = Gamepad
gantry-devices-device-gamepad-desc = All gamepads that are plugged in and that Windows knows through XInput, which is most of them. For now only on Windows.
gantry-devices-device-gamepad-missing = There is no gamepad that we can use.
gantry-devices-device-lovense = Lovense
gantry-devices-device-lovense-desc = Every toy that is connected to the Lovense Remote app and can vibrate, on this PC or on a phone in the same network.
gantry-devices-device-lovense-address = In the app, open Discover, then Game Mode, and turn on Enable LAN. Type in the address that it shows. For the app on this PC it is 127.0.0.1.
gantry-devices-device-lovense-missing = The Lovense Remote app didn't answer. Is Enable LAN on, and is the address right?
gantry-devices-device-intiface = Intiface
gantry-devices-device-intiface-desc = Toys of many other brands. Intiface Central is a free program that you install and start yourself. Everything in its list that can vibrate is used.
gantry-devices-device-intiface-address = Start the server in Intiface Central. If it runs on this PC, 127.0.0.1 is right.
gantry-devices-device-intiface-missing = Intiface didn't answer. Is its server started, and is it version 3 or later?
gantry-devices-adult = Devices for Adults
gantry-devices-adult-desc = Shows Lovense, and Intiface for other brands. Only if you are 18 or older, and of age where you live.
gantry-devices-address = Address
gantry-devices-address-wrong = This isn't an address of this PC or of your home network. It looks like 192.168.1.20.
gantry-devices-look = Look for Devices
gantry-devices-looking = Looking…
gantry-devices-found = Found: { $names }
gantry-devices-found-none = Nothing found.
gantry-devices-effect-desc = What the device does. Each effect has limits of its own.
gantry-devices-connect-effect = Effect
gantry-devices-connect = Connect
gantry-devices-disconnect = Remove
gantry-devices-disconnect-name = Remove { $connection }
gantry-devices-connection = { $event }: { $device }, { $effect }
gantry-devices-event-hull-hit = Hull Hit
gantry-devices-event-shields-down = Shields Down
gantry-devices-event-ftl = FTL Jump
gantry-devices-event-hurt = You Are Hurt
gantry-devices-event-electrocuted = Electrocuted
gantry-devices-event-critical = Critical Condition
gantry-devices-event-revived = Revived
gantry-devices-limits = Limits
gantry-devices-limits-desc = The most that a device may do, whatever the game asks for. They begin at zero. No server and no other player can change them.
gantry-devices-action-vibrate = Vibration
gantry-devices-action-beep = Beep
gantry-devices-action-shock = Shock
gantry-devices-shocks = Allow Shocks
gantry-devices-shocks-desc = Only from things that happen to your own character, never because another player wants it, and never longer than a second. Never use a shocker on the neck, the chest or the spine, or with a heart condition or a pacemaker.
gantry-devices-strength = Highest strength: { $percent }%
gantry-devices-seconds = Longest time: { $seconds } s
gantry-devices-pause = Shortest pause: { $seconds } s
gantry-devices-per-hour = Time per hour: { $seconds } s
gantry-devices-try = Try It
gantry-devices-notes = Recent Events
gantry-devices-notes-desc = Gone when you close Gantry.
gantry-devices-note-ran = { $what }: asked for { $asked }%, got { $strength }% for { $seconds } s
gantry-devices-note-switchedoff = Devices are off.
gantry-devices-note-stopped = Everything is stopped.
gantry-devices-note-gameisgone = The game doesn't answer.
gantry-devices-note-notfromothers = Other players can't cause a shock.
gantry-devices-note-shocksareoff = Shocks aren't allowed.
gantry-devices-note-nostopkey = The stop key doesn't work.
gantry-devices-note-limitiszero = A limit is zero.
gantry-devices-note-pause = Too soon after the last one.
gantry-devices-note-hourisusedup = The time for this hour is used up.
gantry-devices-note-notsafe = Intiface runs on another PC and wouldn't notice in time that the connection is lost. Run it on this PC, or set its longest ping time to 2000 ms or less, but not to 0.
gantry-devices-note-othercopy = Another open Gantry uses the devices.
gantry-devices-note-stopfailed = The device hasn't confirmed the last stop yet. Gantry keeps trying.
gantry-devices-note-devicefailed = The device didn't answer, so it was stopped.

## Questions

gantry-second-game-title = A Game Is Already Running
gantry-second-game-desc = Two games at once need a lot of memory, and a server lets one account in only once.
gantry-second-game-yes = Start Another
gantry-reset-title = Reset the Settings?
gantry-reset-desc = Every setting on this page goes back to how it was at first, except the language.
gantry-reset-yes = Reset
gantry-log-out-title = Log Out?
gantry-log-out-desc = This account is removed from Gantry on this PC. You can log in again at any time.
gantry-log-out-yes = Log Out

## Settings

gantry-settings-on = On
gantry-settings-off = Off
gantry-settings-open = Open
gantry-settings-clear = Clear
gantry-settings-language-desc = Used in the launcher.
gantry-settings-reduced-motion = Reduced Motion
gantry-settings-reduced-motion-desc = Turns off the launcher's animations. They are also off if your system asks for less motion.
gantry-settings-logs = Log Folder
gantry-settings-logs-desc = The logs of Gantry and of the last 20 games. Your name and addresses are in them.
gantry-settings-staff-logs = Logs for Staff
gantry-settings-staff-logs-desc = Puts the newest logs into one file on this PC and opens its folder. Accounts, logins, addresses and your user name are taken out. Nothing is sent.
gantry-settings-staff-logs-done = { $file } is saved. Look into it before you give it to staff, because names of other players can be in it.
gantry-settings-staff-logs-failed = The file couldn't be written.
gantry-settings-save = Save
gantry-settings-faster-start = Faster Start
gantry-settings-faster-start-desc = The game loads a few seconds faster and uses a little more memory. Only on PCs with at least 8 processor threads and 12 GB of memory. Applies the next time the game starts.
gantry-settings-night = Night Mode
gantry-settings-night-desc = The game turns loud sounds such as explosions down. Quiet ones stay as they are. Applies the next time the game starts.
gantry-settings-background = Save Power in the Background
gantry-settings-background-desc = While another window is in front, the game draws at most 30 frames per second. Leave this off if you watch the game on a second screen. Applies the next time the game starts.
gantry-settings-rejoin = Rejoin After a Crash
gantry-settings-rejoin-desc = If the game crashes, Gantry joins the same server again after 10 seconds. You can stop it, and it asks before it downloads anything.
gantry-settings-history-desc = Your last tries to join, with a number and a report for each problem.
gantry-settings-content = Game Files
gantry-settings-content-desc = Deletes the downloaded files of all servers. They are downloaded again when you join.
gantry-settings-size = Now { $size }.
gantry-settings-check = Check the Game Files
gantry-settings-check-desc = Looks for damaged files and deletes them. They are downloaded again when you join. This can take some minutes.
gantry-settings-check-button = Check
gantry-settings-check-running = Checking: { $percent }%
gantry-settings-check-fine = All { $files } files are fine.
gantry-settings-check-damaged = { $damaged ->
    [one] One damaged file was deleted. It is downloaded again when you join.
   *[other] { $damaged } damaged files were deleted. They are downloaded again when you join.
}
gantry-settings-check-game = Close the game first.
gantry-settings-check-broken = The files can't be read any more. Clear the game files above, and they are downloaded again when you join.
gantry-settings-limit = Download Limit
gantry-settings-limit-desc = The most that downloads of the game may use, for example while somebody else needs the connection.
gantry-settings-limit-none = No Limit
gantry-settings-limit-mb = { $mb } MB/s
gantry-settings-reset = Reset the Settings
gantry-settings-reset-desc = Puts this page back to how it was at first. Accounts, favorites, the history and the game files stay.
gantry-settings-reset-button = Reset
gantry-settings-engines = Engine Files
gantry-settings-engines-desc = Deletes all installed engine versions. They are downloaded again when you join.
gantry-settings-alert-shift = Alert for a New Shift
gantry-settings-alert-shift-desc = Shows a message on your desktop when a new shift begins on the server on Home. Alerts have no sound, only come while Gantry is open, and never during a game.
gantry-settings-alert-back = Alert When the Server Is Back
gantry-settings-alert-back-desc = Shows one when that server answers again after it was down.
gantry-settings-alert-update = Alert for a New Version
gantry-settings-alert-update-desc = Shows one when there is a new version of Gantry.
gantry-settings-early = Get New Versions Early
gantry-settings-early-desc = You get new versions of Gantry some days before everybody else, so you may also be the first to run into a problem.
gantry-settings-updates = Updates
gantry-settings-version = Gantry { $version }

# The Updates row says what there is, and in the next line when Gantry last checked.
gantry-update-status-off = This build of Gantry doesn't look for new versions.
gantry-update-status-newest = You have the newest version.
gantry-update-status-stopped = There is a problem with this version, so it was stopped. There is no newer one yet.
gantry-update-status-available = Gantry { $version } is out.
gantry-update-status-held = Gantry { $version } is out. Gantry already went back from it once.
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
gantry-update-reason-upg-011 = That version was withdrawn, so it wasn't installed.

gantry-go-back = Go Back
gantry-go-back-title = Go Back to the Previous Version
gantry-go-back-to = Go Back to { $version }
gantry-go-back-desc = Restarts Gantry with version { $version }. Your accounts and settings stay. You can get version { $running } again later.
gantry-go-back-none = There is no other version on this PC.
gantry-go-back-too-old = Version { $version } is too old to join servers.
gantry-go-back-stopped = Version { $version } was stopped because there is a problem with it.
gantry-go-back-busy = You can go back once the new version runs.

## Alerts on the desktop. The title is the name of the server.

gantry-alert-new-shift = A new shift begins.
gantry-alert-back = The server is back.
gantry-alert-back-new-shift = The server is back, with a new shift.
gantry-alert-update = Open Gantry to install it.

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
