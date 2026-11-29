//-----------------------------------------------------------------------------
// Infinite Deathrace: generator configuration.
//
// This file contains every tunable constant for the road, obstacle, and brick
// pipeline, in the $IDR::* namespace. The sections are the same as in the
// Python prototype (prototype/road_gen.py, obstacle_gen.py, brick_layer.py,
// obstacles/*.py), so that it stays easy to compare the two. Do not hardcode a
// generator constant outside this file.
//
// $IDR::ClassifyLagArclen and $IDR::MergeHoldPastMerge are placeholders here.
// They depend on the size of the installed Brick_ModTer_BasicPack brick.
// BrickGrid::init() (see scripts/road_generation/bricks/brick_grid.cs) sets
// them once, at startup. It also sets $IDR::Grid::BrickSize and
// $IDR::Grid::BaseZ, which it reads from the datablock of that brick.
//-----------------------------------------------------------------------------

//=============================================================================
// Sampling (fine curve points for brick placement, not control node spacing)
//=============================================================================
// StepLength must be at most HALF of the real brick size. The measured
// BrickSize for brick8Cube1Data is 4.0. If the distance between samples is
// more than half of the brick size, the samples miss cells on the outer side
// of curves. This leaves holes inside the road. The prototype uses 4.0 because
// its bricks are 16 wide (4 samples for each brick). A value of 4.0 here gives
// only 1 sample for each brick. Measured 2026-11-27 on the same road:
//   - at 4.0: 65 interior holes.
//   - at 2.0: no interior holes. Only 2 edge notches remain, at the start of
//     the road and at a branch junction.
$IDR::StepLength = 2.0;            // target distance in world units between fine curve samples
$IDR::MinSamplesPerChunk = 4;      // minimum number of samples for each chunk, also for very short chunks

//=============================================================================
// Generation window (controls the "infinite" behavior)
//=============================================================================
// GenerateAhead is the length of road that the generator makes at the start.
// After that, checkpoints add one generator iteration for each section that a
// player reaches. Thus, the road ahead of the leader stays about this long.
// The code measures this lead in sections, not in units.
$IDR::GenerateAhead = 1000;
$IDR::TrailBehind = 400;        // delete road that is this far behind the leader (the start of the furthest-reached section)

//=============================================================================
// Chunk placement (control node spacing)
//=============================================================================
$IDR::ChunkLengthMin = 30.0;
$IDR::ChunkLengthMax = 70.0;
$IDR::MaxChunkTurn = 0.55;         // maximum heading change (rad) for each chunk, before the safety clamp below

// North bias: pull the heading of the free walk toward a fixed preferred
// direction, in proportion to the current drift. This prevents an accumulation
// of large heading swings on the track. Such swings force an unsafe, sharp turn
// when a fork later rejoins main.
$IDR::NorthHeading = -$piOver2;
$IDR::NorthBiasStrength = 0.35;

//=============================================================================
// Width
//=============================================================================
$IDR::MinWidth = 16.0;
$IDR::MaxWidth = 64.0;
$IDR::WidthMaxNodeDelta = 8.0;     // maximum width change from one control node to the next

//=============================================================================
// Heading range limit: the guarantee against self-intersection
//
// Track the minimum and maximum heading in a recent window of
// TurnLimitWindowArclen of travel. The window is sized to include all of the
// active road. Clamp every new heading, so that the range (max - min) never
// exceeds TurnLimitRadians. This is what really makes sure that the road never
// crosses itself. Two simpler methods were tried first and failed. See the
// comment on the constants block in prototype/road_gen.py.
//=============================================================================
$IDR::TurnLimitWindowArclen = $IDR::GenerateAhead + $IDR::TrailBehind;
$IDR::TurnLimitRadians = 2.2;      // a heading range of ~126 degrees is permitted in the window

