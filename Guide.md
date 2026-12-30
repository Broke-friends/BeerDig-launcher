# BigDig Launcher

One program for everybody. The role given by the administrator decides which tabs you see.

- Tester: downloads the game and plays it.
- Publisher: also sees the "Team" and "Publishing" tabs.
- Administrator: also adds and removes people and changes roles. This is the person on whose computer the team was created.

The language is taken from Windows. The RU/EN button at the top changes it.

## For players

1. Download BigDigLauncher.zip with the link from your invitation and unpack the whole archive into a permanent folder that you can write to. Keep about 40 GiB free for updates.
2. Start BigDigLauncher.exe, paste the key from the invitation, enter your name and press "Join". You can paste the whole letter, the launcher finds the key in it.
3. The "Install" button appears. Later the same button says "Play" or "Update". Close the game before updating.

For smaller updates, update the launcher on both the administrator's and the player's computers. For large games, the launcher compares an index of the latest build with the installed version on the same branch. You can skip releases. The Game tab shows the download size and how much can be reused before you press Update. The index and protocol overhead are extra. Speed and remaining time are estimates based on transfer progress.

First installs, repairs, older launchers and builds without an index use standard synchronization. Keep enough free space for the download and a complete copy of the new build. The existing game stays in place during reconstruction and verification.

While downloading, press "Pause" on the Game tab. You can close the launcher and press "Resume" later. The controls in the branch list affect only their own row. Other downloads continue.

After a network switch the launcher automatically reconnects, checks saved blocks and downloads the missing ones. A manual pause stays in effect until you press "Resume".

To cancel, choose "Cancel download". Cancelling a first installation removes temporary files. Cancelling an update keeps your installed game and cached files until you choose "Update" again. During file verification, use "Cancel install".

To free up space, close the game, choose "Remove build" and confirm. Cancel any active download for that branch first. This removes the selected branch's local game files and keeps your profile and other branches. The administrator's published copy stays available to players.

A key is for one person and works once. If you have changed your computer, ask the administrator for a new one.

If you got an archive with a team.txt file instead of a key: unpack it, open the profile at the top left, press "Copy ID" and send the ID to the administrator.

You can change your name in the profile, the administrator and publishers see it. Two people cannot have the same name. The game itself takes your name from Steam.

If your access has a last day, you see it on the "Game" tab and in the profile. After that day the game does not start until the administrator prolongs the access. The downloaded files stay. Without a connection to the administrator a tester's game works for several days, usually three. Then you have to open the launcher once while the administrator is online.

Downloading works only while the launcher is open both on your computer and on the administrator's. If the connection is lost, don't press anything: the launcher finds the administrator by itself, usually within a minute. An installed game also starts without a connection, a tester's game within those several days.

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

Click "Cancel upload" next to the progress indicator during preparation or transfer. The administrator can click "Cancel transfer" even during file verification. Use the counter to switch between concurrent uploads. Check the name, branch and version before cancelling. If disconnected, the launcher saves your cancellation. Open both launchers and wait for confirmation before submitting another build. The published version and installed games stay intact.

Update both launchers for two-way cancellation. Once all files arrive, the publisher's launcher automatically confirms delivery. After that only the administrator can cancel, until publication starts.

While the build is on its way, the launcher shows how much has been sent. If something goes wrong, both you and the administrator see a red "Failed" message with the reason:

- no connection: check the internet, sending continues from the same place by itself;
- no progress, a full disk or a build that was not accepted: press "Try again".

Press "Publish" again only when the launcher asks for it.

The "Branch" field decides where the build goes. Everybody gets master as the main game, a new name creates a new branch next to it. The ▾ button shows the existing branches.

The "Team" tab shows who is online and who has which build. Only the administrator can change the list.

## For the administrator

The launcher automatically indexes published builds of 64 MiB or more, including existing releases. Allow extra temporary disk space for each distinct set of missing pieces. Players who need the same pieces share a single packet. Keep the launcher open during updates.

