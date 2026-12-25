# Releasing client builds

At night, read only the part you need. If in doubt, do nothing: **players can always join with the official client**, which Gantry starts by
itself whenever our build is missing, withdrawn or unsafe.

Everything below starts at Actions > [Client Release](https://github.com/VanguardControl/Gantry/actions/workflows/client-release.yml) >
"Run workflow", on `master`. It stops once and asks a reviewer to approve. Then it leaves a **draft** under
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

The list is valid for 60 days, and every release or withdrawal starts a new 60. "Client List Check" fails from 30 days before the end. Then
run "Client Release" with action `renew`, approve and publish. An expired list locks nobody out: installed clients still start, everybody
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

## Sign a version of the launcher

Only somebody with a stick can do this, on their own PC, with GitHub's program `gh` signed in and this repository up to date.

1. Raise `<Version>` in `Launcher.props` and merge. An owner tags that commit `v` plus the version, such as `v0.43.0`. Wait for the draft.
2. Plug in the stick and run this, with the path of the PRIVATE file at the end:

   ```
   dotnet run --project Gantry.ReleaseTool -- sign-launcher --release v0.43.0 --key E:\gantry-launcher-PRIVATE.pem
   ```

   The very first time, add `--first yes`.
3. The tool downloads the packages, checks that our workflow built them from that tag, looks into them and shows what you sign. Compare the
   version and type it. The signed `launcher.json` is then in the draft.
4. Unplug the stick.

**Minimum version:** it locks out everybody below it, so it can only go up once a version from there on is open to everyone. Then run
`renew-launcher --key ... --minimum 0.43.0`. It makes a draft of its own.

**Renewing:** the list is valid for 120 days, and every signed version starts a new 120. Without one, run `renew-launcher --key ...`.

## Set up once

An owner clicks this on GitHub, under Settings, in this order:

1. **Actions > General**: set "Workflow permissions" to read.
2. **Rules > Rulesets**, for branches: changes to `master` only through a reviewed pull request, because the signing workflow is in there.
3. **Rules > Rulesets**, for tags: only owners may create tags that match `v*`, `lupine-*` and `client-list-*`. Don't include `client-list`
   itself, because "Client Publish" creates that one.
4. **General > Releases**: leave immutable releases off, or the file in `client-list` can't be replaced.
5. **Environments > New environment**, named `release`. Tick "Required reviewers" and add both people. Under "Deployment branches and tags"
   allow only `master`. Untick "Allow administrators to bypass".
6. Make the client key (below) and add it to that environment as the secret `LUPINE_SIGNING_KEY`.
7. Merge a pull request that puts the public key into `SS14.Launcher/lupine_signing_key`.

The environment also has the setting "Prevent self-review":

| Setting | Effect |
|---|---|
| On | The person who starts "Client Release" can't approve it. Every release, withdrawal and renewal needs both people |
| Off | The person who starts it can approve it too. One person is enough, and nobody else has looked at it |

## Keys

There are two key pairs, each made once:

| Key | Signs | Where the private half is |
|---|---|---|
| `client` | Client builds and their list | Two encrypted sticks with two people, and the secret `LUPINE_SIGNING_KEY` in the GitHub environment `release` |
| `launcher` | Launcher updates, once Gantry can update itself | Two encrypted sticks with two people, nowhere else |

Make them on your own PC, never on a build server. Plug in an encrypted stick and run this in the repository, with the stick as the last word:

```
dotnet run --project Gantry.ReleaseTool -- new-key client E:\
dotnet run --project Gantry.ReleaseTool -- new-key launcher E:\
```

On Linux the stick is a folder such as `/media/you/stick`. The tool prints the public key and tells you what to do with both files. It refuses
to write into a repository or a synced folder, never prints the private key and never overwrites one.
