# Norse Launcher

Desktop launcher for Windows, macOS and Linux (Avalonia, .NET 10). It is Norse Games' launcher, not one game's:
it lists the games, and for each one installs and updates it, shows the subscription status and starts it. Vaesen
is the first game in it.

```
NorseGames.Launcher.slnx
NorseGames.Launcher.Core/        No UI: game catalog, manifest, update sources, updater, game start, settings, subscription
NorseGames.Launcher/             The Avalonia window (MainWindow.axaml) and its view models
NorseGames.Launcher.Publisher/   Command-line tool that turns a packaged build into what the update host serves
NorseGames.Launcher.Tests/       Updater tests (folder and HTTP), and tests that drive the real window headless
Publish.ps1                      Builds the launcher as one file per platform
```

## Running

```powershell
dotnet run --project NorseGames.Launcher
```

```powershell
dotnet test
```

The window tests save screenshots to `NorseGames.Launcher.Tests\bin\Debug\net10.0\Screenshots`.

## The launcher and its games

The window has the list of games on the left and the chosen game's page on the right. `MainViewModel` is the
launcher: the list, which game is shown, the launcher's own settings (the update server) and its own updates.
Each game has a `GameViewModel`: its state, the Install/Update/Play button, its subscription and its options
(install folder, launch options, verify files). Games install, update and run independently of each other.

The games come from the catalog, a document on the update host: `catalog/<channel>.json`. Its source is
`Launcher\Catalog\<channel>.json` in this repository. The launcher opens with the catalog it read last (kept
next to its settings), then reads the host's and makes its list match. Until it has read one it lists Vaesen,
the one game it had before there was a catalog. To add a game, with no new launcher:

1. Add an entry to `Launcher\Catalog\live.json`: `id` (lowercase letters, digits and `-`; never changes), `name`,
   `tagline`, `sortOrder`, and optionally `platforms` (`Win64`, `Linux`, `Mac`; all when left out) and
   `visible: false` to hold it back. Its builds go under `games/<id>/` on the host unless `hostPath` says otherwise.
2. Publish its builds with `--catalog Catalog\live.json --game <id>` (`NorseGames.Launcher.Publisher`). The
   publisher writes the catalog next to the build, and `ReleaseClient.ps1` uploads it after the manifest.

A picture for the list is still built in (`NorseGames.Launcher\Assets\Games\<id>.png`, 256×256); a game without
one shows the first letter of its name.

## What's new, and how the servers are

A game's page shows a card with the newest entry of `{root}/news/{game}.json`; **Read more** opens them all. The launcher's
own are under the version number at the bottom left. Nobody has to write them: the release scripts (`Scripts\ReleaseClient.ps1`,
`Publish.ps1 -Upload`) leave the release's commits in `launcher/news-source/` (private), and the Nexus has Claude turn them into
an entry in every language the launcher speaks. On the Nexus, under **Video game**, the host can change the words, hide an
entry, give it another picture, or write one. An entry without a picture shows `Assets/News/default.jpg`.

`{root}/status.json` says how the servers are (also set on that page, and by `DeployServer.ps1` while it replaces them). The launcher reads it
every minute and asks the API's `/health`: a line under the top bar tells of maintenance or trouble. A missing file means all is
well. The documents, and the API calls the launcher makes, are described in `Docs\Contract.md`.

Every game page looks the same for now (the name as headline, the tagline, one backdrop); art per game is not there yet.

## How updates work

The update host is plain static files, the same layout in an S3 bucket behind CloudFront and in a local folder:

```
{root}/{game}/{channel}/{platform}/manifest.json                      version, executable, and every file with size and SHA-256
{root}/{game}/{channel}/{platform}/versions/{version}/manifest.json   the same for every build published, kept for rollback
{root}/objects/{aa}/{sha256}                                           file contents, named by their hash
{root}/launcher-updates/                                               the launcher itself, see below
```

`{game}` is the game's `HostPath`: `games/<id>`. Vaesen was there before the launcher had more than one game and
stays at the root, so its manifests are `{root}/live/Win64/manifest.json` as before and nothing on the host had to
move. `channel` is `live`; `platform` is Unreal's name: `Win64`, `Mac` or `Linux`. Objects are shared by all games.

