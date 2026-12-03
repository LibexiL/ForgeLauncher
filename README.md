<p align="center">
  <img src="src/ForgeLauncher.App/Assets/ForgeLauncher-256.png" width="96" alt="ForgeLauncher icon" />
</p>

<h1 align="center">ForgeLauncher</h1>

<p align="center">A fast DayZ server browser and mod launcher for Windows.</p>

---

## What it does

- **Server browser**: every community server with its mod list, plus live ping and player counts for thousands of servers in a few seconds.
- **Filters**: search across server names, maps, mod names and addresses. Filter by map, max ping, player range, 1PP/3PP, official/community, day/night, vanilla/modded and max mod count. Hide full, empty, passworded or wrong-version servers. Choose mods a server **must have** or **must not have**. Save any combination as a preset.
- **One-click join**: subscribes to missing mods, has Steam download them with live progress, then starts DayZ connected to the server.
- **Mod freshness check**: before joining, Steam re-checks every mod the server uses. A mod updated minutes ago is downloaded *before* you connect, not after the server kicks you.
- **Mod manager**: see all subscribed mods with size and which servers use them. **Clean up unused** unsubscribes from mods that none of your favorite or recent servers need.
- **Favorites and history**, direct connect by IP, a player list (when the server shares it), and BattleMetrics links.
- **Self-updating**: new versions download in the background from GitHub Releases. Click *Restart to update* and it's done.

## Install

Download `ForgeLauncher-win-Setup.exe` from the [latest release](https://github.com/LibexiL/ForgeLauncher/releases/latest) and run it. There's also a portable zip.

You need Steam running and logged in to an account that owns DayZ.

## How it works

| Piece | How |
|---|---|
| Server list | The DZSA Launcher's public server API (one request, includes each server's mods) |
| Ping and players | ForgeLauncher's own Steam A2S queries, sent from one UDP socket at a steady rate |
| Mod list for direct-connect servers | Decoded from the server's A2S rules (DayZ packs mod IDs in there) |
| Downloading mods | Steam Workshop via [Facepunch.Steamworks](https://github.com/Facepunch/Facepunch.Steamworks). ForgeLauncher registers with Steam as DayZ (app 221100), like DZSA does, so Steam may show you as "in DayZ" while it's open. |
| Loading mods | Directory junctions in `DayZ\!forge\@<workshop id>` pointing at the Workshop folders. They take no extra disk space and need no admin rights. |
| Starting DayZ | `steam.exe -applaunch 221100 -nolauncher ...` by default, or `DayZ_BE.exe` directly (Settings → Launch method) |

Settings, favorites and the cached server list live in `%AppData%\ForgeLauncher`.

## Building from source

Requirements: Windows, the [.NET 10 SDK](https://dotnet.microsoft.com/download) and Git.

```powershell
git clone https://github.com/LibexiL/ForgeLauncher
cd ForgeLauncher
pwsh tools/fetch-deps.ps1      # checks out Facepunch.Steamworks at a pinned commit into external/
dotnet run --project tests/ForgeLauncher.Core.Tests -c Release
dotnet run --project src/ForgeLauncher.App
```

Project layout:

| Project | What's in it |
|---|---|
| `ForgeLauncher.Core` | Server list, A2S queries, DayZ rule decoding, filters, launch args, mod links, settings. No dependencies. |
| `Facepunch.Steamworks` | Builds Facepunch.Steamworks from source for Windows x64. |
| `ForgeLauncher.Steam` | Steam/Workshop wrapper, mod sync and the game launcher. |
| `ForgeLauncher.ViewModels` | All UI logic, with no WPF types. |
| `ForgeLauncher.App` | The WPF app (views, dialogs, Velopack updater). |
| `tests/ForgeLauncher.Core.Tests` | Dependency-free test runner, including fake A2S servers on loopback. |

## Releasing

Push a version tag and GitHub Actions builds, packages and publishes the release:

```powershell
git tag v0.2.0
git push origin v0.2.0
```

Installed copies find the update on their next check (at startup and every 30 minutes).

## Credits

- Server list data from the [DZSA Launcher](https://dayzsalauncher.com) API.
- [Facepunch.Steamworks](https://github.com/Facepunch/Facepunch.Steamworks) (MIT) for Steam integration.
- [Velopack](https://velopack.io) for installs and updates.

ForgeLauncher is a fan project. It isn't affiliated with or endorsed by Bohemia Interactive or the DZSA Launcher. DayZ is a trademark of Bohemia Interactive.
