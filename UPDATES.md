# How Gantry updates itself

This is the design. Until a public launcher key is in the build, all of it is off.

## Where a new version goes

The program a player starts (`Gantry.exe`, or the script `Gantry` on Linux) is a small **starter** that stays in its folder. New versions go into
the player's own data folder, `Gantry/launcher/versions/<version>`, and the starter runs the current one from there. If there is none, or the
version it came with is newer, it runs that. So no running file is ever replaced, no admin rights are needed, and it doesn't matter where Gantry
was unpacked.

- **Installing:** size and SHA-256 are checked while the package downloads, and nothing is unpacked before both are right. Unpacking refuses
  paths that lead out of the folder, links, and more or larger files than a launcher has. The folder then gets its name, and only at the very end
  one small file changes that names the current version. If the PC dies before that, the old version starts as if nothing had happened. The next
  start removes what was left behind.
- **A version that doesn't start:** the starter notes every start, and the launcher deletes the notes once its window is open. After two starts
  without that, the starter goes back to the previous version, or to the one it came with, and Gantry says so. The next section says which
  starts count.
- **Going back by hand:** a button in Settings goes back to the previous version. The starter's own way back, after two failed starts, also only leads to a version the player already had.
- **Old versions:** the current and the previous one stay, the rest is deleted. A version that still runs, or whose game still runs, is left alone.
- **Two at once:** checking, installing, switching and deleting need a lock file in `versions`. The second Gantry leaves all of it to the first.
- **During a game** nothing is checked, downloaded or changed.
- **macOS** only shows that there is a new version, with a link. Our app isn't signed by Apple, a changed bundle can be blocked, and we have
  no Mac to test on.

## What the player sees

- **Nothing without a press:** Gantry never downloads or installs a version before the player has pressed a button for it. That also holds for a
  version below the minimum. Without a press, Gantry only looks whether there is a new version.
- **Right before the download** Gantry gets the information once more, because the notice can be hours old. A version that was stopped, or
  information that has expired, ends it. If another version is offered by then, nothing is installed before the player has pressed the button again.
- **A new version:** a notice under the menu, or on the login screen, with "Update Now" and "Later". "Later" counts until Gantry is closed.
- **"Get New Versions Early"** in Settings makes somebody a volunteer.
- **A stopped version:** whoever has it is offered a newer one if there is one, otherwise the way back. The way back never leads to a version that was
  stopped too or is below the minimum. The notice is also on the login screen, because a broken login may be the reason for the stop.
- **Where Gantry can't install** (macOS), the notice has a link to the version on GitHub.
- **When it checks:** at every start and every four hours after that. Settings shows when that was, and why it failed.

## The game's files and the engine

They follow the same rule. A press on Play, on Connect or on a link is the approval for what that join needs. After a server restart, the game can ask
Gantry to join again without a press (the `C` command). That join goes straight in if nothing has to be downloaded. Otherwise Gantry shows what it is
and how large, as far as anybody says that before the download, and waits for "Download and Join" or "Cancel" without a time limit. Every place that
downloads such files goes through `DownloadApproval.PassAsync`.

## Which failed starts count

A start counts from 20 seconds on, because until then its window may still be on the way. The launcher takes a start back if it ends early for a
reason that has nothing to do with the version. It takes back only its own, so a version that hangs is still given up.

| The start ends with | Counts | Why |
|---|---|---|
| A crash, a missing file, no window for any other reason | Yes | The previous version may work |
| A failed database migration, or settings this version can't read | Yes | The previous version may still read them |
| Handing over to a Gantry that is already open: a link, a reconnect, a second double-click | No | Nothing failed |
| A full disk, missing rights, a damaged or locked file | No | Every version would fail, and the message says why |
| A missing Visual C++ runtime, or Linux without a display | No | The same |
| Windows shutting down, or the player ending the process | Yes | We can't tell that from a version that hangs. It takes two in a row |

## The minimum version

The signed file names a minimum version. A Gantry below it still opens, but it joins no server. It shows a window with "Update Now" and "Exit", and
waits for the player. If it can't install the update, the window has a link to the download instead.

The window also offers a version that Gantry went back from before, because otherwise the player couldn't join until a newer one appears.

This holds however an old version came to run: the starter went back to it, the player did, or it is the one the starter came with. Each version checks
itself at every start, with the last signed file on disk, so it works offline too. The button in Settings doesn't offer a version below the minimum.

## Accounts and settings