- For each game the launcher fetches the manifest for its platform and compares it with the one saved at the last install
  (`<install folder>\.launcher\installed.json`).
- Only files whose hash changed are downloaded. Each is checked against its SHA-256 before it replaces the old file.
- Downloads go to `.launcher\downloads\<sha>.part` and are resumed with an HTTP Range request after a pause,
  a dropped connection or a restart.
- Files the new build no longer has are deleted.
- **Verify files** (the game's options, behind the gear next to Play) hashes everything on disk and downloads again what is damaged or missing.
- If the host cannot be reached, an installed game can still be played.

Objects never change once uploaded, so they can be cached forever; only `manifest.json` must not be cached.

## Releasing a Vaesen build

One command packages the client, uploads it and records the release:

```powershell
Scripts\ReleaseClient.bat -Version 0.4.0
```

| Option | Meaning |
|---|---|
| `-Platform Win64\|Mac\|Linux` | Default `Win64`. Linux is cross-compiled (needs Epic's Linux toolchain). Mac is packaged on a Mac and released with `-BuildDir`. |
| `-BuildDir <folder>` | Release a build that is already packaged, instead of packaging. Its ProjectVersion must be the `-Version` given. |
| `-Required` | Clients older than this version are turned away by the API once it is out. |
| `-ReleaseDate <date>` | Schedule it: the build is uploaded and recorded, but launchers get it only after `-Promote`. |
| `-Promote` | Make an uploaded version the one launchers install. Also how to roll back to an older version. |
| `-Notes "..."` | Kept with the release in the history. |
| `-SkipUpload`, `-SkipRegister` | Stop before S3, or leave the API alone. |

Settings (`Scripts\Config.local.bat`): `VAESEN_API_URL`, against production `VAESEN_ADMIN_TOKEN`, and
`VAESEN_RELEASE_BUCKET` to upload somewhere else than `vaesen-game-builds`.

What it does:

1. Writes the version to `ProjectVersion` in `VaesenGame\Config\DefaultGame.ini`. The client sends it to the API with
   every request; commit the change with the release.
2. Packages the client (`Scripts\PackageClient.bat Shipping <Platform>`).
3. Runs `NorseGames.Launcher.Publisher --game vaesen`, which writes into `Builds\Publish`: the objects, `manifest.json`, and a copy
   under `versions\<version>\manifest.json` that is kept for rollback. `.pdb` files and Unreal's `Manifest_*.txt`
   are left out.
4. Uploads to S3, objects first and the manifest last, so players never see a manifest whose files are not there yet.
   Only files that changed since earlier releases are uploaded.
5. Records the release in VaesenAPI (`POST /api/game-version/{platform}/releases`), which keeps the history per
   platform; see `VaesenAPI\README.md`.

To try the launcher without AWS, run with `-SkipUpload -SkipRegister` and put `Builds\Publish` in the launcher's
Settings as the update server.

## Packaging per platform

| Platform | Packaged on | One-time setup | Command |
|---|---|---|---|
| Win64 | Windows | none | `Scripts\PackageClient.bat Shipping` |
| Linux | Windows (cross-compiled) | `Scripts\SetupLinuxToolchain.bat`, then `Scripts\BuildEditor.bat` with the editor closed | `Scripts\PackageClient.bat Shipping Linux` |
| Mac | a Mac | the same source engine built there, Xcode, `UE_ROOT` set (see `Scripts/PackageClient.sh`) | `Scripts/PackageClient.sh Shipping` |

- **Linux**: `SetupLinuxToolchain.bat` installs the toolchain version the engine asks for
  (`Engine\Config\Linux\Linux_SDK.json`; `v26_clang-20.1.8-rockylinux8` for UE 5.8, about 1 GB to download) to
  `<engine drive>:\UnrealToolchains`. The editor has to be rebuilt once afterwards: it only gets its Linux cooking
  support when it is built with the toolchain present.
- **Mac**: Unreal cannot build Mac binaries on Windows. To release from the Mac, run
  `pwsh Scripts/ReleaseClient.ps1 -Version x.y.z -Platform Mac` there (needs PowerShell 7, the .NET SDK and the
  AWS CLI), or copy the packaged build over and pass `-BuildDir` on Windows. Signing and notarizing the `.app` is
  not set up; without it macOS warns on first start.
- **Voice** works on Windows only for now: the LiveKit bridge (`Scripts\SetupVoice.bat`) is built for Win64, and
  on other platforms `VaesenVoice` compiles to a module that reports voice as unavailable.

## Where the update address comes from

In order: the `NORSEGAMES_UPDATE_URL` environment variable (`VAESEN_UPDATE_URL` still works), the address in
Settings, then
`LauncherSettings.DefaultUpdateUrl`, which is the CloudFront address below.

| | |
|---|---|
| S3 bucket | `vaesen-game-builds` (eu-central-1), private: only CloudFront can read it |
| CloudFront | distribution `E2FWC5BFOBCWP4`, `https://d1hhrw115qinj1.cloudfront.net`, Europe and North America edges |

Settings are saved in `%APPDATA%\Norse Games\Launcher\settings.json` (`~/.config` on Linux,
`~/Library/Application Support` on macOS): the update server, the game shown last, and per game the install folder
and launch options. A game installs to `%LOCALAPPDATA%\Norse Games\Games\<name>` unless changed.

## Accounts

Players sign in with one Norse Games account (Auth0), with an e-mail address and a password: Google and Discord
are switched off for the application in Auth0, because the game's own login screen signs in to the same account and
can only ask for an address and a password. The account area is at the bottom of the game list: **Sign in** and
**Create account** open the launcher's own forms over the window (`MainViewModel`, `AccountFormKind`).

- **Sign in** sends the address and password to Auth0's token endpoint (the password grant, held to the connection
  `Username-Password-Authentication`; `AccountService.SignInWithPasswordAsync`).
- **Create account** asks for first name, last name, address, country of residence and a password (twice), sends
  them to Auth0's `dbconnections/signup` and signs in (`SignUpAsync`). The country goes into the user's
  `user_metadata.country` as a two-letter code; the list is the system's (`Country.All`). Auth0 then mails a link to
  confirm the address.
- **Forgot your password?** asks Auth0 to mail a link (`dbconnections/change_password`); the new password is chosen
  on Auth0's page, which that link opens.

The password is typed into the launcher and sent to Auth0 over TLS; it is kept nowhere and written to no log. The
mails come from Auth0, which on this tenant still uses its built-in test sender: fine for trying things, but it is
limited and says Auth0, so set up a mail provider in Auth0 (Branding > Email Provider) before real players come.
Signing in through the browser (OAuth authorization code with PKCE, `AccountService.SignInAsync`) is still in the
code and tested, but no button leads to it.

The refresh token stays in the system's store for secrets (`CredentialStore.cs`: Windows Credential
Manager, the macOS keychain through `security`, the Linux Secret Service through `secret-tool`), never in a file;
on a Linux machine without `secret-tool` the player is signed in until the launcher closes. **Sign out** removes it
and revokes it at Auth0.

