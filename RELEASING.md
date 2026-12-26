# Releasing client builds

At night, read only the part you need. If in doubt, do nothing: **players can always join with the official client**, which Gantry starts by
itself whenever our build is missing, withdrawn or unsafe.

Everything below starts at Actions > [Client Release](https://github.com/VanguardControl/Gantry/actions/workflows/client-release.yml) >
"Run workflow", on `master`. It stops once and waits for an approval, which the person who started it can give. Then it leaves a **draft** under
[Releases](https://github.com/VanguardControl/Gantry/releases). Nothing changes for players until you publish the draft.

## Upstream security fix

Once upstream marks our version as unsafe, players get the fixed official client by themselves. Nobody has to hurry.

1. In Lupine, put the fix on a `wolfgate/` branch. Keep upstream's version number, raise `LupineBuildNumber` in `MSBuild/Lupine.Version.props`,
   leave `LupineProtocol` alone and merge.
2. Do a normal release (below). In **fixes**, enter the version upstream redirects to, for example `299.2.5`. Without it, players keep
   getting the official client.
3. Do "Withdraw a build" for the old build, with the new one as **replacement**. Servers that still name the old build then work with the
   new client, without a restart.

If the fix changes the protocol or you take over upstream's new version number, skip step 3. Players get our client again once the server
is updated.

## Normal release

1. In Lupine: the commit is merged to a `wolfgate/` branch and `LupineBuildNumber` was raised. Copy the full hash.
2. Run "Client Release" with action `release` and the hash as **commit**. Tick **first** only for the very first release ever.
3. Wait for the build (about 15 minutes), then approve "Sign".
4. Open the draft. Check the build name, the five zips and `manifest.json`. Publish it, and leave "pre-release" ticked.
5. Wait until [Client Publish](https://github.com/VanguardControl/Gantry/actions/workflows/client-publish.yml) is green. Now players have it.
6. Only then update the server.

## Withdraw a build

1. Run "Client Release" with action `withdraw`, the bad **build**, and a **replacement** with the same version and protocol. Leave the
   replacement empty to give players the official client.
2. Approve, publish the draft, wait for "Client Publish" as above.

A launcher that is already open notices within 15 minutes. A running game is not stopped. A withdrawn build can't come back. Never delete
its release while a server may still name it.

## Renew the list

The list is valid for 60 days, and every release or withdrawal starts a new 60. "List Check" fails from 30 days before the end, once it exists (see
"Set up once"). Then run "Client Release" with action `renew`, approve and publish. An expired list locks nobody out: installed clients still start, everybody
else gets the official one.

## When something is red

| Message | Do this |
|---|---|
| "another release came in between" | Delete your draft and run "Client Release" again |
| "is already published" | Raise `LupineBuildNumber` in Lupine and use that commit |
| "There is no signing key", "doesn't ask for a reviewer" | See "Set up once" |
| "doesn't show up at its address" | Run the failed job again |
| Anything else | Leave the draft unpublished. Players keep what they have |

## How players get it

The launcher reads one address: `releases/download/client-list/manifest.json`. The release `client-list` always holds the current list and
nothing else. "Client Publish" replaces the file there after a person published a draft, and it refuses a list that doesn't follow the live
one. **Never edit or delete that release.** While the file is replaced, the address can be empty for a moment; launchers then use the copy
they have.

# Releasing the launcher

## Stop a bad version

One person can do this, without a key and without an approval. It takes a few minutes.

1. Actions > [Launcher Rings](https://github.com/VanguardControl/Gantry/actions/workflows/launcher-rings.yml) > "Run workflow", with the
   **version** and `stopped`.
2. Wait until it is green. If it is red, read its message. If it says "Cancelled", start it again.

From then on nobody else gets the version. The download page goes back to the highest version that is still open to everyone. Whoever has the
bad version is offered the previous one at the next check: at every start, and every four hours while Gantry is open. If it doesn't open at all,
Gantry goes back by itself after two tries.

**"can't be set to stopped":** players below the minimum version would have no version left to update to. The message says which other version to
open to everyone first. If there is none, release a fixed, higher version. Until then, players can join with the official launcher.

**The stop is refused but the version is dangerous, or the workflow itself doesn't work:** delete the file `rings.json` from the release
`launcher-info`. That stops all updates at once, for everybody. Players below the minimum version then can't join until it is back. Later, set
each version again with "Launcher Rings".

## Release a version

Only somebody with a stick can do steps 2 and 3, on their own PC, with GitHub's program `gh` signed in and this repository up to date.

1. If the release changes how updates or the starter work, run `python check.py update` on a Windows PC and on a Linux PC first. If it changes how
   servers are joined, run `python check.py join` with a clone of Wolfgate. `python check.py` says what they need.

   Then raise `<Version>` in `Launcher.props` and merge. An owner tags that commit `v` plus the version, such as `v0.43.0`. Wait for the draft.
2. Plug in the stick and run this, with the path of the PRIVATE file at the end:

   ```
   dotnet run --project Gantry.ReleaseTool -- sign-launcher --release v0.43.0 --key E:\gantry-launcher-PRIVATE.pem
   ```

   The very first time, add `--first yes`.
3. The tool downloads the packages, checks that our workflow built them from that tag, looks into them and shows what you sign. Compare the
   version and type it. The signed `launcher.json` is then in the draft. Unplug the stick.
4. Publish the draft, and leave "pre-release" ticked. Wait until
   [Launcher Publish](https://github.com/VanguardControl/Gantry/actions/workflows/launcher-publish.yml) is green. Now staff have it.
5. Run "Launcher Rings" with the version and `volunteers`. Some days later, run it again with `everyone`. That also makes it the version on the
   download page. Nothing moves on by itself.

## Raise the minimum version

It locks out everybody below it and can't go down again, so it can only go up once a version from there on is open to everyone. Players below it
don't update by themselves: Gantry shows them a window, and they can join again once they have pressed "Update Now".

1. Run `dotnet run --project Gantry.ReleaseTool -- renew-launcher --minimum 0.43.0 --key E:\gantry-launcher-PRIVATE.pem`. It makes a draft.
2. Publish the draft and wait for "Launcher Publish".

## Renew the launcher list

The list is valid for 120 days, and every signed version starts a new 120. "List Check" fails from 30 days before the end, once it exists. Then do the same as for
the minimum version, without `--minimum`. With an expired list nobody gets updates, and everything else keeps working.

## When something is red

| Message | Do this |
|---|---|
| "another release came in between" for a version | Run `gh release edit v0.43.0 --draft`, delete `launcher.json` from the draft, sign again and publish |
| The same for a launcher list | Delete that release and run `renew-launcher` again |
| "isn't signed" | Run `gh release edit v0.43.0 --draft`, then `sign-launcher`, and publish again |
| "doesn't show up at its address", "failed: HTTP" | Run the failed job again. It goes on where it stopped |
| "can't be set to" | Do what the message says, see "Stop a bad version" |
| Anything else in "Launcher Publish" | Leave it. Players keep what they have |

**Never edit or delete the release `launcher-info`**, except as described above. The two workflows look after it.

# Setting up

## Set up once

An owner clicks this on GitHub, under Settings, in this order:

1. **Actions > General**: set "Workflow permissions" to read.
2. **Rules > Rulesets**, for branches: changes to `master` only through a pull request, because the signing workflow is in there. A second
   person's approval is optional: without it, one person can keep working alone.
3. **Rules > Rulesets**, for tags: only owners may create tags that match `v*`, `lupine-*`, `client-list-*` and `launcher-info-*`. Don't
   include `client-list` and `launcher-info` themselves, because workflows create those.
4. **General > Releases**: leave immutable releases off, or the files in `client-list` and `launcher-info` can't be replaced.
5. **Environments > New environment**, named `release`. Tick "Required reviewers" and add both people. Under "Deployment branches and tags"
   allow only `master`. Leave "Prevent self-review" off and untick "Allow administrators to bypass".
6. Make the client key (below) and add it to that environment as the secret `LUPINE_SIGNING_KEY`.
7. Merge a pull request that puts the public key into `SS14.Launcher/lupine_signing_key`.
8. With the first key, bring back "List Check", which looks whether a list is about to expire and sends a mail. Until there is a key it has nothing to
   check. Get it with `git show bba0cb973d:.github/workflows/client-list-check.yml` and change its schedule to `'17 7 1,15 * *'`. Twice a month is
   enough: it warns from 30 days before the end, so at least 13 days are left.
9. For updates of the launcher: make the launcher key (below) and merge a pull request that puts its public key into
   `SS14.Launcher/launcher_signing_key`. The private one never goes to GitHub.

Everybody with write access to this repository can start "Launcher Rings". They can only open or stop versions that were signed with a stick.

One person can start, approve and publish a client release. The approval is still there, so that nothing is signed without a second, deliberate step.

## Keys

There are two key pairs, each made once:

| Key | Signs | Where the private half is |
|---|---|---|
| `client` | Client builds and their list | Two encrypted sticks with two people, and the secret `LUPINE_SIGNING_KEY` in the GitHub environment `release` |
| `launcher` | Launcher versions | Two encrypted sticks with two people, nowhere else |

Make them on your own PC, never on a build server. Plug in an encrypted stick and run this in the repository, with the stick as the last word:

```
dotnet run --project Gantry.ReleaseTool -- new-key client E:\
dotnet run --project Gantry.ReleaseTool -- new-key launcher E:\
```

On Linux the stick is a folder such as `/media/you/stick`. The tool prints the public key and tells you what to do with both files. It refuses
to write into a repository or a synced folder, never prints the private key and never overwrites one.
