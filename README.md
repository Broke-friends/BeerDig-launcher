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
| Add people, create keys and groups, change roles | | | yes |

The administrator is the one whose `Storage` folder holds the private key of the team, `private.xml`. Their launcher signs the builds and must stay open while others download. Builds from publishers are signed automatically after an integrity check.

![Team page](docs/Team.png)

## Getting started

1. Unpack the archive from the latest release and open `BigDigLauncher.exe`. It asks for a key. Press **Create my own team** instead, and this computer becomes the administrator.
2. On the **Publishing** tab choose the folder of a finished game with `BigDig.exe`, enter a version and publish it.
3. **Team → Keys → Create** makes one key per person. **Copy** gives a complete invitation with the download link and the key.
4. The player downloads the launcher from the latest release, pastes the key and joins.

People can also join without a key. **Profile → Player archive** creates an archive with `team.txt`, the player sends the ID from their profile, and the administrator adds it on the **Team** tab.

The `Storage` folder contains keys, settings and game files. Never publish it, and keep a backup.

## Groups, keys and dates

The team has access to every branch without an end date. A group of testers has a last day, a number of days without a connection and a list of branches. These rules are applied on the administrator's side: builds are not shared with a person whose access has ended.

A key is `BIGDIG` and 125 characters of Base32: the version, the administrator's ID, the fingerprint of the public key, an 80-bit secret and a checksum. The launcher does not send the secret itself. It sends SHA-256 of the secret and its own device ID, so the value is useless on another computer. An unknown computer shows it in its device name, and the administrator's launcher accepts it if the key is not used yet. The administrator's launcher stores the keys in `Storage/settings.xml`. The player's launcher keeps its key in the same file until the administrator answers.

![Keys page](docs/Keys.png)

### pass.xml

The launcher puts `pass.xml` next to every installed `BigDig.exe`. A test build can check it at the start, also when it is started without the launcher:

```xml
<package>
  <public>RSA public key, RSACryptoServiceProvider.ToXmlString(false)</public>
  <data>Base64 of the UTF-8 text of the pass</data>
  <signature>Base64, RSA PKCS#1 v1.5 with SHA-256 over the bytes of data</signature>
</package>
```

```xml
<pass id="device ID" name="..." group="..." issued="2026-12-24T12:00:00Z" valid="2026-12-27T18:00:00Z" until="2027-01-31T21:00:00Z" />
```

1. SHA-256 of the text in `public`, in upper-case hex, must be equal to the fingerprint of the team, the second part of `team.txt`. Build this fingerprint into the game.
2. The signature must match.
3. The current time must be earlier than `valid` and `until`. A missing attribute means that there is no such limit. Members of the team have neither of them.

`valid` is the limit without a connection. While the administrator is online, the launcher receives a new pass four times a day. Take the time from Steam rather than from the clock of the computer.

## How the connection works

Files are transferred by Syncthing 2.2.0. It starts once together with the launcher. Installing, publishing and team changes are applied to the running network through its local API: a restart used to break the connection, and recovery took up to seven minutes.

- `bigdig-test`: the master build, from the administrator to the players.
- `bd-branch-*`: builds of the other branches. A player joins such a folder only when downloading that branch.
- `bd-user-*`: a signed profile with the name, the role and the pass. Publishers also receive the team list in it.
- `bd-push-*`: a build from a publisher, to the administrator.
- `bd-state-*`: which build a player has, the name they want and a new key, to the administrator. It is one small file, anything larger is not received.

If a player's process disappears without saying goodbye (this happens behind a relay or a VPN), the administrator keeps a dead connection that blocks the new one. On every start the launcher puts a new mark into the device name. When the mark changes, the administrator knows about the restart and drops the old connection at once.

Two computers behind home routers connect directly over QUIC: each engine asks a STUN server for its outside address, announces it, and both sides dial at the same time. A relay is only the fallback. In Syncthing the STUN client is switched on together with the router mapping (`natEnabled`), so the launcher enables both and stops the search for UPnP and NAT-PMP with a negative timeout. The settings of a router are never changed.

A VPN on the administrator's computer takes the default route and hides the computer behind its own servers, so direct connections fail. When the default route belongs to a virtual adapter and a real network card has a gateway, the launcher binds the engine to the address of that card (`Route.cs`). QUIC listens on this address. Syncthing cannot choose an adapter for relays, discovery and outgoing TCP, so they go through a small SOCKS5 proxy inside the launcher, which opens its connections from the same address. It listens on 127.0.0.1 only and asks for a random password. If the proxy cannot connect, Syncthing connects in the usual way. Nothing is changed in Windows or in the VPN, and the players are not affected.

Each branch has its own Pause and Resume controls. Pausing keeps the transfer folder, partial files and the download mode across restarts. On a network change the player reconnects to the administrator and Syncthing checks which blocks are already on disk. Clients retain temporary blocks for up to 30 days.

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

`-NetworkTest` adds network tests, one or two minutes:

- `live`: installation, roles, updates, the list of builds, protection against changed files. The connection must not drop.
- `branches`: several branches side by side, switching, removing and closing.
- `access`: keys, groups, names and roles.
- `terms`: the end of the access, days without a connection, moving to another group and to another computer.
- `desk`: the whole way of a tester in real windows, from the invitation to the end of the access.
- `window`: real windows of the administrator and a player, operated through their buttons.
- `resume` checks block reuse after a network change, simultaneous branches, and a paused update across a restart.
- `download` checks the pause, resume, cancel and removal buttons in the player window.
- `delta` checks incremental downloads, restarts and verification of reconstructed builds.
- `detour` checks that the administrator's traffic leaves from the chosen address, and switching this off.
- `progress`: the percentage the administrator sees inside a large file.
- `upload`: a publisher's build with a lost connection, damaged and missing files.
- `update`: updating the launcher, including a changed archive and a foreign address.
- `ghost` and `ghost-old`: a dead connection with and without the fix.

Two more tests are started separately. `dist/Test.exe <syncthing.exe> relay` checks the connection through real Syncthing servers after the administrator restarts. `dist/Test.exe <syncthing.exe> github` downloads and checks the latest release.

Every text in the code is written in both languages: `L("Играть","Play")`. The page test fails if an English page shows Russian text.
