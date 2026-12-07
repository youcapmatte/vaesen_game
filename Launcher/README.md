# Vaesen Launcher

Desktop launcher for Windows, macOS and Linux (Avalonia, .NET 10). It installs and updates the game, shows the
subscription status and starts the game.

```
Vaesen.Launcher.slnx
Vaesen.Launcher.Core/        No UI: manifest, update sources, updater, game start, settings, subscription
Vaesen.Launcher/             The Avalonia window (MainWindow.axaml) and its view model
Vaesen.Launcher.Publisher/   Command-line tool that turns a packaged build into what the update host serves
Vaesen.Launcher.Tests/       Updater tests (folder and HTTP), and tests that drive the real window headless
Publish.ps1                  Builds the launcher as one file per platform
```

## Running

```powershell
dotnet run --project Vaesen.Launcher
```

```powershell
dotnet test
```

The window tests save screenshots to `Vaesen.Launcher.Tests\bin\Debug\net10.0\Screenshots`.

## How updates work

The update host is plain static files, the same layout in an S3 bucket behind CloudFront and in a local folder:

```
{root}/{channel}/{platform}/manifest.json                      version, executable, and every file with size and SHA-256
{root}/{channel}/{platform}/versions/{version}/manifest.json   the same for every build published, kept for rollback
{root}/objects/{aa}/{sha256}                                    file contents, named by their hash
```

`channel` is `live`; `platform` is Unreal's name: `Win64`, `Mac` or `Linux`.

- The launcher fetches the manifest for its platform and compares it with the one saved at the last install
  (`<install folder>\.launcher\installed.json`).
- Only files whose hash changed are downloaded. Each is checked against its SHA-256 before it replaces the old file.
- Downloads go to `.launcher\downloads\<sha>.part` and are resumed with an HTTP Range request after a pause,
  a dropped connection or a restart.
- Files the new build no longer has are deleted.
- **Verify files** (Settings) hashes everything on disk and downloads again what is damaged or missing.
- If the host cannot be reached, an installed game can still be played.

Objects never change once uploaded, so they can be cached forever; only `manifest.json` must not be cached.

## Releasing a game build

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
3. Runs `Vaesen.Launcher.Publisher`, which writes into `Builds\Publish`: the objects, `manifest.json`, and a copy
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

In order: the `VAESEN_UPDATE_URL` environment variable, the address in Settings, then
`LauncherSettings.DefaultUpdateUrl`, which is the CloudFront address below.

| | |
|---|---|
| S3 bucket | `vaesen-game-builds` (eu-central-1), private: only CloudFront can read it |
| CloudFront | distribution `E2FWC5BFOBCWP4`, `https://d1hhrw115qinj1.cloudfront.net`, Europe and North America edges |

Settings are saved in `%APPDATA%\Vaesen\Launcher\settings.json` (`~/.config` on Linux, `~/Library/Application Support`
on macOS). The game installs to `%LOCALAPPDATA%\Vaesen\Game` unless changed.

## Subscription

`ISubscriptionService` answers whether the account may play; Play is disabled when it may not.
`PlaceholderSubscriptionService` always answers Active. When sign-in exists, replace it with one that calls VaesenAPI
(where it is registered: `App.axaml.cs`).

## Building the launcher for release

```powershell
.\Publish.ps1
```

Gives one self-contained file of about 47 MB per platform in `publish\<runtime>` (`win-x64`, `linux-x64`, `osx-arm64`,
`osx-x64`); no .NET install is needed on the player's machine.

## Where the launcher lives on Windows

The download is one file with a long name (`VaesenLauncher-0.2.2-win-x64.exe`). The first time it runs it copies
itself to `%LOCALAPPDATA%\Vaesen\Launcher\VaesenLauncher.exe`, adds **Vaesen Launcher** to the Start menu (which is
what Windows search finds, with the icon) and carries on from the installed copy (`LauncherInstaller.cs`). The
download can be deleted afterwards. Running an old download again starts the installed launcher; a newer download
replaces it. If installing fails, the launcher runs from where it is. There is no uninstaller yet, and macOS and
Linux have no menu entry.

## How the launcher updates itself

When it opens, before it looks at the game, the launcher reads `{root}/launcher-updates/latest.json` from the update
host (`LauncherUpdater.cs`). If that names a version above its own with a file for its runtime, it downloads the file
next to itself (`VaesenLauncher.exe.new`), checks size and SHA-256, runs it once with `--self-test` to see that it starts, moves the running file aside (`.old`), moves the
new one into place and starts it. The `.old` file is deleted the next time the launcher opens. If any step fails,
the launcher that is running carries on and tries again next time. A launcher run from the build output
(`dotnet run`) never updates itself.

To release a launcher: raise `<Version>` in `Vaesen.Launcher\Vaesen.Launcher.csproj`, then

```powershell
.\Publish.ps1 -Upload
```

That builds all four runtimes and uploads them under `launcher-updates/<version>/`, then rewrites `latest.json`.
These files are public, like the game builds. The download site (`NexusTable\Infra\publish-launcher.ps1`) keeps its
own private copy under `launcher/` for first installs; run that too so new players get the same version.
Launcher 0.1.0 has no self-update: it has to be downloaded again once.

Not done yet:

- The macOS and Linux builds compile here but have not been run on those systems.
- macOS wants an `.app` bundle that is signed and notarized, Windows a signed exe; otherwise the OS warns on first start.
- The manifest is not signed: its integrity rests on HTTPS to the update host.
- The game is packaged for Win64 and Linux; there is no `Mac` manifest yet.
