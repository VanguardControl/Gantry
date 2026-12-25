# Gantry

Gantry is a launcher for Space Station 14 servers that run the [Lupine](https://github.com/VanguardControl/Lupine) engine, such as
[Wolfgate](https://github.com/VanguardControl/Wolfgate). It signs you in with your Space Station 14 account, downloads and updates the game, and
starts it with a client built from Lupine.

Gantry is a fork of the [official launcher](https://github.com/space-wizards/SS14.Launcher). It is not made or endorsed by Space Wizards. The same
servers can be joined with the official launcher, which you need for every other server.

**Status:** early work. There is no release yet.

## Next to the Official Launcher

Both launchers can be installed and run at the same time. Gantry keeps its settings, logins, downloads and logs in a `Gantry` folder of its own, so
you sign in once more. The game's own settings and the hardware ID that server bans use are shared, because the game client manages those.

Gantry doesn't register itself for `ss14://` and `ss14s://` links.

## Building

You need the .NET 10 SDK, version 10.0.403 or a later 10.0.4xx.

```
git clone --recursive https://github.com/VanguardControl/Gantry.git
cd Gantry
dotnet build
dotnet test SS14.Launcher.Tests/SS14.Launcher.Tests.csproj
```

`SS14.Launcher.ScreenTests` draws the launcher's screens without a display. The `Screens` workflow keeps the pictures of every pull request as an artifact, and
`GANTRY_RENDER_DIR` sets the folder for them on your own PC.

Set `GANTRY_APPDATA_NAME=launcherTest` to keep a development build away from your own launcher's data.
`publish.py` packs a release. The numbers in error messages are explained in [ERROR_CODES.md](ERROR_CODES.md).

## License

- Gantry's own files and changes are under the GNU Affero General Public License, version 3 or (at your option) any later version. See
  [LICENSE](LICENSE).
- Code from the official launcher stays under its MIT license. See [LICENSE.txt](LICENSE.txt).
- The logo, the icon, the background and the fonts have licenses of their own, listed in
  [attribution.yml](SS14.Launcher/Assets/attribution.yml).

New files start with `SPDX-License-Identifier: AGPL-3.0-or-later`.
