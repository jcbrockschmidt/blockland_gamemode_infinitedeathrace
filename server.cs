//-----------------------------------------------------------------------------
// Infinite Death Race: players race and fight on a road that has no end.
//
// This file is only a small loader. Every real file is in scripts/, divided by
// subject:
//
//   scripts/config/*                      all tunable constants (main.cs loads
//                                         them)
//   scripts/util/*                        shared helpers: math, work counters,
//                                         quota objects, the gamemode
//                                         minigame, chat command helpers
//   scripts/road_generation/path/*        the road centerline
//   scripts/road_generation/obstacles/*   obstacle positions and their bricks
//   scripts/road_generation/bricks/*      the brick grid and the brick spawner
//   scripts/progress/*                    checkpoints that permit generation
//                                         only on real player progress
//   scripts/road_generation/generation_loop.cs
//                                         orchestrator that connects the road
//                                         pipeline and the checkpoints
//   scripts/gameplay/road_query.cs        read-only queries of the main road
//   scripts/gameplay/vehicles.cs          makes vehicles, vehicle helpers
//   scripts/gameplay/inventory.cs         inventory slots of a player
//   scripts/gameplay/racers.cs            the racers (players and bots), the
//                                         trail length of the road
//   scripts/gameplay/vehicle_spawn.cs     puts racers on the track in a jeep
//   scripts/gameplay/launch_guard.cs      puts a player vehicle back on the
//                                         track after a physics glitch
//                                         launched it
//   scripts/gameplay/placement.cs         1st, 2nd, 3rd ... of the racers
//   scripts/gameplay/hazards.cs           immediate death in water, vehicle
//                                         suicide
//   scripts/gameplay/player_light.cs      no chat message for a disabled light
//   scripts/gameplay/bots.cs              AI drivers in jeeps (racers)
//   scripts/gameplay/walkers.cs           groups of bots on foot (Bot_Hole AI)
//   scripts/gameplay/gunners.cs           hostile bots with a gun in bot jeeps
//   scripts/gameplay/paint.cs             the paint can: on the track only
//   scripts/spawn_room/spawn_room.cs      loads the spawn room high above the
//                                         track, /reloadSpawn
//   scripts/spawn_room/start_racing.cs    the Start Racing output event
//   scripts/spawn_room/ghost_icon.cs      the ghosting icon: off on the track
//   scripts/spawn_room/start_wait.cs      waits for ghosting before the spawn
//                                         onto the track
//   scripts/spawn_room/vehicle_color.cs   the vehicle color panels
//   scripts/scoring/*                     points: kills, assists, vehicles,
//                                         track progress, 1st place bonus
//   scripts/persistence/player_data.cs    one save file for each player
//   scripts/persistence/admin_commands.cs /setScore
//   scripts/persistence/commands.cs       stat counters, /stats and
//                                         /resetPlayerData
//   scripts/shop/*                        the item shop in the spawn room: item
//                                         list, nametags and animation, buy
//                                         dialog, pickup and grenade limits,
//                                         unlimited ammo of free guns
//   scripts/spawn_room/loadout.cs         the loadout: saved at Start Racing,
//                                         given back at a spawn in the room
//   scripts/gameplay/item_drops.cs        what a drop does
//   scripts/gameplay/pickups.cs           code that all pickup items share:
//                                         track spawn, pickup by a player or
//                                         a vehicle, random drop on death
//   scripts/gameplay/ammo_pile.cs         the ammo pile item
//   scripts/gameplay/health_pickup.cs     the health pickup item (player health)
//   scripts/gameplay/repair_pickup.cs     the vehicle repair item (wrench)
//   scripts/gameplay/gun_pickup.cs        the gun item (a random shop gun)
//   scripts/hud/*                         the HUD at the bottom of the screen:
//                                         score, placement, ammo, player and
//                                         vehicle health;
//                                         the hit marker (sound and nametag)
//   scripts/debug/debug_harness.cs        TEMPORARY test commands
//   scripts/debug/checkpoint_debug.cs     TEMPORARY checkpoint outlines/tools
//   scripts/debug/spawn_test.cs           TEMPORARY spawn test with bots as
//                                         simulated players
//   scripts/debug/launch_test.cs          TEMPORARY launch test: a bot rams
//                                         another jeep
//   scripts/hooks.cs                      the Slayer game mode; starts the
//                                         pipeline on the first player spawn
//
// Slayer (Gamemode_Slayer) runs the minigame. slayer.mgame.csv in this folder
// has its settings. spawn_room.bls in this folder is the spawn room.
//
// A function call resolves when it runs, so most files can call functions of
// files that load later. The load order is important for code that runs when a
// file loads, and for packages:
//   - config/main.cs is before all other files.
//   - util/* is before all other script files.
//   - progress/* is before generation_loop.cs and checkpoint_debug.cs, because
//     both register checkpoint listeners when they load.
//   - path/* is before obstacles/*, because the obstacle files reference
//     IDRControlNode.
//   - brick_spawner.cs is before brick_grid.cs, because brick_grid.cs calls
//     the spawner.
//   - generation_loop.cs is after all parts of the road pipeline, because it
//     connects them.
//   - gameplay/* is after the road, because it reads the road chain and the
//     bricks. inventory.cs is before shop/*, because the shop reads its item
//     list when it loads.
//   - spawn_room/* is after gameplay/*, because it uses it.
//   - scoring/* is after progress/* (it registers a checkpoint listener),
//     after gameplay/* (its damage packages must wrap those of bots.cs), and
//     after Slayer (its packages must wrap those of Slayer).
//   - persistence/* is after Slayer, because its packages must wrap those of
//     Slayer (it must write the save data before Slayer closes).
//   - shop/* is after persistence/*, spawn_room/* and the weapon add-ons (its
//     packages must wrap those of the weapon add-ons, and the item list needs
//     their datablocks).
//   - hud/* is after persistence/*, shop/* and the weapon add-ons, because its
//     package must wrap theirs.
//   - hooks.cs is last, because it starts the full pipeline.
//-----------------------------------------------------------------------------