//=============================================================================
// Forks and rejoins (the road splits into two paths that later rejoin)
//=============================================================================
// ForkChance is high for now, so that forks are easy to see in tests. Decrease
// it again (for example, to 0.01-0.03) when the feel is correct.
$IDR::ForkChance = 0.15;                  // probability for each chunk that a fork starts
$IDR::ForkCooldownChunks = 6;             // minimum number of chunks between forks
$IDR::ForkMinChunksBeforeRejoin = 3;      // the branch must diverge for at least this many chunks first
$IDR::ForkMaxChunksBeforeRejoin = 9;      // at this many chunks, force the rejoin decision
$IDR::RejoinChance = 0.35;                // probability for each eligible chunk of a decision to rejoin
$IDR::RejoinApproachChunks = 3;           // nominal number of chunks that both paths use to curve into the merge node

// The maximum turn of the first chunk of a branch away from the shared fork
// point (with a random sign). All later chunks obey the normal MaxChunkTurn
// and heading window limits again. The value is intentionally more than
// MaxChunkTurn. It also has a minimum, so that the turn is never near zero. A
// turn near zero would send the branch parallel to the road that it just left,
// and overlap that road for a short distance.
$IDR::ForkAbruptTurnMin = mDegToRad(45);
$IDR::ForkAbruptTurnMax = 1.3;

//=============================================================================
// Obstacle types: ordered registry and data for each type
//
// IDRObstacleGen::rollType() compares one shared random roll with these types,
// in this order. The first type whose cumulative chance threshold is more than
// the roll wins. The sum of the chances must be well below 1.
//
// Only the types in $IDR::Obstacle::Types (TAB-separated) can occur.
//
// ColorID is the paint color (an index in colorSet.txt) of the road bricks of
// an obstacle. All types use the plain road color, because the gap and its
// ramp, the holes, the bumps, the spikes, or the ramp show where they are.
//
// ModifiesBricks = 1 holds the road cells of an obstacle until its
// modifyBricks() function ran (Gap and Holes must delete cells before they
// spawn). With 0, the cells spawn at classification, and modifyBricks() runs
// after all of them spawned (Bumps, Spikes and Ramp put bricks on top of
// spawned road).
//=============================================================================
$IDR::Obstacle::Types = "Gap" TAB "Holes" TAB "Bumps" TAB "Spikes" TAB "Ramp";

$IDR::Obstacle::Chance["Gap"] = 0.10;
$IDR::Obstacle::MinSections["Gap"] = 1;
$IDR::Obstacle::MaxSections["Gap"] = 1;
$IDR::Obstacle::ColorID["Gap"] = 20;       // Soft sand, the same as the plain road
$IDR::Obstacle::ModifiesBricks["Gap"] = 1;

$IDR::Obstacle::Chance["Holes"] = 0.04;
$IDR::Obstacle::MinSections["Holes"] = 3;
$IDR::Obstacle::MaxSections["Holes"] = 10;
$IDR::Obstacle::ColorID["Holes"] = 20;     // Soft sand, the same as the plain road
$IDR::Obstacle::ModifiesBricks["Holes"] = 1;
// PerSection = 1: the code holds the cells of a Holes instance until all of its
// cells are classified. With one instance for a long run, the road of the first
// section would wait for the last section.
$IDR::Obstacle::PerSection["Holes"] = 1;

$IDR::Obstacle::Chance["Bumps"] = 0.04;
$IDR::Obstacle::MinSections["Bumps"] = 1;
$IDR::Obstacle::MaxSections["Bumps"] = 10;
$IDR::Obstacle::ColorID["Bumps"] = 20;     // Soft sand, the same as the plain road
$IDR::Obstacle::ModifiesBricks["Bumps"] = 0;

$IDR::Obstacle::Chance["Spikes"] = 0.04;
$IDR::Obstacle::MinSections["Spikes"] = 1;
$IDR::Obstacle::MaxSections["Spikes"] = 10;
$IDR::Obstacle::ColorID["Spikes"] = 20;    // Soft sand, the same as the plain road
$IDR::Obstacle::ModifiesBricks["Spikes"] = 0;
// PerSection = 1: each section of a spike run gets its spikes on its own, soon
// after its road exists. With one instance for a long run, the spikes appear only
// after the last section exists. Measured 2026-11-27 with 10 sections: the first
// spikes then appeared 30 to 116 units BEHIND the leader.
$IDR::Obstacle::PerSection["Spikes"] = 1;

