<div align="center">

[![Support me on Ko-fi](https://img.shields.io/badge/Ko--fi-Support%20my%20mods-ff5e5b?style=for-the-badge&logo=kofi&logoColor=white)](https://ko-fi.com/pogkai)

<img src="docs/images/banner.jpg" alt="An armed Eurofighter drawn in green on the BDA Loadouts screen" width="100%">

<br>

[![Version](https://img.shields.io/badge/version-0.5.0-2b7bb9?style=flat-square)](CHANGELOG.md)
[![KSP](https://img.shields.io/badge/KSP-1.12.x-4c9a4c?style=flat-square)](#install)
[![BDArmory+](https://img.shields.io/badge/BDArmory+-1.13.1-lightgrey?style=flat-square)](#install)

**[Download](https://github.com/PogKai/ksp-bda-loadouts/releases/latest)**
&nbsp;·&nbsp; [Install](#install)
&nbsp;·&nbsp; [On the runway](#on-the-runway)
&nbsp;·&nbsp; [Changelog](CHANGELOG.md)

</div>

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

1. Install BDArmory+ 1.13.1, then download the zip from the [latest release](https://github.com/PogKai/ksp-bda-loadouts/releases/latest)
2. Copy the `BDALoadouts` folder (inside the zip's `GameData`) into your KSP `GameData/`
3. Open a craft in the SPH or VAB and click the loadout button on the toolbar

KSP 1.12.x · needs BDArmory+ · to upgrade, copy the new folder over the old one; your loadouts stay in `GameData/BDALoadouts/PluginData` · to remove, delete the folder. Your craft keep their weapons, because a loadout is only ordinary parts.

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
* **Moving a store on its pylon:** use the editor's own offset and rotate tools. The fit is kept for that station, so swaps, loadouts and rearms put the next store in the same place. **Reset fit** undoes it
* **Rockets:** ships open side-on with the nose up, and their stations are numbered from the top down. With radial symmetry, everything you do applies to the whole ring, side boosters included
* **Empty tanks:** a tank left empty in the hangar has no bar on the fuel page until you choose to show it
* **Battle damage:** a destroyed station shows as LOST IN FLIGHT. The others keep their numbers, and REARM carries on without it until the next launch
* **Career and science:** only stores you have researched and bought are offered
* **Infinite ammo:** with BDArmory's infinite ammo or countermeasures on, those never run low, so REARM only has fuel and fired stores to put back
* **Sharing loadouts:** they are saved in `GameData/BDALoadouts/PluginData`, one file per craft in `Library` and your own stores in `Stores`. Copy these to take them to another install
* **Weapon categories:** any part can be moved, added or hidden with a `BDALOADOUTS_CATEGORY` node. See `GameData/BDALoadouts/Categories.cfg`

<br>

## Building from source

`dotnet build BDALoadouts.csproj -c Release -p:KSPDir="<your KSP folder>"`

<br>

## Free, always

Every version of this mod is free. If you paid for it anywhere, that money didn't go to me.

<br>

<div align="center">

by PogKai

</div>
