<div align="center">

[![Support me on Ko-fi](https://img.shields.io/badge/Ko--fi-Support%20my%20mods-ff5e5b?style=for-the-badge&logo=kofi&logoColor=white)](https://ko-fi.com/pogkai)

<img src="docs/images/banner.jpg" alt="An armed Eurofighter drawn in green on the BDA Loadouts screen" width="100%">

<br>

[![Release](https://img.shields.io/github/v/release/PogKai/ksp-bda-loadouts?style=flat-square&label=release&color=2b7bb9)](https://github.com/PogKai/ksp-bda-loadouts/releases/latest)
[![KSP](https://img.shields.io/badge/KSP-1.12.x-4c9a4c?style=flat-square)](#requirements)
[![BDArmory+](https://img.shields.io/badge/BDArmory+-1.13.1-c77d2e?style=flat-square)](#requirements)
[![License](https://img.shields.io/badge/license-CC%20BY--NC--SA%204.0-lightgrey?style=flat-square)](license.md)

**[Download](https://github.com/PogKai/ksp-bda-loadouts/releases/latest)**
&nbsp;·&nbsp; [Requirements](#requirements)
&nbsp;·&nbsp; [Install](#install)
&nbsp;·&nbsp; [On the runway](#on-the-runway)
&nbsp;·&nbsp; [Changelog](CHANGELOG.md)

</div>

<br>

## Requirements

| | | |
|---|---|---|
| **KSP** | 1.12.x | Required |
| [**BDArmory+**](https://github.com/BrettRyland/BDArmory/releases) | 1.13.1 | Required |
| [**ModuleManager**](https://github.com/sarbian/ModuleManager) | Latest | Required by BDArmory+ |
| [**Physics Range Extender**](https://github.com/jrodrigv/PhysicsRangeExtender/releases) | Latest | Required by BDArmory+ |

None of these are in this mod's zip. LunaMultiplayer and Kerbal Konstructs are supported, but optional.

<br>

## What it does

Arm any BDArmory craft from one screen: click a hardpoint, pick a weapon, fly. Save the loadout, then rearm and refuel on the runway without going back to the hangar.

| | |
|---|---|
| **Hardpoints** | Finds every BDArmory rail, rack, bay, turret and pylon, from any mod. Need one somewhere else? Click the exact spot on any part |
| **Loadouts** | Save as many as you like for each craft and swap them in a click. Loadouts from your other craft work too: each store goes to the most alike station |
| **Weapon list** | Air-to-air, air-to-ground, bombs, guns, torpedoes, tanks and pods, sorted and searchable, other BDArmory mods included |
| **Symmetry** | Mirror for planes, radial for rockets, or off |
| **Fuel** | A fill line around every tank, and a bar to fill each one. Kept apart from your loadouts |
| **Custom stores** | Build a drop tank or pod from any parts and use it on every craft |
| **Your own rules** | Choose which parts each pylon may carry, and number the stations your way |

<br>

![The hangar window, with the craft on the left and the stores that fit the picked station on the right](docs/images/hangar.png)

<br>

## Install

1. Install the [required mods](#requirements), then download the zip from the [latest release](https://github.com/PogKai/ksp-bda-loadouts/releases/latest)
2. Copy the `BDALoadouts` folder (inside the zip's `GameData`) into your KSP `GameData/`
3. Open a craft in the SPH or VAB and click the loadout button on the toolbar

To upgrade, copy the new folder over the old one; your loadouts stay in `GameData/BDALoadouts/PluginData` · to remove, delete the folder. Your craft keep their weapons, because a loadout is only ordinary parts.

<br>

## On the runway

Land, stop, and open the same loadouts on a fighter-style MFD.

| | |
|---|---|
| **Rearm** | Puts back everything you fired or dropped, and refills guns, rockets, flares and chaff |
| **Refuel** | REARM fills each tank to the level it left the hangar with. To carry more or less, set the level on the FUEL page and press REFUEL, which fills or drains to match |
| **Swap** | Change single stores or whole loadouts, and save new ones on the spot |
| **Status** | Flare and chaff counts, fuel, and any stations lost in the fight |

It works at KSC and all around it, and on every runway, including those from Kerbal Konstructs and any you place yourself. Press **HELP** on the MFD for what its keys and marks mean.

<div align="center">
<img src="docs/images/fuel.png" alt="The flight MFD's fuel page, with a fill line on each tank and a mark at the hangar level" width="49%">
<img src="docs/images/list.png" alt="The flight MFD's list of stores for one station" width="49%">
<img src="docs/images/adjust.png" alt="The flight MFD's ADJUST page, with arrows to slide a missile on its rail" width="49%">
</div>

<br>

## Controls

| | |
|---|---|
| **Right-drag** | Turn the view |
| **Middle-drag** | Move the view |
| **Wheel** | Zoom, or turn the page of a list |
| **Ctrl+Z / Ctrl+Y** | Undo / redo |
| **Esc** | Back |

<br>

## Good to know

* **Multiplayer:** works with LunaMultiplayer. Other players see your new stores and fuel even if they don't have this mod. You can only change a craft you control
* **Moving a store on its pylon:** in the hangar, pick its station and press **Offset** or **Rotate**, then drag an arrow or ring on the picture or use the step buttons. Hold Shift for fine steps. The editor's own tools work too. On the runway, press **ADJUST** in the store list, set the position and press **APPLY**. The fit is kept for that station, so swaps, loadouts and rearms put the next store in the same place. **Reset fit** undoes it
* **Rockets:** ships open side-on with the nose up, and their stations are numbered from the top down. With radial symmetry, everything you do applies to the whole ring, side boosters included
* **Empty tanks:** a tank left empty in the hangar has no bar on the fuel page until you choose to show it
* **Battle damage:** a destroyed station shows as LOST IN FLIGHT. The others keep their numbers, and REARM carries on without it until the next launch
* **Career and science:** only stores you have researched and bought are offered
* **Infinite ammo:** with BDArmory's infinite ammo or countermeasures on, those never run low, so REARM only has fuel and fired stores to put back
* **Sharing loadouts:** they are saved in `GameData/BDALoadouts/PluginData`, one file per craft in `Library` and your own stores in `Stores`. Copy these to take them to another install
* **Weapon categories:** any part can be moved, added or hidden with a `BDALOADOUTS_CATEGORY` node. See `GameData/BDALoadouts/Categories.cfg`

<br>

## License

[CC BY-NC-SA 4.0](license.md): free to use and share, never to sell. You can:

| | |
|---|---|
| **Use it** | In your own game, videos, streams and screenshots |
| **Change it** | Fork it, modify it, fix it, build on it |
| **Share it** | Redistribute it, or bundle it in a free modpack |
| **Reuse the code** | Put any part of it in your own free mods and projects |

As long as you:

* **Credit PogKai** and link back to this repository
* **Don't sell it**, or anything built from it, or put it behind a paywall
* **Use the same license** for anything you share that's built from it

<br>

## Credits

Built for [BDArmory](https://github.com/BrettRyland/BDArmory). The steps that bring a store into flight on the runway are adapted from its missile reload code, by BahamutoD, Papa_Joe and the BDArmory contributors, and stay under CC BY-SA.

<br>

## Building from source

Use a stock KSP 1.12.x folder for release builds. Retooled uses a different version of Unity.

`dotnet build BDALoadouts.csproj -c Release -p:KSPDir="<your KSP folder>"`

<br>

## Free, always

Every version of this mod is free. If you paid for it anywhere, that money didn't go to me. Get it from the [official releases](https://github.com/PogKai/ksp-bda-loadouts/releases).

<br>

<div align="center">

CC BY-NC-SA 4.0 · by PogKai

</div>