$IDR::Obstacle::Chance["Ramp"] = 0.04;
$IDR::Obstacle::MinSections["Ramp"] = 1;
$IDR::Obstacle::MaxSections["Ramp"] = 1;
$IDR::Obstacle::ColorID["Ramp"] = 20;      // Soft sand, the same as the plain road
$IDR::Obstacle::ModifiesBricks["Ramp"] = 0;

$IDR::Obstacle::CooldownEdges = 5;         // minimum number of plain road edges between obstacle instances, for each chain
// Length of a gap along the road: the number of grid rows that the cut deletes.
// One row is one brick (4 units). The minimum is 1. A cut needs a north-south
// line of (Length + 2) square cells in the obstacle: the gap, one cell for the
// ramp, and one cell to land on. A large value makes more gaps fail this test,
// and then the road stays complete.
$IDR::Obstacle::Gap::Length = 4;
$IDR::NoRow = -2147483647;                 // value that means "no gap row found" (a real grid y never reaches it)

// Holes (scripts/road_generation/obstacles/obstacle_holes.cs). A hole is 1x1,
// 1x2 or 2x2 road cells (one cell is 4 units wide). The obstacle packs holes into its road
// cells until no more fit (random order, see the file).
//
// Spacing is the minimum number of road cells between two holes, also
// diagonally (minimum 1: holes never touch).
$IDR::Obstacle::Holes::Spacing = 1;
// The chances that a try in the first packing pass is 2x2 or 1x2 (along X or Y
// at random). Else it is 1x1. The sum must be at most 1. The second pass fills
// the remaining space with 1x1 holes. Thus, the real shares of 2x2 and 1x2 holes
// are lower than these values.
$IDR::Obstacle::Holes::Chance2x2 = 0.5;
$IDR::Obstacle::Holes::Chance1x2 = 0.3;
// The chance that a cell of a hole is a wedge in a corner of the hole (else the
// cell is empty). The code decides it for each cell.
$IDR::Obstacle::Holes::CornerWedgeChance = 0.5;

// Bumps, Spikes and Ramp put bricks on top of the road.
//
// Tolerance (world units) of their support and spacing tests. TorqueScript
// numbers have 6 significant digits. Thus, at coordinates in the thousands, a
// value can move by about 0.01. The support tests use this tolerance in the
// conservative direction: a cell that a brick possibly touches must also give
// support.
$IDR::Obstacle::Epsilon = 0.02;
// The engine moves a brick onto its own position grid. A position that is not
// on that grid moves by up to 0.5 units, with no simple rule (measured
// 2026-11-27: X 3000.3 -> 3000 but 3000.4 -> 3000.5). Positions that are exact
// multiples of 0.5 do not move. Thus, a bump, spike or ramp center is on this grid,
// so that its real footprint is the footprint that the support test checks. The
// center is still not aligned with the 4 unit road grid.
$IDR::Obstacle::PositionStep = 0.5;

// Bumps (scripts/road_generation/obstacles/obstacle_bumps.cs). One bump is a
// pyramid of 4 bricks with a random center, 8 x 8 units wide and 1 unit tall.
// The obstacle tries to put mFloor(cells * PerCell + random) bumps on its road
// cells. A bump needs a full square road brick of the obstacle under every
// point of its floor. A dense packing with Spacing = 2 is about 0.16 bumps for
// each cell.
$IDR::Obstacle::Bumps::PerCell = 0.08;
$IDR::Obstacle::Bumps::TriesPerBump = 30;  // random positions to try for each bump of the target
$IDR::Obstacle::Bumps::Spacing = 2.0;      // minimum free space between the bounding boxes of two bumps
// The 4 quarters of a bump (TAB-separated fields). Each field: the key in
// $IDR::Brick::BumpAngleID, then the X and Y sign of the offset of the quarter
// from the bump center.
$IDR::Obstacle::Bumps::Quarters = "-X-Y -1 -1" TAB "-X+Y -1 1" TAB "+X+Y 1 1" TAB "+X-Y 1 -1";

