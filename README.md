# PlotWatch

<img src="images/icon.png" alt="PlotWatch icon" width="96" align="right">

Track housing lotteries, bids, and available plots.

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
   `https://raw.githubusercontent.com/baanderson40/dalamud_plugins/main/repo.json`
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

Report issues on [GitHub Issues](https://github.com/baanderson40/PlotWatch/issues).

## License

AGPL-3.0-or-later. See [LICENSE.md](LICENSE.md).
