# Gantry agent guidelines

Gantry is a fork of `space-wizards/SS14.Launcher` (remote `upstream`). Upstream fixes are merged in, so keep the differences easy to carry.

## Rules that don't bend

- Gantry only opens servers that say they run Lupine. Players of the official launcher must always be able to join the same servers.
- If our client is missing, withdrawn or lacks a security fix, Gantry starts the official client on that server.
- Launcher and client updates are installed only after their signature checks out. Never add a way around that.
- Passwords, tokens and device keys are never logged and never leave the player's PC, except a login going to the Space Station 14 account service.
- Anything that sends data about the player is described in the privacy policy and can be switched off.
- Never loosen the game's sandbox for a server, Lupine or not.
- Copy nothing from Starlight's launcher and don't read its code for this work. Features are built from descriptions.
- Our staff tools are private. Name none of their internals, addresses or endpoints here. The launcher reaches them only through an open service.
- No secrets, private keys or personal data in the repository, its history or its CI logs.

## Code

- New features go into new files, with `SPDX-License-Identifier: AGPL-3.0-or-later` at the top. Keep upstream's file names, project names and
  namespaces, and keep edits in upstream files small.
- Every text a player sees goes through the Fluent files in `SS14.Launcher/Assets/Locale`. Labels are in Title Case.
- Every control works with the keyboard alone and has a name for screen readers. `ScreenTests.Check` tests that for each screen it draws, so draw every
  new screen in a test. Movement stops when the system asks for reduced motion.
- Comments are short and say why, not what.
- A new error gets a code in `ERROR_CODES.md`, which a test checks.
- A database migration only adds: a new table, or a column that may be empty or has a default. Players can go back to an older version, which has
  to work with the same databases. `INSERT` names its columns.

## Building and testing

GitHub switched our workflows off once because they wasted its computers. Compile and test on a PC, not there.

- Build and test on the PC without asking each time. Leave the PC usable: `python check.py tests` may run beside other work with 3 processor cores
  and a priority below normal. Checks that open the launcher or the game wait until nothing else is building, and stop as soon as somebody starts
  the game. End only programs that you started. Keep at least 20 GB free on the system drive.
- `python check.py` lists the checks, with what each needs and does on the PC. `python check.py tests` passes before every push that changes more than
  documentation.
- One push per round. Never push to find out whether something compiles or a test passes.
- Never run a failed job again before you have read why it failed.
- Every check but `tests` and `workflows` is for when its own code changes, or once before a release. Write the reason in the pull request.
- A pull request starts one workflow, `Check`. Keep it a draft until it is ready, because drafts start nothing. Everything else on GitHub is
  started by a person who releases something. Don't add a workflow or a trigger without the owner. `python check.py workflows` looks for them.
- Wolfgate and Lupine are never tested in this repository's workflows. Only Client Release builds our client from Lupine.
- No check changes the hosts file, certificates, the firewall or other settings of the system.

## Git

- Work on a branch and open a pull request against `master`. Pass `--repo VanguardControl/Gantry` to `gh`, which otherwise picks upstream.
- Merge upstream with a merge commit, never a squash, so the next merge knows where it left off. Our own pull requests are squashed.
- A tag starting with `v` publishes a release. Only an owner makes one.
- Say plainly what was built, run or tested, and what wasn't.