// Spikes (scripts/road_generation/obstacles/obstacle_spikes.cs). One spike is
// one brick, 4 x 4 units wide and 4 or 8 units tall, with a random center,
// datablock and rotation. The obstacle tries to put
// mFloor(cells * PerCell + random) spikes on its road cells. A spike needs a
// full square road brick of the obstacle under all of its footprint.
//
// Spacing is the spread: the minimum free space (world units) between the
// bounding boxes of two spikes, on X or on Y. Increase it if the spikes are too
// close together. A large value also limits the number of spikes that fit, so
// the obstacle can place fewer than PerCell asks for.
$IDR::Obstacle::Spikes::Spacing = 8.0;
$IDR::Obstacle::Spikes::PerCell = 0.04;
$IDR::Obstacle::Spikes::TriesPerSpike = 30;  // random positions to try for each spike of the target

//=============================================================================
// Brick grid
//=============================================================================
// This file does not set $IDR::Grid::BrickSize (cell width) or
// $IDR::Grid::BaseZ (the world Z of all ground bricks). The track is flat for
// now (see rough-plan.md, Stage 1). BrickGrid::init() calculates both values
// from the datablock of the square brick, so that they match the installed
// brick pack. ClassifyLagArclen depends on BrickSize, so that function also
// sets its final value.
$IDR::ClassifyLagArclen = 0;
// A merging fork retires. The code still holds the last shape decisions for
// that merge. It releases them after the placed road of main advances this
// much farther (see BrickGrid::mergeHoldFrom). BrickGrid::init() sets this to
// ClassifyLagArclen. Measured in the prototype (2026-11-27): 0 corner pieces
// stayed inside the merged road, and the lead over the leader did not become
// smaller. Values of 2x and 3x only made the lead smaller.
$IDR::MergeHoldPastMerge = 0;

$IDR::ControlNodePlacementLookback = 4;    // number of control nodes that brick placement of a live chain stays behind the frontier
$IDR::Grid::ClientID = 888888;             // client id that is not a player, for server ownership of spawned bricks (retail convention)
$IDR::Grid::PlainRoadColorID = 20;         // Soft sand (255,224,156): untagged road and corner cells

// The print (texture) on every road brick, as "<aspectRatio>/<file name>" from
// Print_ModTer_Default. The print is partly transparent. Thus, the brick color
// shows through it, and obstacle colors stay visible.
$IDR::Brick::PrintName = "ModTer/sand03";

$IDR::Brick::SquareDatablock = "brick8Cube1Data";
$IDR::Brick::WedgeDatablock = "brick8Wedge1Data";

// A ramp is a second brick ON TOP of a normal road brick. It climbs from the
// road surface. Thus, a vehicle can jump from it.
$IDR::Brick::RampDatablock = "brick8Ramp3Data";   // "8x Ramp 1/2h" (2 units tall)
$IDR::Brick::RampPrintName = "ModTer/brickTOP";   // block texture
$IDR::Brick::RampColorID = 8;                     // Standard brown (100,50,0)

// The brick of the Ramp obstacle (obstacle_ramp.cs): 8 x 8 units, 4 units tall.
// It uses RampPrintName and RampColorID, the same as a gap ramp. Its angleID
// comes from RampClimbAngleID (below), by the direction of the road.
$IDR::Brick::ObstacleRampDatablock = "brick16Ramp3Data";  // "16x Ramp 1/2h"