The tenant and the launcher's client id are in `AccountSettings` (`DefaultAuthority`, `DefaultClientId`), or in
`NORSEGAMES_AUTH_AUTHORITY` and `NORSEGAMES_AUTH_CLIENT_ID` for a development tenant. **Without a client id the
launcher shows no account area.** The Auth0 application has to be:

- type **Native**, with **Refresh Token** among its grant types and refresh token rotation on;
- **Allowed Callback URLs**: `http://127.0.0.1:51789/callback, http://127.0.0.1:51790/callback, http://127.0.0.1:51791/callback`.

- allowed to use the **Vaesen API** (`https://api.vaesen.game`, in the API's **Application Access** tab), which has
  **Allow Offline Access** on. The launcher asks for its tokens for that API (`AccountSettings.DefaultAudience`,
  or `NORSEGAMES_AUTH_AUDIENCE`): the store takes no others.

Not there yet: nothing requires an account (Play works signed out, and without owning the game), the game does not
get the sign-in (it has its own stand-in login), and the subscription below does not look at the account.

## Store

The bar at the top is the same everywhere: **Shop** on the left; friends, the bell and the player's account on the right
(**Settings** and **Sign out** are in the menu under the name). The list on the left is the games.

Signed in, **Shop** shows everything Norse Games sells (`ShopViewModel`, `Store.cs`, `StoreItemViewModel`, and each game's
shelves in `GameViewModel`): a section per game, those with something to buy first and those that are only announced last,
and **All / one game** to choose between once there is more than one. Products whose game is not in the catalog are not
shown. Under that choice is a search: every word must be in a product's name, description, kind or game,
whatever the case or accents. It searches within the game that is chosen and is forgotten when the shop is opened anew. A section shows the game as a wide card with its price and **Buy now**, and under it the
yearly subscription (**Subscribe**; once active, when it renews or ends and **Manage**, which opens Stripe's page for
cancelling or changing card) and the mysteries as cards with a price and **Buy**. A mystery is locked until everything
it needs is owned and says what that is ("Needs Vaesen", "Needs The Dance of Dreams"); what is owned says "In your
library". A game's own page shows a small prompt that opens the shop at that game while something is
missing ("Vaesen is not in your library yet."). A product without a picture shows the first letter of its name, and the descriptions are the API's (`Store:Products` in its settings).
Buy first shows what is bought and the terms of purchase (`OrderViewModel`, `GET api/store/terms`), which have to be
accepted every time. For a subscription there is a step before the terms: each mystery that is out, with a tick or a cross
and why (the `offer` the API gives with the product), and what today's price is made of. It then asks the API for a payment page (`POST api/store/checkout`, with the version that was accepted), opens it in the system browser (Stripe Checkout: the launcher never sees a card) and
asks every few seconds whether the payment has arrived (`POST api/store/purchases/{id}/confirm`), for up to half an
hour or until the player presses Cancel. A payment made after that is found the next time the store is read.

Products, prices and who owns what all come from the API (VaesenAPI/README.md, "The store"); the launcher keeps
none of it. The API is at `StoreSettings.DefaultApiUrl`, or `NORSEGAMES_API_URL` for one on this machine.

The label at the top of a game's page shows the player's own subscription ("Active", "Payment needed") and is hidden without
one.

**Give as a gift** buys something for a friend (they have it as soon as it is paid, and are told who it is from) or gives a code to
send to anyone. **Codes and gifts**, at the top of the shop, is where a code is used and where the codes one has bought are.

## The player's account

**Your account**, in the menu under the name (`AccountPageViewModel`, `AccountClient.cs`): change the NorseID (every 30 days) or the
address, have a mail sent to choose a new password, turn two-step sign-in on or off, sign out everywhere, save everything we keep
as a file, and delete the account. Changing the address, two-step, signing out everywhere and deleting need the password and go through the API, which
asks Auth0's Management API; an API without access to it answers `managed: false`, and those rows are not shown.

With two-step sign-in on, the password is followed by a code from an authenticator app (Auth0's MFA grant). The first time the
launcher shows the square to point the phone at, and a recovery code to keep. The game's own login screen asks for the code too.

**Report a problem**, in the same menu, sends a description with the launcher's log and the game's (with the computer's user name taken out);
the reports are on the Nexus.

## Friends

Signed in, **Friends** in the bar at the top opens a panel over the right side of the window (`Friends.cs`, `FriendsViewModel`):
the player's own NorseID to give away, a box to add someone by theirs, requests to answer, who is online and what they
play, and a conversation with each friend. A number on the button counts unread messages and requests.
With **Others can add me as a friend** off (under Settings), nobody can send the player a request (for someone many would ask); they can
still add others. Everything is kept by the API (VaesenAPI/README.md, "Friends"); the launcher keeps nothing.

**Notifications** (`NotificationsViewModel`) are behind the bell next to it: a friend request (answered right there) and a yes
to one's own. The API keeps the latest 30, so what came while the launcher was closed is told when it opens, on any
computer. New ones, and new messages, show for seven seconds as a line at the top of the window; when the launcher is
not in front they show in the corner of the screen instead (`NotificationWindow`, the launcher's own small window on
every platform; it does not take the keyboard) and on Windows the taskbar button lights up. The player can turn the
desktop ones off under Settings. Nothing is told while the launcher is closed,
which is why it can stay by the clock when its window is closed (it asks the first time) and start with Windows without
opening one, both under Settings (`Desktop.cs`, `SingleInstance.cs`, the tray icon in `App.axaml.cs`). A message pops and a notification rings a
light bell (`LauncherSound.cs`, sounds made by `Art/sounds.py`), also in a conversation that is open; **Play sounds** under
Settings turns that off, and it is on until then. For a new kind, say what it reads in
`NotificationViewModel.Describe`.

A friend who is in a game's world can be joined (**Join their game**), and one can be asked to come (**Invite to your game**). The launcher
starts the game with `-JoinFriend=<account>`, and the game goes where they are. An invitation lasts an hour.

While the player is signed in the launcher asks the API every 10 seconds (3 with a conversation open). That is also what
shows them as **online**: Auth0 knows who signed in but not who is still there. Each time it says how long the keyboard
and mouse have been untouched, in any program (`UserIdle.cs`); after 10 minutes friends see **Away**, and the first touch
makes it **Online** again within about a second. Closing the launcher or signing out says goodbye, so friends see it at
once; after a crash or a lost connection it takes 45 seconds.

- Windows and macOS always know the idle time. Linux knows it under X11 and under GNOME on Wayland; on other Wayland
  desktops only the launcher's own window counts, and a running game counts as being there.
- The player can also choose a status under their NorseID: **Online** (the automatic one above), **Away**, **Do not disturb**
  (no sounds and no pop-ups; the bell and the badges still count) or **Appear offline**. The API keeps it until they choose again.
- The line friends read is the launcher's: "Hanging around", "Playing Vaesen", "Away, in Vaesen" (`FriendViewModel.Describe`).
- A friend is written to with the button on their row, a click on the row, or a right click. Only friends can write to each
  other: a request has to be accepted first.
- A game controller is not keyboard or mouse: someone who only uses one shows as away after ten minutes.

## Languages

English, Swedish, Norwegian, Danish and German: the computer's, or what is chosen under Settings (`Texts.cs`). English is written where it is
used and is the key: `Texts.T("Friends")` in code, `{vm:T 'Friends'}` in markup. The translations are in
`NorseGames.Launcher.Core\Languages\<code>.json`. A text that comes from the API or the catalog is translated too if it is listed in
`Languages\from-elsewhere.txt`. `LanguageTests` fails when a text has no translation, names the missing ones, and takes a picture of
the main screens in every language. The terms of purchase are in the language the API has them in.

## Before a release, and beside it

- **Coming versions**: `{root}/{game}/live/{platform}/upcoming.json` names a version that is on the host but not out. The launcher
  fetches its files ahead (the player can turn that off), so the update is quick on the day.
- **A test version**: a build published to the channel `test` can be chosen under a game's options. When the test is over and the
  manifest is gone, the launcher goes back to `live` by itself.
- **Time played** is counted on the computer and kept in the launcher's settings.
- **Uninstall** removes the files the manifest lists and leaves anything else in the folder alone.

## May the account play

`ISubscriptionService` (an older name: it has nothing to do with the yearly subscription) answers whether the account may play a given game; that game's Play is disabled when it
may not. `PlaceholderSubscriptionService` always answers Active. When sign-in exists, replace it with one that asks
the game's API (VaesenAPI for Vaesen; where it is registered: `App.axaml.cs`).

## Building the launcher for release

```powershell
.\Publish.ps1
```

Gives one self-contained file of about 47 MB per platform in `publish\<runtime>` (`win-x64`, `linux-x64`, `osx-arm64`,
`osx-x64`); no .NET install is needed on the player's machine.

## Where the launcher lives on Windows

The download is one file with a long name (`NorseLauncher-0.7.3-win-x64.exe`). The first time it runs it copies
itself to `%LOCALAPPDATA%\Norse Games\Launcher\NorseGamesLauncher.exe`, adds **Norse Launcher** to the Start menu (which is
what Windows search finds, with the icon) and carries on from the installed copy (`LauncherInstaller.cs`). The
download can be deleted afterwards. Running an old download again starts the installed launcher; a newer download
replaces it. If installing fails, the launcher runs from where it is. There is no uninstaller yet, and macOS and
Linux have no menu entry.

Up to 0.7.2 the launcher was called Norse Games, like the company. Since 0.7.3 it is **Norse Launcher** in the window, the
Start menu (the old entry is removed) and the download's name. What players do not see kept its name, so that updates,
pinned icons, settings and sign-ins carry on: `NorseGamesLauncher.exe`, the `Norse Games` folders and the
`Norse Games Launcher` entry in the system's credential store.

## Taking over from the Vaesen Launcher

Up to 0.2.x this was the Vaesen Launcher. Machines that have it move over by themselves (`LegacyVaesenLauncher.cs`):

1. The installed Vaesen Launcher finds 0.3.0 in `launcher-updates/latest.json` like any other update, downloads it
   into its own place (`%LOCALAPPDATA%\Vaesen\Launcher\VaesenLauncher.exe`) and starts it.
2. That file is the Norse Games launcher under the old name. It installs itself to
   `%LOCALAPPDATA%\Norse Games\Launcher`, adds **Norse Launcher** to the Start menu and starts from there.
3. The installed launcher removes the old program file and the **Vaesen Launcher** Start menu entry.
4. The first time settings are read, the old ones (`%APPDATA%\Vaesen\Launcher\settings.json`) are carried over: the
   update server, and for Vaesen the install folder and launch options. A game in the old default folder
   (`%LOCALAPPDATA%\Vaesen\Game`) stays there and is not downloaded again.

On macOS and Linux the launcher is not installed anywhere, so the file keeps the name it was downloaded under;
only the settings move. A file named `VaesenLauncher…` therefore still counts as a published launcher.

## How the launcher updates itself

When it opens, before it looks at the game, the launcher reads `{root}/launcher-updates/latest.json` from the update
host (`LauncherUpdater.cs`). If that names a version above its own with a file for its runtime, it downloads the file
next to itself (`NorseGamesLauncher.exe.new`), checks size and SHA-256, runs it once with `--self-test` to see that it starts, moves the running file aside (`.old`), moves the
new one into place and starts it. The `.old` file is deleted the next time the launcher opens. If any step fails,
the launcher that is running carries on and tries again next time. A launcher run from the build output
(`dotnet run`) never updates itself.

To release a launcher: raise `<Version>` in `NorseGames.Launcher\NorseGames.Launcher.csproj`, then

```powershell
.\Publish.ps1 -Upload
```

Commit first: the news is written from the commits. That builds all four runtimes and uploads them under `launcher-updates/<version>/`, then rewrites `latest.json`.
These files are public, like the game builds. The download site (`NexusTable\Infra\publish-launcher.ps1`) keeps its
own private copy under `launcher/` for first installs; run that too so new players get the same version.
Launcher 0.1.0 has no self-update: it has to be downloaded again once.

Not done yet:

- The download site names the file `NorseLauncher-<version>-<runtime>`. Launchers before 0.7.3 do not know themselves by
  that name and would not install: do not offer an older one there again.
- The launcher's icon is the gold N (`Assets\norse.ico`, made by `Art/icon.py` from `Art/icon.png`); the V is Vaesen's.
- Game and shop pictures are built in (`Assets/Games/{game id}.png` with `-logo.png` and `-background.jpg` beside it, `Assets/Products/{product id}.png`; `Art/crop.py` cuts the
  shop's from the paintings in `Art/Products`): a new game or product shows its first letter until the catalog can point to art on the host.
- A game with `"comingSoon": true` in the catalog is shown with its shop and has nothing to install (launcher 0.5.0 and later;
  older ones say they could not check it for updates). Valhalla is one: a name and pictures, not a game.

- The Linux build was run on Ubuntu 24.04 in a container on 2026-12-10 (the tests; installing, updating and starting
  the game; a sign-in; `secret-tool`). A browser saves it without the executable bit: `chmod +x` it once. It has no
  menu entry. The macOS builds compile here but have not been run.
- macOS wants an `.app` bundle that is signed and notarized, Windows a signed exe; otherwise the OS warns on first start.
- The manifest is not signed: its integrity rests on HTTPS to the update host.
- Vaesen is packaged for Win64 and Linux; there is no `Mac` manifest yet.