A new team is created once: start the launcher and press "Create my own team" instead of entering a key. This computer becomes the administrator.

1. Team → "Keys" → "+ Create": write who the keys are for, one person per line, or just a number. "Copy" puts a complete invitation with the link and the key into the clipboard, ready to send. Your launcher must be open when the person joins.
2. The "Edit" button changes the name, the group and the role or removes the person. It also shows the previous name.
3. Publish a build on the "Publishing" tab. Keep the launcher open while others download it. The launcher receives builds from publishers by itself and shows how much has arrived and what went wrong.
4. To close a branch you no longer need: Game → "Branch" → "Close". It is no longer shared and frees the space on your disk.

It also works without keys: Profile → "Player archive" creates an archive with a team.txt file, the player sends you the ID from their profile, and you paste it into Team → "+ Add".

### Groups of testers

The button with the name of the group is at the top left of the "Team" tab. It switches between groups and creates new ones. The team itself has no end date and sees all branches. A group of testers has its own rules:

- the last day of access. You can move it at any time, no new keys are needed;
- how many days the game works without a connection to you. If your computer is off for longer, the testers' game does not start until you are online;
- which branches are available. A new branch does not get into the group by itself.

Testers don't see the team list or each other. A tester cannot be a publisher.

"Keys" → "Save the list" creates a CSV table with the keys for a mail service. These keys work, so keep the file private.

To close the access of one person, press "Edit" → "Close the access now". Clear the date to give the access back. "New key" is for somebody who has changed their computer: the name and the group stay, and the old computer leaves the list as soon as the key is used.

The launcher checks the date. To make the game check it too when it is started without the launcher, you need a build with such a check: the launcher puts a signed file, pass.xml, next to BigDig.exe.

Players need launcher 0.4.0 or newer to see branches. Older launchers get only master.

What the "Build" column means:

- a number and "latest": the newest build is installed;
- a number and "outdated": an older one is installed;
- "Downloading 43%": it is being downloaded right now;
- "Not downloaded": the launcher is there, the game is not;
- "Sending a build 25%" and "Sending failed": a publisher is sending you a new build;
- "No data": the person has never connected or uses the old launcher 0.2.

"No access" under a name means that the access of this person has ended.

The launcher version is written under the name. A yellow one is older than yours, so that person should update.

For people who are offline you see the last known state.

Give the publisher role only to people you trust: their builds go to the whole team without your confirmation. A removed person gets no new builds but keeps the downloaded game. For a tester, close the access first.

Make a backup of Storage/private.xml, Storage/settings.xml and the Storage/Transport folder. Without them you would have to build the team again. Never send the Storage folder to anybody.

A VPN on the administrator's computer prevents direct connections, and the builds reach the players slowly, through a relay. The launcher notices the VPN and shares the builds through the home network, past it. All other programs keep using the VPN. Your row on the Team tab then says "sharing past the VPN", and the "Past the VPN" button in the profile switches this off. If the VPN forbids such connections, the builds go through it, more slowly. If it is a work VPN, first find out whether going around it is allowed.

## Launcher updates

When a new version comes out, a bar "New launcher…" appears at the top of the "Game" tab. Press "Update": the launcher downloads the new version from GitHub, replaces itself and opens again. Your ID, the team and the game stay, and an interrupted download continues. "Later" hides the bar until the next start.

Launchers older than 0.3.2 don't see new versions and have to be updated by hand once. Download BigDigLauncher.zip from https://github.com/Broke-friends/BeerDig-launcher/releases/latest, close the old launcher and replace BigDigLauncher.exe in the folder that contains Storage.

## Other

You need Windows x64 and .NET Framework 4.8. Accept the archive only from your administrator.

Files are transferred by Syncthing 2.2.0. The computers find each other through its servers, which see their IP addresses and IDs. Without a direct connection the data goes encrypted through a relay. The license and the authors are in the Engine folder, the source code: https://github.com/syncthing/syncthing/tree/v2.2.0