// angleID (0-3) sets the direction of the wedge or ramp model in 90 degree
// steps. angleID alone does not rotate a brick. The spawner changes it into a
// real rotation (IDRBrickSpawner::angleRotation, the same as the save loader
// of the base game).
//
// Every value below was MEASURED live (2026-11-27). For each angleID, one
// brick was planted with the real rotation. Then a raycast straight down at
// each quadrant showed which part of the footprint is solid. Grid coordinates
// map directly to world coordinates (world X = grid x, world Y = grid y).
// Thus, the names of the prototype map as follows:
//   "tl" = -X/-Y corner
//   "tr" = +X/-Y corner
//   "br" = +X/+Y corner
//   "bl" = -X/+Y corner
//   north = -Y
// See _CORNER_CUTS in prototype/brick_layer.py: the cut corner is diagonally
// opposite the pair of filled neighbors.
//
//   angleID   wedge cuts corner   ramp climbs toward
//      0        -X -Y  (tl)            +X
//      1        -X +Y  (bl)            -Y
//      2        +X +Y  (br)            -X
//      3        +X -Y  (tr)            +Y
//
// When angleID increases, the model turns CLOCKWISE, seen from above. The
// earlier values (2026-09-16) assumed the opposite direction. For this reason,
// the earlier values for "tr"/"bl" and the ramp were swapped.
$IDR::Brick::WedgeAngleID["tl"] = 0;
$IDR::Brick::WedgeAngleID["bl"] = 1;
$IDR::Brick::WedgeAngleID["br"] = 2;
$IDR::Brick::WedgeAngleID["tr"] = 3;

// As in Gap.modify_bricks, the gap ramp is always on the row south (+Y) of the
// deleted gap row. The road runs north (-Y, NorthHeading). Thus, the ramp must
// climb toward -Y, that is, toward the gap.
$IDR::Brick::RampAngleID["S"] = 1;

// The angleID of a ramp that climbs toward each grid axis (the table above).
$IDR::Brick::RampClimbAngleID["+X"] = 0;
$IDR::Brick::RampClimbAngleID["-Y"] = 1;
$IDR::Brick::RampClimbAngleID["-X"] = 2;
$IDR::Brick::RampClimbAngleID["+Y"] = 3;

// A bump quarter is a second brick ON TOP of a road brick, as a ramp is.
// "8x CornerA 1/4h" has a triangle floor and its peak above one corner. Its
// floor triangle is the same as the floor of the wedge. Thus, at each angleID,
// the peak is diagonally opposite the corner that the wedge cuts (table above):
// angleID 0 = peak at +X+Y, 1 = +X-Y, 2 = -X-Y, 3 = -X+Y. The key is the quarter
// of the bump (offset from the bump center). Each quarter has its peak at the
// center, which is the opposite corner of the quarter.
$IDR::Brick::BumpDatablock = "brick8CornerA4Data";  // "8x CornerA 1/4h" (1 unit tall)
$IDR::Brick::BumpPrintName = "ModTer/ground";       // ground texture
$IDR::Brick::BumpColorID = 6;                       // Standard gray (0.5,0.5,0.5)
$IDR::Brick::BumpAngleID["-X-Y"] = 0;  // peak at +X+Y
$IDR::Brick::BumpAngleID["-X+Y"] = 1;  // peak at +X-Y
$IDR::Brick::BumpAngleID["+X+Y"] = 2;  // peak at -X-Y
$IDR::Brick::BumpAngleID["+X-Y"] = 3;  // peak at -X+Y

// A spike is one of these bricks, on top of a road brick (TAB-separated). Each
// one has a footprint of 8 x 8 studs. "8x CornerA" has a triangle floor,
// "8x CornerC" a square floor. Both have one peak above a corner. The "Steep"
// bricks are 8 units tall, the others 4.
$IDR::Brick::SpikeDatablocks = "brick8CornerC5Data" TAB "brick8CornerA5Data" TAB "brick8CornerA1Data" TAB "brick8CornerC1Data";
$IDR::Brick::SpikePrintName = "ModTer/ground";      // ground texture
$IDR::Brick::SpikeColorID = 7;                      // Standard dark gray

