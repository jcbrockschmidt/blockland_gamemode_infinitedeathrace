# Infinite Death Race

A [Blockland](https://www.blockland.us/) gamemode where players race and fight on an infinitely generating track.

## Requirements

Download these and put them in the `Add-Ons` folder.

| Add-on | File name | Download | Other links |
|---|---|---|---|
| Slayer | `Gamemode_Slayer` | **[Download](https://blocklandglass.com/addons/addon/110)** ([Mirror](https://blockland.online/rtb/addons/3755/slayer)) | [Forum](https://forum.blockland.us/index.php?topic=256245.0) |
| AEBase | `Weapon_AEBase` | **[Download](https://github.com/Zinlock/blockland-dump/raw/refs/heads/main/mods/Weapon_AEBase.zip)** | [Forum](https://forum.blockland.us/index.php?topic=327820.0), [Repository](https://github.com/Zinlock/Weapon_AEBase) |
| AEBase Rallypack | `Weapon_AEBase_Rallypack` | **[Download](https://github.com/Zinlock/blockland-dump/raw/refs/heads/main/mods/Weapon_AEBase_Rallypack.zip)** | [Forum](https://forum.blockland.us/index.php?topic=327820.0), [Repository](https://github.com/Zinlock/Weapon_AEBase_Rallypack) |
| AEBase Breach & Enter (B&E) | `Weapon_AEBase_BreachEnter` | **[Download](https://github.com/Zinlock/blockland-dump/raw/refs/heads/main/mods/Weapon_AEBase_BreachEnter.zip)** | [Forum](https://forum.blockland.us/index.php?topic=327820.0), [Repository](https://github.com/Zinlock/Weapon_AEBase_BreachEnter) |
| Grenades Pack | `Weapon_Grenades` | **[Download](https://blocklandglass.com/addons/addon/1324)** ([Mirror](https://github.com/Zinlock/blockland-dump/raw/refs/heads/main/mods/Weapon_Grenades.zip)) | [Repository](https://github.com/Zinlock/Weapon_Grenades) |
| Invincible Quake-Like Playertype | `Player_InvincibleQuake` | **[Download](https://blocklandglass.com/addons/addon/792)** | [Forum](https://forum.blockland.us/index.php?topic=315681.0), [Repository](https://github.com/jcbrockschmidt/blockland_player_invinciblequake) |

## Building

### Setup

Install [just](https://github.com/casey/just) with winget:

```
winget install --id Casey.Just --exact
```

For other install methods, see the
[just installation instructions](https://github.com/casey/just#installation).

### Build the add-on

From the root of this repository, run:

```
just build
```

This creates `Gamemode_Infinite_Death_Race.zip` in the same folder. To put the zip
somewhere else, give the path of an existing folder:

```
just build "C:\path\to\folder"
```

If you add a new top-level file that the game needs, add it to the list in the
`Justfile`. New `.cs` files in `scripts/` are included automatically.

## Ammo piles

Ammo piles appear on the track. A pile refills every ammo type, and gives one
charge for each grenade that you carry. Drive through a pile, and every player in
the vehicle gets the ammo. You can also walk into a pile. Players and bots drop a
pile when they die, and so do destroyed vehicles. The amounts are in `scripts/config/ammo.cs`.

## HUD

The bottom of the screen shows your score, your ammo, your health and the health
of your vehicle. New points show as `+20` after the score. A health bar closes
into its number as the health goes down, and turns red when the health is low. A
vehicle bar is full at the health that the vehicle spawned with. The sizes and
colors are in `scripts/config/hud.cs`.

## Player commands

| Command | Effect |
|---|---|
| `/stats [PLAYER NAME]` | Shows the stats of you, or of the named player: all-time points, points, playtime, kills, deaths, destroyed vehicles, best kill spree, purchases, first join, last seen and owned items. |

A part of the name is sufficient, if only one player matches. `/stats` also finds
a saved player who is not in the game. `/resetPlayerData` needs a player who is
in the game.

## Admin commands

| Command | Effect |
|---|---|
| `/resetPlayerData [PLAYER NAME]` | Deletes all save data of the named player (points, items and stats), after an "Are you sure?" dialog. The player goes back to the spawn room. This is permanent. |
| `/setScore [AMOUNT] [PLAYER NAME]` | Sets the current points of you, or of the named player. The all-time points do not change. |
| `/reloadSpawn` | Loads the spawn room again. |
| `/resetMiniGame` | Builds a new track. |

## Settings

- Points: `scripts/config/points.cs`.
- Item shop: `scripts/config/shop.cs` and `scripts/config/shop_items.csv`.
- Other minigame settings: `slayer.mgame.csv`.
- Spawn room and Start Racing: `scripts/config/spawn_room.cs`.
- Player save data: `scripts/config/persistence.cs`.
- Track, obstacles, bricks, spawns, bots and checkpoints: the other files in
  `scripts/config/`.

To reload all files in `scripts/config/` while the server runs, type this in the
console:

```
exec("Add-Ons/Gamemode_Infinite_Death_Race/scripts/config/main.cs");
```

The comment in `scripts/config/main.cs` tells you when a new value applies.

## Player save data

The server keeps one file for each player in
`Blockland\config\server\InfiniteDeathrace\players\`. The file has the current
points, the all-time points, the playtime in the minigame, the stats, the
loadout and the shop purchases. Each type of server has its own folder, so the
types do not share data:

| Server | File | The player is identified by |
|---|---|---|
| Internet | `internet\<BL_ID>.txt` | BL_ID |
| LAN | `lan\<name>_<hash>.txt` | LAN name (case is ignored) |
| Single player | `singleplayer\player.txt` | (only one player) |

All LAN clients have the same BL_ID, so a LAN server uses the LAN name. A player
who changes the LAN name starts a new file. A player who joins with the name of
another player gets a chat warning to change it. The server does not remove that
player, but does not save their points.

## Credits

The model and the textures of the ammo pile (`shapes/ammo_pile/`) are from the
Tier+Tactical weapon packs.

- Original Tier+Tactical: Bushido and Space Guy
- [Tier+Tactical Tier 1A](https://blocklandglass.com/addons/addon/1207), uploader
  Panopticon
- [Tier+Tactical Kai & Extras](https://forum.blockland.us/index.php?topic=324336.0),
  author TheViewer
