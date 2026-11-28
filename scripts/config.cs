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
$IDR::GenerateAhead = 500;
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
// Only the types in $IDR::Obstacle::Types can occur. Only Gap is in the list
// now. Holes, Bumps, and Pillars have no behavior yet. Add their names to the
// list to show them as colored road.
//
// ColorID is the paint color (an index in colorSet.txt) of the road bricks of
// an obstacle. Gap uses the plain road color, because the gap and its ramp show
// where it is. The other colors are approximate matches for the placeholder RGB
// colors of the prototype.
//=============================================================================
$IDR::Obstacle::Types = "Gap";

$IDR::Obstacle::Chance["Gap"] = 0.10;
$IDR::Obstacle::MinSections["Gap"] = 1;
$IDR::Obstacle::MaxSections["Gap"] = 1;
$IDR::Obstacle::ColorID["Gap"] = 20;       // Soft sand, the same as the plain road
$IDR::Obstacle::ModifiesBricks["Gap"] = 1;

$IDR::Obstacle::Chance["Holes"] = 0.04;
$IDR::Obstacle::MinSections["Holes"] = 1;
$IDR::Obstacle::MaxSections["Holes"] = 5;
$IDR::Obstacle::ColorID["Holes"] = 7;      // Standard dark gray  (prototype: 95,92,90)
$IDR::Obstacle::ModifiesBricks["Holes"] = 0;

$IDR::Obstacle::Chance["Bumps"] = 0.04;
$IDR::Obstacle::MinSections["Bumps"] = 1;
$IDR::Obstacle::MaxSections["Bumps"] = 5;
$IDR::Obstacle::ColorID["Bumps"] = 8;      // Standard brown      (prototype: 150,132,70)
$IDR::Obstacle::ModifiesBricks["Bumps"] = 0;

$IDR::Obstacle::Chance["Pillars"] = 0.04;
$IDR::Obstacle::MinSections["Pillars"] = 1;
$IDR::Obstacle::MaxSections["Pillars"] = 5;
$IDR::Obstacle::ColorID["Pillars"] = 25;   // Soft purple         (prototype: 180,95,210)
$IDR::Obstacle::ModifiesBricks["Pillars"] = 0;

$IDR::Obstacle::CooldownEdges = 5;         // minimum number of plain road edges between obstacle instances, for each chain
// Length of a gap along the road: the number of grid rows that the cut deletes.
// One row is one brick (4 units). The minimum is 1. A cut needs a north-south
// line of (Length + 2) square cells in the obstacle: the gap, one cell for the
// ramp, and one cell to land on. A large value makes more gaps fail this test,
// and then the road stays complete.
$IDR::Obstacle::Gap::Length = 4;
$IDR::NoRow = -2147483647;                 // value that means "no gap row found" (a real grid y never reaches it)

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
// If there is no brick under the selected node (a gap, or bricks that are not
// spawned yet), try this many nodes on each side before you stop.
$IDR::Spawn::SearchNodes = 6;
// The spline parameter step that measures the road direction at the spawn node
// (see IDRVehicleSpawn::headingAt). sampleSegment uses 0.001. That step is only
// ~0.05 units long. Because TorqueScript numbers have 6 digits, such a step
// gives ~1 degree of noise at |coordinates| in the hundreds. A value of 0.01
// (~0.5 units) keeps the noise near 0.1 degree, with no visible curve bias.
$IDR::Spawn::TangentStep = 0.01;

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
$IDR::Debug::ShowCheckpoints = 1;
