//-----------------------------------------------------------------------------
// Infinite Deathrace config: player and vehicle spawns.
//
// main.cs loads this file.
//-----------------------------------------------------------------------------

//=============================================================================
// Player and vehicle spawns (scripts/gameplay/vehicle_spawn.cs)
//=============================================================================
// The track position of a player who starts racing (Start Racing). It is this
// fraction of the distance from the leader (the start of the furthest-reached
// section) BACK to the oldest end of the track. 0.0 = at the leader. 1.0 = at the
// oldest end, which is about to be deleted. The position is always behind the
// leader. Thus, a new racer never reaches a live checkpoint and never advances
// the track.
$IDR::Spawn::BehindLeaderFraction = 0.5;
$IDR::Spawn::VehicleDatablock = "JeepVehicle";   // Vehicle_Jeep
// The player type of a racer. The player gets it at Start Racing. The player
// type in the spawn room is the one of the minigame (slayer.mgame.csv).
$IDR::Spawn::PlayerDatablock = "PlayerNoJet";     // "No-Jet Player"
$IDR::Spawn::HeightAboveRoad = 1.0;             // world units above the road surface
// The code puts players who spawn at the same node in different lanes across
// the road. It cycles through LaneCount lanes, with this distance between them
// (limited by the road width).
$IDR::Spawn::LaneSpacing = 7.0;
$IDR::Spawn::LaneCount = 3;
$IDR::Spawn::EdgeMargin = 3.0;                  // keep each lane at least this far inside the road edge
// A spawn point is at least this far from every spike, obstacle ramp and hole. The jeep reaches 4.2
// units from its origin (measured 2026-11-27: object box x +-2.02, y -3.18 to
// 3.65).
$IDR::Spawn::ObstacleClearance = 4.5;
// If there is no brick under the selected node (a gap, or bricks that are not
// spawned yet), or a spike or ramp is too near, try this many nodes on each side before
// you stop.
$IDR::Spawn::SearchNodes = 6;
// The spline parameter step that measures the road direction at the spawn node
// (see IDRVehicleSpawn::headingAt). sampleSegment uses 0.001. That step is only
// ~0.05 units long. Because TorqueScript numbers have 6 digits, such a step
// gives ~1 degree of noise at |coordinates| in the hundreds. A value of 0.01
// (~0.5 units) keeps the noise near 0.1 degree, with no visible curve bias.
$IDR::Spawn::TangentStep = 0.01;
// The projectile of the spawn effect around a new player or bot vehicle
// (IDRVehicleSpawn::spawnEffect). spawnProjectile is the effect of a vehicle
// spawn brick in the base game. "" turns the effect off.
$IDR::Spawn::EffectProjectile = "spawnProjectile";
// The size of the spawn effect. 1.0 is the size of the base game effect.
$IDR::Spawn::EffectScale = 2.5;
// The public owner of vehicles that no player owns (bot jeeps): one hidden brick
// in BrickGroup_888888, the same public owner as the road bricks (see
// IDRVehicleSpawn::publicOwnerBrick). It is not planted, and it does not render,
// collide or take raycasts. Thus, its datablock and position have no effect on
// the game.
$IDR::Spawn::PublicOwnerDatablock = "brick1x1fData";   // "1x1F" plate
$IDR::Spawn::PublicOwnerPosition = "0 0 -50";
