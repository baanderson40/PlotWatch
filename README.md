# PlotWatch

<img src="images/icon.png" alt="PlotWatch icon" width="96" align="right">

Track housing lotteries, bids, and available plots.

[![Latest version](https://img.shields.io/github/v/release/baanderson40/PlotWatch?style=for-the-badge&label=Latest%20version&color=4D7CE0)](https://github.com/baanderson40/PlotWatch/releases/latest)
[![Total downloads](https://img.shields.io/github/downloads/baanderson40/PlotWatch/total?style=for-the-badge&label=Total%20downloads&color=4D7CE0)](https://github.com/baanderson40/PlotWatch/releases)
[![Last release](https://img.shields.io/github/release-date/baanderson40/PlotWatch?style=for-the-badge&label=Last%20release&color=4D7CE0)](https://github.com/baanderson40/PlotWatch/releases/latest)

## Features

- Nine-day housing lottery schedule with live countdowns, in local time or UTC.
- Live plot availability and lottery entry counts from PaissaDB, updated over its WebSocket stream.
- My Bids: records your successful entries and lottery results from the game's own messages and dialogs, with manual editing. It never places bids, claims plots, or collects refunds.
- Watchlist for plots you care about.
- Optional plot travel through Lifestream.
- Debug window with read-only diagnostics.

## Installation

1. In game, open `/xlsettings` → **Experimental**.
2. Under **Custom Plugin Repositories**, add:

   ```text
   https://raw.githubusercontent.com/baanderson40/dalamud_plugins/main/repo.json
   ```

3. Save, then install **PlotWatch** from `/xlplugins`.

## Requirements

- None. [Lifestream](https://github.com/NightmareXIV/Lifestream) is optional, for plot travel.

## Usage

| Command | Description |
|---|---|
| `/plotwatch` | Open the main window. |
| `/pw` | Alias for `/plotwatch`. |

## Configuration

Settings cover time display (local or UTC), text scale, and automatic bid recording. Bid records, the watchlist, and the housing cache are stored separately from settings.

## Building from source

See the [build guide](https://github.com/baanderson40/dalamud_plugins/blob/main/BUILDING.md).

```powershell
dotnet build .\PlotWatch.sln -c Release -p:Platform=x64
dotnet run --project .\PlotWatch.Tests\PlotWatch.Tests.csproj
```

## Support

This plugin is independent and is not affiliated with any Discord server, including [Puni.sh](https://discord.com/channels/1001823907193552978/1001831016773730314), [Combat Reborn](https://discord.com/channels/1064448004498653245/1246635621506617375), and [XIVLauncher & Dalamud](https://discord.com/channels/581875019861328007/585958820061249537).

Please don’t ask questions about this plugin or request support on Discord. Report issues and request support on [GitHub Issues](https://github.com/baanderson40/PlotWatch/issues) instead.

## License

AGPL-3.0-or-later. See [LICENSE.md](LICENSE.md).
