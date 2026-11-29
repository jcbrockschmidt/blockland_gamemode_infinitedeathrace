# Infinite Deathrace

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

This creates `Gamemode_InfiniteDeathrace.zip` in the same folder. To put the zip
somewhere else, give the path of an existing folder:

```
just build "C:\path\to\folder"
```

If you add a new top-level file that the game needs, add it to the list in the
`Justfile`. New `.cs` files in `scripts/` are included automatically.

## Item shop

The spawn room sells weapons and grenades for points. Each brick in the spawn
room that has an item is a shop item. Set the item in the save file or with the
wrench.

- Look at a shop item to see its name and your state: the price, `Owned` or
  `Free`. A red price means that you do not have enough points. An underlined
  name means that you own the item, or that it is free.
- Click it with an empty hand to buy it, or to get an item that you own. You can
  also walk into an item that you own. The item is transparent for a moment after
  each pickup.
- A gun is bought one time. A grenade is bought one charge at a time, 5 at most.
  Each charge raises the number of that grenade that you can carry in the spawn
  room. On the track, you can pick up any grenade, up to 5.
- Purchases are permanent.

The items for sale and their prices are in `scripts/config/shop_items.csv`. A
price of 0 makes an item free. An item with no row shows `NEEDS PRICE` and is
not for sale. The server reads the file when it starts.

## Admin commands

| Command | Effect |
|---|---|
| `/setScore AMOUNT [PLAYER NAME]` | Sets the current points of you, or of the named player. The all-time points do not change. |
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
exec("Add-Ons/Gamemode_InfiniteDeathrace/scripts/config/main.cs");
```

The comment in `scripts/config/main.cs` tells you when a new value applies.

## Player save data

The server keeps one file for each player in
`Blockland\config\server\InfiniteDeathrace\players\`. The file has the current
points, the all-time points, the playtime in the minigame and the shop
purchases. Each type of server has its own folder, so the types do not share
data:

| Server | File | The player is identified by |
|---|---|---|
| Internet | `internet\<BL_ID>.txt` | BL_ID |
| LAN | `lan\<name>_<hash>.txt` | LAN name (case is ignored) |
| Single player | `singleplayer\player.txt` | (only one player) |

All LAN clients have the same BL_ID, so a LAN server uses the LAN name. A player
who changes the LAN name starts a new file. A player who joins with the name of
another player gets a chat warning to change it. The server does not remove that
player, but does not save their points.