//=============================================================================
// Player and vehicle spawns (scripts/gameplay/vehicle_spawn.cs)
//=============================================================================
// The track position of a player who spawns or respawns. It is this fraction of
// the distance from the leader (the start of the furthest-reached section) BACK
// to the oldest end of the track. 0.0 = at the leader. 1.0 = at the oldest end,
// which is about to be deleted. The position is always behind the leader. Thus,
// a respawn never reaches a live checkpoint and never advances the track.
$IDR::Spawn::BehindLeaderFraction = 0.5;
$IDR::Spawn::VehicleDatablock = "JeepVehicle";   // Vehicle_Jeep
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

//=============================================================================
// Bots (scripts/gameplay/bots.cs): AI drivers in jeeps
//=============================================================================
// Bots are not players. They are not minigame members, and the checkpoints do
// not track them. Thus, a bot never advances the track.
//
// The number of bots that are alive at the same time. When a bot dies, a new
// bot spawns (after the stagger time). A bot that falls behind is not removed:
// it can catch up, or it dies when the road under it is deleted (TrailBehind).
$IDR::Bot::Count = 10;
// The spawn position of a new bot: this distance (along the road) AHEAD of the
// leader. The leader is the start of the furthest-reached section, so the
// furthest player can be up to one section (30-70 units) past it.
$IDR::Bot::SpawnAhead = 200.0;
// A random value from -SpawnSpread to +SpawnSpread is added to SpawnAhead for
// each spawn. Without it, all bots spawn at the same node while the leader
// does not move.
$IDR::Bot::SpawnSpread = 60.0;
// A bot more than this distance (along the road) AHEAD of the leader is deleted,
// and a new bot spawns at SpawnAhead again. This occurs when no player moves
// forward (for example, the leader died). It must be more than
// SpawnAhead + SpawnSpread, else a new bot can be deleted immediately
// (IDRBots::init writes an error if it is not).
$IDR::Bot::DespawnAhead = 500.0;
// The health of a new bot jeep, as a fraction (0 to 1) of the full health of
// the vehicle datablock.
$IDR::Bot::VehicleHealthFraction = 0.2;
// How long an abandoned jeep (its bot died or left it) stays, in milliseconds,
// if no player gets in it. It does not count toward $IDR::Bot::Count.
$IDR::Bot::VehicleLingerMS = 10000;
// A bot whose jeep is destroyed hops out and continues on foot (see bots.cs).
// Throttle of a bot on foot, 0.0 to 1.0.
$IDR::Bot::FootMoveSpeed = 1.0;
// The hop: the bot starts this far above the position of the jeep, with this
// upward speed.
$IDR::Bot::BailHeight = 2.0;
$IDR::Bot::BailUpSpeed = 8.0;
// A bot that hopped out takes no damage for the burn time of the jeep plus this
// time, so that the explosions of the jeep do not kill it. Water still kills it.
$IDR::Bot::BailProtectExtraMS = 1000;
// The minimum time between two bot spawns, in milliseconds. Thus, bots do not
// all spawn at the same time.
$IDR::Bot::SpawnStaggerMS = 3000;

// Throttle of a bot, 0.0 to 1.0 (AIPlayer::setMoveSpeed). Measured 2026-11-28
// on the road from a standstill: 1.0 = 30 units/s (the same as a player at full
// throttle), 0.8 = 24 units/s. The jeep slows down only slowly when this value
// goes down while it moves.
$IDR::Bot::MoveSpeed = 0.7;
// Navigation: each bot drives to a random point in the next road segment (the
// road between two control nodes). When the bot is this near to the point, or
// has passed it, it selects a random point in the segment after that one.
$IDR::Bot::ReachDistance = 12.0;
// The random point is at most this fraction of (half road width - EdgeMargin)
// from the centerline.
$IDR::Bot::LateralFraction = 0.8;
$IDR::Bot::EdgeMargin = 4.0;
// AIPlayer move tolerance. Keep it less than ReachDistance, so that a bot
// selects its next point before the engine stops it at the current point.
$IDR::Bot::MoveTolerance = 3.0;
// A new bot does not spawn within this distance of another vehicle or player.
$IDR::Bot::SpawnClearance = 10.0;
$IDR::Bot::ThinkMS = 200;                       // time between bot updates
$IDR::Bot::PlayerDatablock = "PlayerNoJet";     // body of a bot ("No-Jet Player")