forceRequiredAddOn("Gamemode_Slayer");
forceRequiredAddOn("Brick_ModTer_BasicPack");
forceRequiredAddOn("Vehicle_NewJeep");
forceRequiredAddOn("Player_No_Jet");
forceRequiredAddOn("Player_InvincibleQuake");
// The AI of the walkers, and their melee weapons.
forceRequiredAddOn("Bot_Hole");
forceRequiredAddOn("Weapon_Sword");
forceRequiredAddOn("Weapon_Spear");
// The weapons of the shop.
forceRequiredAddOn("Weapon_Rocket_Launcher");
forceRequiredAddOn("Weapon_AEBase");
forceRequiredAddOn("Weapon_AEBase_BreachEnter");
forceRequiredAddOn("Weapon_AEBase_Rallypack");
forceRequiredAddOn("Weapon_Grenades");

// The "Game Mode" name in the server browser. The base game makes it from the
// folder name, but the full name is too long for the browser. The condition keeps
// the name "Custom" for a host who enables this add-on in a custom game.
if ($GameModeArg $= "Add-Ons/Gamemode_Infinite_Death_Race/gamemode.txt")
	$GameModeDisplayName = "Inf Death Race";

exec("./scripts/config/main.cs");
exec("./scripts/util/math.cs");
exec("./scripts/util/pending_work.cs");
exec("./scripts/util/quota.cs");
exec("./scripts/util/minigame.cs");
exec("./scripts/util/commands.cs");

exec("./scripts/progress/section_volume.cs");
exec("./scripts/progress/checkpoints.cs");

exec("./scripts/road_generation/path/control_node.cs");
exec("./scripts/road_generation/path/chain.cs");
exec("./scripts/road_generation/path/path_generator.cs");

exec("./scripts/road_generation/obstacles/obstacle_base.cs");
exec("./scripts/road_generation/obstacles/obstacle_gap.cs");
exec("./scripts/road_generation/obstacles/obstacle_bumps.cs");
exec("./scripts/road_generation/obstacles/obstacle_spikes.cs");
exec("./scripts/road_generation/obstacles/obstacle_ramp.cs");
exec("./scripts/road_generation/obstacles/obstacle_holes.cs");
exec("./scripts/road_generation/obstacles/obstacle_generator.cs");

exec("./scripts/road_generation/bricks/brick_spawner.cs");
exec("./scripts/road_generation/bricks/brick_grid.cs");

exec("./scripts/road_generation/generation_loop.cs");

exec("./scripts/gameplay/road_query.cs");
exec("./scripts/gameplay/vehicles.cs");
exec("./scripts/gameplay/racers.cs");
exec("./scripts/gameplay/inventory.cs");
exec("./scripts/gameplay/vehicle_spawn.cs");
exec("./scripts/gameplay/placement.cs");
exec("./scripts/gameplay/hazards.cs");
exec("./scripts/gameplay/player_light.cs");
exec("./scripts/gameplay/bots.cs");
exec("./scripts/gameplay/walkers.cs");
exec("./scripts/gameplay/gunners.cs");
exec("./scripts/gameplay/paint.cs");
exec("./scripts/gameplay/launch_guard.cs");
exec("./scripts/gameplay/spawn_queue.cs");
IDRVehicleSpawn::init();
IDRBots::init();
IDRWalkers::init();
IDRGunners::init();
IDRLaunchGuard::init();

exec("./scripts/spawn_room/spawn_room.cs");
exec("./scripts/spawn_room/start_racing.cs");
exec("./scripts/spawn_room/ghost_icon.cs");
exec("./scripts/spawn_room/start_wait.cs");
exec("./scripts/spawn_room/vehicle_color.cs");
IDRSpawnRoom::init();

exec("./scripts/scoring/prefs.cs");
exec("./scripts/scoring/credit.cs");
exec("./scripts/scoring/combat.cs");
exec("./scripts/scoring/segments.cs");
exec("./scripts/scoring/leader_bonus.cs");

exec("./scripts/persistence/player_data.cs");
exec("./scripts/persistence/admin_commands.cs");
exec("./scripts/persistence/commands.cs");

exec("./scripts/shop/catalog.cs");
exec("./scripts/shop/free_ammo.cs");
exec("./scripts/shop/display.cs");
exec("./scripts/shop/purchase.cs");
exec("./scripts/shop/pickup.cs");

exec("./scripts/spawn_room/loadout.cs");
exec("./scripts/gameplay/item_drops.cs");
exec("./scripts/gameplay/pickups.cs");
exec("./scripts/gameplay/ammo_pile.cs");
exec("./scripts/gameplay/health_pickup.cs");
exec("./scripts/gameplay/repair_pickup.cs");
exec("./scripts/gameplay/gun_pickup.cs");
exec("./scripts/hud/format.cs");
exec("./scripts/hud/hud.cs");
exec("./scripts/hud/hitmarker.cs");

exec("./scripts/debug/debug_harness.cs");
exec("./scripts/debug/checkpoint_debug.cs");
exec("./scripts/debug/spawn_test.cs");
exec("./scripts/debug/launch_test.cs");

exec("./scripts/hooks.cs");
