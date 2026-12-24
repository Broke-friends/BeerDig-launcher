# BigDig Launcher

A Windows x64 launcher for the closed testing of BigDig. Builds are shared from the administrator's computer, no separate server is needed. Everybody uses the same program, and the role decides which tabs are visible.

[Download](https://github.com/Broke-friends/BeerDig-launcher/releases/latest) · [Guide](Guide.md) · [Инструкция на русском](Guide.ru.md)

![Game page](docs/Launcher.png)

The interface is in English and Russian. The launcher takes the language from Windows, and the RU/EN button at the top changes it.

## Roles

| | Tester | Publisher | Administrator |
|---|---|---|---|
| Download, update and play the game | yes | yes | yes |
| See who is online and who has which build | | yes | yes |
| Publish builds | | yes | yes |
| Add people and change roles | | | yes |

The administrator is the one whose `Storage` folder holds the private key of the team, `private.xml`. Their launcher signs the builds and must stay open while others download. Builds from publishers are signed automatically after an integrity check.

![Team page](docs/Team.png)

## Getting started

1. Unpack the archive from the latest release and open `BigDigLauncher.exe`. It offers to create a team: this computer becomes the administrator.
2. **Profile → Player archive** creates a `BigDigLauncher.zip` for this team. It contains the program and `team.txt` with the administrator's ID and the fingerprint of the public key.
3. A player sends the ID from their profile, and the administrator adds it on the **Team** tab.
4. On the **Publishing** tab choose the folder of a finished game with `BigDig.exe`, enter a version and publish it.

The `Storage` folder contains keys, settings and game files. Never publish it, and keep a backup.

## How the connection works

Files are transferred by Syncthing 2.2.0. It starts once together with the launcher. Installing, publishing and team changes are applied to the running network through its local API: a restart used to break the connection, and recovery took up to seven minutes.

- `bigdig-test`: the master build, from the administrator to the players.
- `bd-branch-*`: builds of the other branches. A player joins such a folder only when downloading that branch.
- `bd-user-*`: a signed profile with the name and the role. Publishers also receive the team list in it.
- `bd-push-*`: a build from a publisher, to the administrator.
- `bd-state-*`: which build a player has, to the administrator.

If a player's process disappears without saying goodbye (this happens behind a relay or a VPN), the administrator keeps a dead connection that blocks the new one. On every start the launcher puts a new mark into the device name. When the mark changes, the administrator knows about the restart and drops the old connection at once.

Branches are stored in `Storage/Branches/<key>`, master is directly in `Storage`. `Transfer` holds the received files and `Game` the installed game. They are hard links to the same data, so only one copy takes up space. Syncthing builds a new branch from matching blocks of the other folders and downloads only the rest.

## Launcher updates

At the start and then every five minutes the launcher asks GitHub for the latest release of this repository. If it is newer, a bar with an "Update" button appears at the top. The button downloads `BigDigLauncher.zip`, compares its SHA-256 with the one on GitHub, replaces the program and restarts it.

Releases are made by GitHub: [release.yml](.github/workflows/release.yml) runs after every merge into `main`, builds the program, runs all the tests and publishes `BigDigLauncher.zip`. If a test fails, there is no release. Changes in documentation alone do not start it.

- The number grows by itself: 0.4.0 is followed by 0.4.1. To start a new series, raise `AppVersion` in `Release.cs`, for example to 0.5.0.
- Commit titles go into the release description.
- Check your changes before merging: `./Build.ps1 -NetworkTest`.

Every release is offered to all players right away, so keep unfinished work in a separate branch.

The repository is public, so build release archives without `-Team`: the administrator's ID from `team.txt` can be used to find their IP address. If a new version contains another Syncthing, the launcher asks to install it by hand.

## Building

You need Windows x64, PowerShell, .NET Framework 4.8 and the .NET SDK 8 or newer with Roslyn. The SDK that comes with Unity also works.

```powershell
./Build.ps1
```

The script downloads [Syncthing 2.2.0](https://github.com/syncthing/syncthing/releases/tag/v2.2.0), checks its SHA-256, builds the program and opens every page for three roles in both languages. The result is `dist/BigDigLauncher.zip`.

- `-Team <path to team.txt>` ties the archive to a team. Send such an archive only to your players.
- `-Version 1.2.3` sets the version number, the release workflow uses it.
- `-Archive` takes a local Syncthing archive, `-SdkRoot` is the folder with dotnet.exe and sdk.

`-NetworkTest` adds network tests, about a minute:

- `live`: installation, roles, updates, the list of builds, protection against changed files. The connection must not drop.
- `branches`: several branches side by side, switching, removing and closing.
- `window`: real windows of the administrator and a player, operated through their buttons.
- `progress`: the percentage the administrator sees inside a large file.
- `update`: updating the launcher, including a changed archive and a foreign address.
- `ghost` and `ghost-old`: a dead connection with and without the fix.

Two more tests are started separately. `dist/Test.exe <syncthing.exe> relay` checks the connection through real Syncthing servers after the administrator restarts. `dist/Test.exe <syncthing.exe> github` downloads and checks the latest release.

Every text in the code is written in both languages: `L("Играть","Play")`. The page test fails if an English page shows Russian text.