All versions share the same data. A newer version may have added to the databases before a player goes back. That is safe because a database change
may **only add**: new tables, or new columns that may be empty or have a default. The older version ignores what it doesn't know and leaves it in
place, so nothing is lost in either direction. A test opens a database "from the future" with today's code, and another refuses changes that remove
or rename something.

## What is signed

One file, `launcher.json`, signed with the **launcher** key. It holds a serial number that may not go down, an expiry date, the minimum version,
and for each version the size and SHA-256 of each package. The packages need no signature of their own.

- The signed text says that it is for the launcher, and the two public keys must differ, which a test checks. So neither key can stand in for the
  other.
- **Expiry: 120 days**, because renewing takes one of the two sticks. After it nothing new is installed, Settings says that Gantry can't check
  for updates, and everything else keeps working. The minimum version stays in force.
- Without a file fetched just now, nothing is installed. The copy on disk serves to notice an older serial number and to know the minimum.

## Where it is published

In the release with the fixed tag `launcher-info`, like the client list. Next to `launcher.json` lies `rings.json`, which is **not** signed. It says how
far each version may go: staff, volunteers or everyone, or that it is stopped. A person changes it with a workflow and without the key. Players
join the volunteers with a setting. Staff use a start option.

The launcher treats `rings.json` as if an attacker wrote it. It may be 16 KB at most and has to be exactly in its format, or it counts as missing, and
then nothing is installed. It only narrows down the versions in the signed file. Whatever is in it, Gantry never offers a version that

- isn't in the signed file, also if an earlier signed file had it,
- is below the signed minimum,
- is older than the running one or the same, or
- was signed with another package than the one that is downloaded.

It is unsigned on purpose: anybody who looks after releases has to be able to stop a bad version at once, without the key. A test tries every
combination of rings against these rules.

The limit of this: a stop in `rings.json` is only as strong as our GitHub. Somebody who can change the file can open a stopped version again, as long
as we signed it. To take a version back for good, sign a new `launcher.json` with a minimum above it.

Whoever takes over our GitHub could therefore speed up or hold back versions that we signed, and nothing else.

### Two files, one after the other

GitHub can't replace two files at once, nor one file without a short gap. The signed file always comes first, then `rings.json`, then the release that
the download page shows as latest. Each new file is uploaded under another name and compared, and then two renames put it in place.

| `launcher.json` | `rings.json` | What players get |
|---|---|---|
| Old | Old | What they got before |
| Missing for a moment | Old | Nothing new. The minimum version they know stays in force |
| New | Old | What they got before, because the rings don't name the new version yet |
| New | Missing for a moment | Nothing new |
| New | New | Staff get the new version |

The other order would be harmless too, but a version could then have a ring before anybody signed it. A new minimum version is only published while a
version from there on is open to everyone, and stopping that version is refused. One lock covers both workflows, so neither changes something
between the other's check and its result.

While a file is missing, a player who is already below the minimum version can't update, and so can't join. Normally that takes about a second, and
if the second rename fails, the old file is put back. Only a run that is killed between the two leaves it like that, until somebody runs it again.

If a run is cut off, running it again goes on from there. A rehearsal on pull requests cuts every step off at every change and checks this.

## A release

1. An owner pushes a `v` tag. CI builds the packages, records where they came from (GitHub's build attestation) and makes a draft.
2. On their own PC, a key holder runs `Gantry.ReleaseTool`. It downloads the draft's packages, checks with GitHub that this repository's workflow
   built them from that commit, shows names, sizes and checksums, asks, and signs with the key from the stick. Then it uploads `launcher.json` to
   the draft.
3. Somebody publishes the draft. A workflow checks everything again and makes it live for staff.
4. After a look at each step, a person opens it for volunteers and then for everyone, with another workflow. `RELEASING.md` has the steps.

**Something is wrong:** set the version to "stopped". No key is needed, and nobody else gets it. Whoever has it is offered the way back. The fix is
always a new, higher version.

## What a stolen key can do

| Stolen | Result |
|---|---|
| Client key | Signs game clients. Can't change the launcher |
| Launcher key alone | Nothing yet, because the thief also has to publish on our GitHub |
| GitHub access alone | Can stop or speed up versions we signed, or hide a new one until the file expires |
| Launcher key and GitHub access | Runs programs on every player's PC. That is why the key stays offline |

Players with a stolen key in their build need a new download by hand, since the old build trusts the old key.