//=============================================================================
// Points (scripts/scoring/): every setting that gives or removes points
//
// These values are the defaults of Slayer preferences. The "Infinite Deathrace"
// game mode (scripts/hooks.cs) and scripts/scoring/prefs.cs give them to
// Slayer when the minigame starts. Thus, they also show in the Slayer menu.
// A change in the menu stays until the server stops. A change here is
// permanent. Do not add rows for these settings to slayer.mgame.csv, because a
// row there replaces the value here.
//
// "Credit": a player who damaged a target, or the vehicle in which the target
// was, in the last CreditSeconds seconds. If a target dies, or a vehicle is
// destroyed, with no direct enemy cause (water, suicide, crash), the player
// with the latest damage gets the kill. Each other player with credit gets an
// assist.
//=============================================================================
$IDR::Points::KillPlayer = 50;
$IDR::Points::AssistPlayer = 25;
$IDR::Points::KillBot = 20;
$IDR::Points::AssistBot = 10;
// A suicide, and a death with no player to give it to.
$IDR::Points::Suicide = 0;
$IDR::Points::Death = 0;
$IDR::Points::CreditSeconds = 10;

// Points to destroy a vehicle that had the full health of the reference
// vehicle. Other vehicles give points in proportion to the health that they had
// when they spawned (rounded). For example, a bot jeep that spawned with 20%
// health gives 4 points. There are no points for your own vehicle, and no
// vehicle assists.
$IDR::Points::Vehicle = 20;
$IDR::Points::VehicleReference = "JeepVehicle";

// A player gets 1 point for this number of new track segments. Only segments
// past the furthest segment of that player count. 0 turns this off.
$IDR::Points::SegmentsPerPoint = 10;

// Killing sprees (the "Bonus Kills" module of Slayer). From kill number
// SpreeStart in one life, each kill gives SpreeBonus more points. A second kill
// less than 1 second after the last one gives MultiKillBonus more points (the
// exact rule is in Slayer, server/modules/BK.cs). Bot kills count.
$IDR::Points::SpreeStart = 3;
$IDR::Points::SpreeBonus = 15;
$IDR::Points::MultiKillBonus = 20;

//=============================================================================
// Checkpoints (scripts/progress/): generation depends on player progress
//=============================================================================
// Each track section (for each road chain) has one invisible box, fitted to the
// road of the section. For the padding, see scripts/progress/section_volume.cs.
$IDR::Checkpoint::PollMS = 100;    // time between tests of the player positions
// Extra space around the road on every side. It must be at least one brick cell
// DIAGONAL (4 * sqrt(2) = 5.66). One sample point anywhere in a cell fills the
// cell, so the far corner of the cell can be that far from the point. With this
// padding, every brick is fully inside the box of the section whose sample
// filled it. Measured 2026-11-27: with 5.0, 1 corner of 1511 bricks was outside
// by 0.13 units.
$IDR::Checkpoint::Padding = 6.0;
$IDR::Checkpoint::Height = 40.0;   // top of the box, above the road surface (includes jumps)
$IDR::Checkpoint::Below = 5.0;     // bottom of the box, below world z = 0
// Stall guard (IDRPipeline::topUp): after an advance, if fewer than MinLive
// checkpoints can trigger, run extra iterations (MaxTopUp at most) until a
// sufficient number are armed. Usually, no extra iterations are necessary. The
// guard is important near a fork merge, whose bricks wait for more iterations.
$IDR::Checkpoint::MinLive = 1;
$IDR::Checkpoint::MaxTopUp = 20;

//=============================================================================
// Debug (TEMPORARY, see scripts/debug/)
//=============================================================================
// Show checkpoint outlines (scripts/debug/checkpoint_debug.cs). To change
// this in the game, use /dcpoutlines. Colors:
//   gray    not armed yet
//   white   can trigger
//   yellow  reached, or a checkpoint at or ahead of it was reached
$IDR::Debug::ShowCheckpoints = 0;
