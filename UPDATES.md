# How Gantry updates itself

This is the design. Until a public launcher key is in the build, all of it is off.

## Where a new version goes

The program a player starts (`Gantry.exe`, or the script `Gantry` on Linux) becomes a small **starter** that stays in its folder. New versions go
into the player's own data folder, `Gantry/launcher/versions/<version>`, and the starter runs the current one from there. If there is none, it
runs the one it came with. So no running file is ever replaced, no admin rights are needed, and it doesn't matter where Gantry was unpacked.

- **Installing:** download into a temporary folder, check, unpack, rename the folder, and only then change one small file that names the current
  version. If the PC dies at any point before that, the old version starts as if nothing had happened.
- **A version that doesn't start:** the new launcher reports to the starter once its window is open. After two tries without a report, the
  starter goes back to the previous version, and that one says so.
- **Going back:** the previous version is kept, with a button in Options. Versions below the minimum version can't be chosen.
- **During a game** nothing is checked, downloaded or changed.
- **macOS** only shows that there is a new version, with a link. Our app isn't signed by Apple, a changed bundle can be blocked, and we have
  no Mac to test on.

## What is signed

One file, `launcher.json`, signed with the **launcher** key. It holds a serial number that may not go down, an expiry date, the minimum version,
and for each version the size and SHA-256 of each package. The packages need no signature of their own.

- The signed text starts with a line that says it is for the launcher. The client list has none, and the two public keys must differ, which a
  test checks. So neither key can stand in for the other.
- **Expiry: 120 days**, because renewing takes one of the two sticks. After it nothing new is installed, Options says that Gantry can't check
  for updates, and everything else keeps working.
- **Minimum version:** below it Gantry updates before it opens a server. If that fails, it shows the download link instead. This uses the
  "out of date" window that the official launcher already has.
- Without a file fetched just now, nothing is installed. The stored copy only serves to notice an older serial number.

## Where it is published

In the release with the fixed tag `launcher-info`, like the client list. Next to `launcher.json` lies `rings.json`, which is **not** signed. It says how
far each version may go: staff, volunteers or everyone, or that it is stopped. A person changes it with a workflow and without the key.

Whoever takes over our GitHub could therefore speed up or hold back versions that we signed, and nothing else.

## A release

1. An owner pushes a `v` tag. CI builds the packages, records where they came from (GitHub's build attestation) and makes a draft.
2. On their own PC, a key holder runs `Gantry.ReleaseTool`. It downloads the draft's packages, checks with GitHub that this repository's workflow
   built them from that commit, shows names, sizes and checksums, asks, and signs with the key from the stick. Then it uploads `launcher.json` to
   the draft.
3. Somebody publishes the draft. A workflow checks everything again and makes it live for staff.
4. After a look at each step, a person opens it for volunteers and then for everyone.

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
