//-----------------------------------------------------------------------------
// Infinite Death Race config: racer spawns (players and bots).
//
// main.cs loads this file.
//-----------------------------------------------------------------------------

//=============================================================================
// Spawn search (scripts/gameplay/vehicle_spawn.cs)
//=============================================================================
// Players and bots spawn with the same rules. A position on the main road is a
// fraction of the distance from the leader (the start of the furthest-reached
// section) BACK to the oldest end of the track: 0.0 = at the leader, 1.0 = at the
// oldest end, which is about to be deleted. A spawn is always behind the leader.
// Thus, a new racer never reaches a live checkpoint.
//
// The search starts at BehindLeaderFraction. Then it tries SearchStep units
// behind, SearchStep units ahead, 2 x SearchStep behind, and so on. It stops at
// BehindLeaderFractionBack (behind) and BehindLeaderFractionFront (ahead). It
// also stays at least TailMargin units ahead of the oldest end of the track.
$IDR::Spawn::BehindLeaderFraction = 0.7;
$IDR::Spawn::BehindLeaderFractionBack = 0.8;
$IDR::Spawn::BehindLeaderFractionFront = 0.3;
$IDR::Spawn::TailMargin = 150.0;
$IDR::Spawn::SearchStep = 10.0;
// Distance to the other racers, along the road. A spawn AHEAD of a racer must be
// at least ClearAhead in front of it, because the racer drives toward the new
// jeep. A spawn BEHIND a racer must be at least ClearBehind behind it. A racer
// who is not on the main road (a fork branch) must be at least ClearAhead away
// in a straight line. A jeep at full throttle makes 30 units per second.
$IDR::Spawn::ClearAhead = 70.0;
$IDR::Spawn::ClearBehind = 20.0;
// The spawn queue (scripts/gameplay/spawn_queue.cs) makes one spawn (a player or
// a bot) at most each IntervalMS. Players go before bots, and a player goes
// before each player who entered the queue later.
$IDR::Spawn::IntervalMS = 1000;
// If no position passes, the queue tries again after RetryMS. A player waits
// with a message (see config/spawn_room.cs, StartWait::NoSpotText).
$IDR::Spawn::RetryMS = 1000;

//=============================================================================
// The new jeep
//=============================================================================
$IDR::Spawn::VehicleDatablock = "NewJeepVehicle";   // "NewJeep" (Vehicle_NewJeep)
// The player type of a racer. The player gets it at Start Racing. The player
// type in the spawn room is the one of the minigame (slayer.mgame.csv).
// It has more inventory slots (scripts/gameplay/inventory.cs). Its maxTools must
// equal that of the spawn room type, or the items change when the type changes.
$IDR::Spawn::PlayerDatablock = "IDRRacerPlayer";     // "IDR Racer" (like "No-Jet Player")
$IDR::Spawn::HeightAboveRoad = 1.0;             // world units above the road surface
// At each position, the code tries lanes across the road, with this distance
// between them. A position has as many lanes as its width permits.
$IDR::Spawn::LaneSpacing = 7.0;
$IDR::Spawn::EdgeMargin = 3.0;                  // keep each lane at least this far inside the road edge
// A spawn point is at least this far from every spike, obstacle ramp and hole. The jeep reaches 3.9
// units from its origin (model bounds of NewJeep.dts: x +-1.90, y -3.18 to
// 3.36).
$IDR::Spawn::ObstacleClearance = 4.5;
// Occupancy rule (IDRVehicleSpawn::testPoint): a new jeep overlaps no vehicle
// and no player. The box of a new jeep relative to its origin: half of its
// width, and its reach to the back, the front, below and above. From the model
// bounds of NewJeep.dts: x +-1.90, y -3.18 to 3.36, z -0.15 to 3.45.
$IDR::Spawn::BoxHalfWidth = 1.9;
$IDR::Spawn::BoxBack = 3.18;
$IDR::Spawn::BoxFront = 3.36;
$IDR::Spawn::BoxBottom = -0.15;
$IDR::Spawn::BoxTop = 3.45;
// The free space between the box of a new jeep and a vehicle or player: across
// and along the heading of the new jeep, and vertically.
$IDR::Spawn::ClearanceAcross = 0.5;
$IDR::Spawn::ClearanceAlong = 1.0;
$IDR::Spawn::ClearanceVertical = 2.0;
// A new spawn also avoids the point of each spawn of the last ReserveMS.
$IDR::Spawn::ReserveMS = 500;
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

//=============================================================================
// Launch guard (scripts/gameplay/launch_guard.cs)
//=============================================================================
// A physics glitch can launch a vehicle into the air at a very high speed (for
// example, when one jeep rams another). The guard moves a launched vehicle that
// carries a player racer back onto the road, near where it was before the
// launch, with all its riders. Bot jeeps are not moved.
//
// Heights are of the vehicle origin above the road surface ($IDR::Grid::RoadTopZ).
// A jeep on the road is at about 0.6. Measured 2026-12-08 (scripts/debug/
// launch_test.cs): normal driving, ramps, bumps and ram hits reached a height of
// 4.8, an upward speed of 9.3 and a speed of 40.6. A ramp jump at full throttle
// can reach about 9. A glitch launch had an upward speed of 47.5 and a speed of
// 99.6, and was 10.4 high 100 ms later. A speed of 100 for one tick also occurred
// on the road with no launch. Thus, speed alone is not a launch.
//
// A vehicle is launched if:
//   - it is higher than MinHeight, and it goes up faster than UpSpeed or it
//     is faster than Speed, or
//   - it is higher than MaxHeight.
$IDR::Launch::MinHeight = 6.0;
$IDR::Launch::UpSpeed = 20.0;
$IDR::Launch::Speed = 55.0;
$IDR::Launch::MaxHeight = 15.0;
$IDR::Launch::CheckMS = 100;                    // time between two checks
// The guard records the position of a vehicle as safe when it is lower than
// SafeHeight and slower than Speed. The new position is near the last safe
// position: at most SearchRange units along the road in each direction.
$IDR::Launch::SafeHeight = 2.5;
$IDR::Launch::SearchRange = 80.0;
// An obstacle zone (holes, bumps, spikes) can be up to 10 sections long, and no
// road in it is free. If no point is free in SearchRange, the guard takes the
// nearest free road behind the safe position, at most WideRange units back, and
// else the nearest ahead of it.
$IDR::Launch::WideRange = 700.0;
// The new position first must be at least ClearAhead in front of each other
// racer and ClearBehind behind each other racer (smaller than the distances of
// a spawn). If no position passes, the only rule is that the vehicle overlaps
// no vehicle and no player (the occupancy rule of a spawn).
$IDR::Launch::ClearAhead = 30.0;
$IDR::Launch::ClearBehind = 12.0;
// The center print to each player in the vehicle.
$IDR::Launch::Message = "<font:Impact:32>\c6Vehicle physics glitch detected<br><font:Impact:24>\c6You were put back on the track";
$IDR::Launch::MessageSeconds = 3;

//=============================================================================
// The main road (scripts/gameplay/road_query.cs)
//=============================================================================
// IDRRoad::project: a point counts as on the main road if it is at most this far
// outside the road edge.
$IDR::Road::OffRoadMargin = 5.0;
