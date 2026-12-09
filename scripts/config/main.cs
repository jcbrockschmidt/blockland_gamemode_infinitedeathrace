//-----------------------------------------------------------------------------
// Infinite Death Race: configuration loader.
//
// This folder contains every tunable constant of the add-on, in the $IDR::*
// namespace, in one file for each subject. This file loads all of them. The road,
// obstacle and brick values are the same as in the Python prototype
// (prototype/road_gen.py, obstacle_gen.py, brick_layer.py, obstacles/*.py), so
// that it stays easy to compare the two. Do not hardcode a generator constant
// outside this folder.
//
// To add a config file, add its exec() line below.
//
// To reload all config files while the server runs, type this in the console:
//
//   exec("Add-Ons/Gamemode_Infinite_Death_Race/scripts/config/main.cs");
//
// A reload replaces every value that you changed in the console or in the game
// (for example, with /dcpoutlines). When a new value applies:
//   - Spawn, bot and checkpoint values: when the code next reads them. Objects
//     that exist can keep their old values.
//   - Track, obstacle and brick values: new road uses them. Reset the minigame
//     (/resetMiniGame) to build the full track again.
//   - Spawn room values: see spawn_room.cs (/reloadSpawn).
//   - Shop values: see shop.cs.
//   - Point values: a reload is not sufficient, because Slayer keeps a copy
//     (see scripts/scoring/prefs.cs and scripts/hooks.cs). Restart the server.
//-----------------------------------------------------------------------------

exec("./track.cs");
exec("./obstacles.cs");
exec("./bricks.cs");
exec("./spawn.cs");
exec("./spawn_room.cs");
exec("./shop.cs");
exec("./items.cs");
exec("./pickups.cs");
exec("./ammo.cs");
exec("./health.cs");
exec("./guns.cs");
exec("./bots.cs");
exec("./points.cs");
exec("./hud.cs");
exec("./checkpoints.cs");
exec("./persistence.cs");
exec("./debug.cs");

// bricks.cs set the values that depend on the brick size to 0. If the brick grid
// already read that size, calculate them again. At the first load, brick_grid.cs
// does not exist yet, and BrickGrid::init() calculates them later.
if (isFunction("IDRDeriveGridConfig") && $IDR::Grid::BrickSize !$= "")
	IDRDeriveGridConfig();

echo("Infinite Death Race: config loaded.");
