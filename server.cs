//-----------------------------------------------------------------------------
// Infinite Deathrace -- Stage 2 (road generation).
//
// Thin loader only. Every real file lives under scripts/, split by concern:
//
//   scripts/road_generation/path/*        -- stage 1: the road's centerline
//   scripts/road_generation/obstacles/*   -- stage 2: where obstacles go
//   scripts/road_generation/bricks/*      -- stage 3+4: brick grid + spawn
//   scripts/progress/*                    -- checkpoints that gate generation
//                                            on real player progress
//   scripts/road_generation/generation_loop.cs -- orchestrator wiring 1-4
//                                            and the checkpoints
//   scripts/gameplay/vehicle_spawn.cs     -- puts players on the track in a jeep
//   scripts/gameplay/hazards.cs           -- instant lava death, vehicle suicide
//   scripts/debug/debug_harness.cs        -- TEMPORARY test commands
//   scripts/debug/checkpoint_debug.cs     -- TEMPORARY checkpoint outlines/tools
//   scripts/hooks.cs                      -- fires the pipeline on map load
//
// Load order matters: config before everything; util/* before anything
// that uses it; progress/* before generation_loop and checkpoint_debug
// (both register checkpoint listeners at load); path before obstacles
// (obstacles reference IDRControlNode); brick_spawner before brick_grid (brick_grid calls into the spawner);
// generation_loop after all four stages (it wires them together); gameplay
// after the road (it reads the road chain and bricks); hooks.cs last, since
// it's what actually fires the whole pipeline.
//-----------------------------------------------------------------------------

forceRequiredAddOn("Brick_ModTer_BasicPack");
forceRequiredAddOn("Vehicle_Jeep");

exec("./scripts/config.cs");
exec("./scripts/util/math.cs");
exec("./scripts/util/pending_work.cs");

exec("./scripts/progress/section_volume.cs");
exec("./scripts/progress/checkpoints.cs");

exec("./scripts/road_generation/path/control_node.cs");
exec("./scripts/road_generation/path/chain.cs");
exec("./scripts/road_generation/path/path_generator.cs");

exec("./scripts/road_generation/obstacles/obstacle_base.cs");
exec("./scripts/road_generation/obstacles/obstacle_gap.cs");
exec("./scripts/road_generation/obstacles/obstacle_generator.cs");

exec("./scripts/road_generation/bricks/brick_spawner.cs");
exec("./scripts/road_generation/bricks/brick_grid.cs");

exec("./scripts/road_generation/generation_loop.cs");

exec("./scripts/gameplay/vehicle_spawn.cs");
exec("./scripts/gameplay/hazards.cs");
IDRVehicleSpawn::init();

exec("./scripts/debug/debug_harness.cs");
exec("./scripts/debug/checkpoint_debug.cs");

exec("./scripts/hooks.cs");
