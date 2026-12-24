# BigDig Launcher

One program for everybody. The role given by the administrator decides which tabs you see.

- Tester: downloads the game and plays it.
- Publisher: also sees the "Team" and "Publishing" tabs.
- Administrator: also adds and removes people and changes roles. This is the person on whose computer the team was created.

The language is taken from Windows. The RU/EN button at the top changes it.

## For players

1. Get the archive from the administrator: it contains team.txt, and the launcher cannot find the team without it. Unpack the whole archive into a permanent folder that you can write to. Keep about 40 GiB free for updates.
2. Start BigDigLauncher.exe. Open the profile at the top left, press "Copy ID" and send the ID to the administrator. You don't have to enter any code in return.
3. When the administrator adds you, the "Install" button appears. Later the same button says "Play" or "Update". Close the game before updating.

Downloading works only while the launcher is open both on your computer and on the administrator's. If the connection is lost, don't press anything: the launcher finds the administrator by itself, usually within a minute. An installed game also starts without a connection.

The administrator and publishers see whether you are online, which build you have and the version of your launcher.

The Game folder is replaced completely on every update, so don't keep your own files there. Never send the Storage folder to anybody: it contains your ID and keys.

## Branches

Besides the main build, master, the administrator can share separate branches with new features. Then a "Branch" button appears next to "Play".

- Press it, choose a branch, then press "Install". The launcher takes the matching parts from similar builds and downloads only the differences.
- Installed branches are stored separately, switching downloads nothing. The game settings are shared by all of them.
- "Remove" deletes a branch only from your computer and frees the space.
- If the administrator closes a branch, the installed game stays but gets no more updates.

To play together, use the same branch and version.

## For publishers

On the "Publishing" tab choose the finished game folder with BigDig.exe, enter a version and a description, and press "Publish". Don't close the launcher until it says "The build is published". The administrator's computer signs the build, so it must be on too.

While the build is on its way, the launcher shows how much has been sent. If something goes wrong, both you and the administrator see a red "Failed" message with the reason:

- no connection: check the internet, sending continues from the same place by itself;
- no progress, a full disk or a build that was not accepted: press "Try again".

Press "Publish" again only when the launcher asks for it.

The "Branch" field decides where the build goes. Everybody gets master as the main game, a new name creates a new branch next to it. The ▾ button shows the existing branches.

The "Team" tab shows who is online and who has which build. Only the administrator can change the list.

## For the administrator

1. Profile → "Player archive" creates a BigDigLauncher.zip for your team. One archive works for everybody.
2. Ask the player for the ID from their profile. Team → "+ Add": paste the ID, enter a name and a role. The "Edit" button changes the name and the role or removes the person.
3. Publish a build on the "Publishing" tab. Keep the launcher open while others download it. The launcher receives builds from publishers by itself and shows how much has arrived and what went wrong.
4. To close a branch you no longer need: Game → "Branch" → "Close". It is no longer shared and frees the space on your disk.

Players need launcher 0.4.0 or newer to see branches. Older launchers get only master.

What the "Build" column means:

- a number and "latest": the newest build is installed;
- a number and "outdated": an older one is installed;
- "Downloading 43%": it is being downloaded right now;
- "Not downloaded": the launcher is there, the game is not;
- "Sending a build 25%" and "Sending failed": a publisher is sending you a new build;
- "No data": the person has never connected or uses the old launcher 0.2.

The launcher version is written under the name. A yellow one is older than yours, so that person should update.

For people who are offline you see the last known state.

Give the publisher role only to people you trust: their builds go to the whole team without your confirmation. A removed person gets no new builds but keeps the downloaded game.

Make a backup of Storage/private.xml, Storage/settings.xml and the Storage/Transport folder. Without them you would have to build the team again. Never send the Storage folder to anybody.

A VPN on the administrator's computer often gets in the way: it may block the home network or send the traffic a longer, slower way. It is better to turn it off while a build is being shared.

## Launcher updates

When a new version comes out, a bar "New launcher…" appears at the top of the "Game" tab. Press "Update": the launcher downloads the new version from GitHub, replaces itself and opens again. Your ID, the team and the game stay, and an interrupted download continues. "Later" hides the bar until the next start.

Launchers older than 0.3.2 don't see new versions and have to be updated by hand once. Download BigDigLauncher.zip from https://github.com/Broke-friends/BeerDig-launcher/releases/latest, close the old launcher and replace BigDigLauncher.exe in the folder that contains Storage.

## Other

You need Windows x64 and .NET Framework 4.8. Accept the archive only from your administrator.

Files are transferred by Syncthing 2.2.0. The computers find each other through its servers, which see their IP addresses and IDs. Without a direct connection the data goes encrypted through a relay. The license and the authors are in the Engine folder, the source code: https://github.com/syncthing/syncthing/tree/v2.2.0
