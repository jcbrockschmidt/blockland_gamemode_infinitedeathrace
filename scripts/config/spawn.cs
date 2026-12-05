//-----------------------------------------------------------------------------
// Infinite Death Race config: player and vehicle spawns.
//
// main.cs loads this file.
//-----------------------------------------------------------------------------

//=============================================================================
// Player and vehicle spawns (scripts/gameplay/vehicle_spawn.cs)
//=============================================================================
// The track position of a player who starts racing (Start Racing). It is a
// fraction of the distance from the leader (the start of the furthest-reached
// section) BACK to the oldest end of the track. 0.0 = at the leader. 1.0 = at the
// oldest end, which is about to be deleted. The position is always behind the
// leader. Thus, a new racer never reaches a live checkpoint and never advances
// the track.
// The fraction depends on the number of players in the minigame (also the
// players in the spawn room). It is BehindLeaderFractionMin with
// BehindLeaderPlayersMin players or fewer, and BehindLeaderFractionMax with
// BehindLeaderPlayersMax players or more. Between these numbers, it changes
// linearly.
$IDR::Spawn::BehindLeaderFractionMin = 0.25;
$IDR::Spawn::BehindLeaderFractionMax = 0.5;
$IDR::Spawn::BehindLeaderPlayersMin = 2;
$IDR::Spawn::BehindLeaderPlayersMax = 8;
$IDR::Spawn::VehicleDatablock = "NewJeepVehicle";   // "NewJeep" (Vehicle_NewJeep)
// The player type of a racer. The player gets it at Start Racing. The player
// type in the spawn room is the one of the minigame (slayer.mgame.csv).
$IDR::Spawn::PlayerDatablock = "PlayerNoJet";     // "No-Jet Player"
$IDR::Spawn::HeightAboveRoad = 1.0;             // world units above the road surface
// The code puts players who spawn at the same node in different lanes across
// the road, with this distance between them. A node has as many lanes as its
// width permits.
$IDR::Spawn::LaneSpacing = 7.0;
$IDR::Spawn::EdgeMargin = 3.0;                  // keep each lane at least this far inside the road edge
// A spawn point is at least this far from every spike, obstacle ramp and hole. The jeep reaches 3.9
// units from its origin (model bounds of NewJeep.dts: x +-1.90, y -3.18 to
// 3.36).
$IDR::Spawn::ObstacleClearance = 4.5;
// If the selected node has no free point (no brick under it, a spike or ramp
// too near, or vehicles), try this many nodes on each side before you stop.
$IDR::Spawn::SearchNodes = 6;
// Safe spawns (IDRVehicleSpawn::testPoint), for players and bots.
// The box of a new jeep relative to its origin: half of its width, and its
// reach to the back, the front, below and above. From the model bounds of
// NewJeep.dts: x +-1.90, y -3.18 to 3.36, z -0.15 to 3.45.
$IDR::Spawn::BoxHalfWidth = 1.9;
$IDR::Spawn::BoxBack = 3.18;
$IDR::Spawn::BoxFront = 3.36;
$IDR::Spawn::BoxBottom = -0.15;
$IDR::Spawn::BoxTop = 3.45;
// The free space between the box of a new jeep and a vehicle or player: across
// and along the heading of the new jeep, and vertically. LaneSpacing minus the
// jeep width must be more than ClearanceAcross, else an adjacent lane is never
// free.
$IDR::Spawn::ClearanceAcross = 0.5;
$IDR::Spawn::ClearanceAlong = 1.0;
$IDR::Spawn::ClearanceVertical = 2.0;
// A new spawn also avoids the point of each spawn of the last ReserveMS.
$IDR::Spawn::ReserveMS = 500;
// The spawn tests use the vehicles and players within this distance of the
// target node. It must be much more than the distance that SearchNodes and the
// look-ahead distance of the path rule cover.
$IDR::Spawn::ScanRadius = 1500.0;
// Path rule. A vehicle moves if its horizontal speed is more than PathMinSpeed.
// A point is in its path if it is ahead of the vehicle, at most (speed x
// PathTimeS) away, but this distance is at least PathMinDistance, and less than
// PathHalfWidth to the side of the path. PathHalfWidth must be less than
// LaneSpacing, so that an adjacent lane stays usable. A jeep at full throttle
// makes 30 units per second.
$IDR::Spawn::PathMinSpeed = 3.0;
$IDR::Spawn::PathTimeS = 2.0;
$IDR::Spawn::PathMinDistance = 20.0;
$IDR::Spawn::PathHalfWidth = 5.0;
// A player for whom no point is free waits in a queue (see start_wait.cs). The
// code tries again after RetryMS. After PathMaxWaitMS in the queue, the path
// rule does not apply to that player. The occupancy rule always applies.
// Keep PathMaxWaitMS much more than the queue time of a large burst: a spawn
// without the path rule can be directly in front of a vehicle. Measured
// 2026-11-29 with 64 players at the same time: the longest queue time was 14 s
// with the path rule. With 5 s, 7 of 34 spawns without the rule were hit from
// behind in less than 0.5 s.
$IDR::Spawn::RetryMS = 500;
$IDR::Spawn::PathMaxWaitMS = 30000;
// The spline parameter step that measures the road direction at the spawn node
// (see IDRRoad::segmentPose). IDRChain::sampleSegment uses 0.001. That step is only
// ~0.05 units long. Because TorqueScript numbers have 6 digits, such a step
// gives ~1 degree of noise at |coordinates| in the hundreds. A value of 0.01
// (~0.5 units) keeps the noise near 0.1 degree, with no visible curve bias.
$IDR::Spawn::TangentStep = 0.01;
// The projectile of the spawn effect around a new player or bot vehicle
// (IDRVehicle::spawnEffect). spawnProjectile is the effect of a vehicle
// spawn brick in the base game. "" turns the effect off.
$IDR::Spawn::EffectProjectile = "spawnProjectile";
// The size of the spawn effect. 1.0 is the size of the base game effect.
$IDR::Spawn::EffectScale = 2.5;
// The public owner of vehicles that no player owns (bot jeeps): one hidden brick
// in BrickGroup_888888, the same public owner as the road bricks (see
// IDRVehicle::publicOwnerBrick). It is not planted, and it does not render,
// collide or take raycasts. Thus, its datablock and position have no effect on
// the game.
$IDR::Spawn::PublicOwnerDatablock = "brick1x1fData";   // "1x1F" plate
$IDR::Spawn::PublicOwnerPosition = "0 0 -50";
