//-----------------------------------------------------------------------------
// Infinite Deathrace: Stage 2 (road generation).
//
// This file is only a small loader. Every real file is in scripts/, divided by
// subject:
//
//   scripts/config/*                      all tunable constants (main.cs loads
//                                         them)
//   scripts/road_generation/path/*        stage 1: the road centerline
//   scripts/road_generation/obstacles/*   stage 2: obstacle positions
//   scripts/road_generation/bricks/*      stages 3 and 4: brick grid and spawn
//   scripts/progress/*                    checkpoints that permit generation
//                                         only on real player progress
//   scripts/road_generation/generation_loop.cs
//                                         orchestrator that connects stages
//                                         1-4 and the checkpoints
//   scripts/gameplay/vehicle_spawn.cs     puts players on the track in a jeep
//   scripts/spawn_room/spawn_room.cs      loads the spawn room high above the
//                                         track, /reloadSpawn
//   scripts/spawn_room/start_racing.cs    the Start Racing output event
//   scripts/spawn_room/ghost_icon.cs      the ghosting icon: off on the track
//   scripts/spawn_room/start_wait.cs      waits for ghosting before the spawn
//                                         onto the track
//   scripts/gameplay/hazards.cs           immediate lava death, vehicle suicide
//   scripts/gameplay/bots.cs              AI drivers in jeeps (not players)
//   scripts/scoring/*                     points: kills, assists, vehicles,
//                                         track progress
//   scripts/persistence/player_data.cs    one save file for each player
//   scripts/persistence/admin_commands.cs /setScore
//   scripts/persistence/commands.cs       stat counters, /stats and
//                                         /resetPlayerData
//   scripts/shop/*                        the item shop in the spawn room: item
//                                         list, nametags and animation, buy
//                                         dialog, pickup and grenade limits
//   scripts/spawn_room/loadout.cs         the loadout: saved at Start Racing,
//                                         given back at a spawn in the room
//   scripts/gameplay/item_drops.cs        what a drop does
//   scripts/debug/debug_harness.cs        TEMPORARY test commands
//   scripts/debug/checkpoint_debug.cs     TEMPORARY checkpoint outlines/tools
//   scripts/debug/spawn_stress.cs         TEMPORARY spawn stress test with fake
//                                         players
//   scripts/hooks.cs                      the Slayer game mode; starts the
//                                         pipeline on the first player spawn
//
// Slayer (Gamemode_Slayer) runs the minigame. slayer.mgame.csv in this folder
// has its settings. spawn_room.bls in this folder is the spawn room.
//
// The load order is important:
//   - config/main.cs is before all other files.
//   - util/* is before all files that use it.
//   - progress/* is before generation_loop.cs and checkpoint_debug.cs, because
//     both register checkpoint listeners when they load.
//   - path/* is before obstacles/*, because the obstacle files reference
//     IDRControlNode.
//   - brick_spawner.cs is before brick_grid.cs, because brick_grid.cs calls
//     the spawner.
//   - generation_loop.cs is after all four stages, because it connects them.
//   - gameplay/* is after the road, because it reads the road chain and the
//     bricks.
//   - spawn_room/* is after gameplay/*, because it uses it.
//   - scoring/* is after progress/* (it registers a checkpoint listener),
//     after gameplay/* (its damage packages must wrap those of bots.cs), and
//     after Slayer (its packages must wrap those of Slayer).
//   - persistence/* is after Slayer, because its packages must wrap those of
//     Slayer (it must write the save data before Slayer closes).
//   - shop/* is after persistence/*, spawn_room/* and the weapon add-ons (its
//     packages must wrap those of the weapon add-ons, and the item list needs
//     their datablocks).
//   - hooks.cs is last, because it starts the full pipeline.
//-----------------------------------------------------------------------------

forceRequiredAddOn("Gamemode_Slayer");
forceRequiredAddOn("Brick_ModTer_BasicPack");
forceRequiredAddOn("Vehicle_Jeep");
forceRequiredAddOn("Player_No_Jet");
forceRequiredAddOn("Player_InvincibleQuake");
// The weapons of the shop.
forceRequiredAddOn("Weapon_Rocket_Launcher");
forceRequiredAddOn("Weapon_AEBase");
forceRequiredAddOn("Weapon_AEBase_BreachEnter");
forceRequiredAddOn("Weapon_AEBase_Rallypack");
forceRequiredAddOn("Weapon_Grenades");

exec("./scripts/config/main.cs");
exec("./scripts/util/math.cs");
exec("./scripts/util/pending_work.cs");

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

exec("./scripts/gameplay/vehicle_spawn.cs");
exec("./scripts/gameplay/hazards.cs");
exec("./scripts/gameplay/bots.cs");
IDRVehicleSpawn::init();
IDRBots::init();

exec("./scripts/spawn_room/spawn_room.cs");
exec("./scripts/spawn_room/start_racing.cs");
exec("./scripts/spawn_room/ghost_icon.cs");
exec("./scripts/spawn_room/start_wait.cs");
IDRSpawnRoom::init();

exec("./scripts/scoring/prefs.cs");
exec("./scripts/scoring/credit.cs");
exec("./scripts/scoring/combat.cs");
exec("./scripts/scoring/segments.cs");

exec("./scripts/persistence/player_data.cs");
exec("./scripts/persistence/admin_commands.cs");
exec("./scripts/persistence/commands.cs");

exec("./scripts/shop/catalog.cs");
exec("./scripts/shop/display.cs");
exec("./scripts/shop/purchase.cs");
exec("./scripts/shop/pickup.cs");

exec("./scripts/spawn_room/loadout.cs");
exec("./scripts/gameplay/item_drops.cs");

exec("./scripts/debug/debug_harness.cs");
exec("./scripts/debug/checkpoint_debug.cs");
exec("./scripts/debug/spawn_stress.cs");

exec("./scripts/hooks.cs");
