//-----------------------------------------------------------------------------
// Infinite Deathrace -- generator configuration.
//
// Every tunable constant for the road/obstacle/brick pipeline lives here,
// namespaced under $IDR::*, grouped into the same sections as the Python
// prototype (prototype/road_gen.py, obstacle_gen.py, brick_layer.py,
// obstacles/*.py) so the two stay easy to diff against each other. Nothing
// outside this file should hardcode a generator constant.
//
// $IDR::ClassifyLagArclen and $IDR::MergeHoldPastMerge are placeholders here
// -- they depend on the size of the installed Brick_ModTer_BasicPack brick.
// BrickGrid::init() (see scripts/road_generation/bricks/brick_grid.cs) sets
// them once, at startup, together with $IDR::Grid::BrickSize and
// $IDR::Grid::BaseZ, which it reads from that brick's datablock.
//-----------------------------------------------------------------------------

//=============================================================================
// Sampling (fine curve points, for brick placement -- not control-node spacing)
//=============================================================================
// StepLength must stay at or below HALF the real brick size (BrickSize is
// measured at 4.0 for brick8Cube1Data). Samples further apart than that skip
// cells on the outer side of curves, which leaves holes inside the road.
// The prototype uses 4.0 because its bricks are 16 wide (4 samples per
// brick); at 4.0 here there is only 1 per brick (measured 2026-11-27 on the
// same road: 65 interior holes at 4.0, none at 2.0 -- only 2 edge notches
// remain, at the road start and at a branch junction).
$IDR::StepLength = 2.0;            // target world-unit spacing between fine curve samples
$IDR::MinSamplesPerChunk = 4;      // floor on samples per chunk, even for very short chunks

//=============================================================================
// Generation window (drives the "infinite" behaviour)
//=============================================================================
$IDR::GenerateAhead = 500;      // keep this much road generated in front of the leader
$IDR::TrailBehind = 200;        // delete road once it falls this far behind the leader

//=============================================================================
// Chunk placement (control-node spacing)
//=============================================================================
$IDR::ChunkLengthMin = 30.0;
$IDR::ChunkLengthMax = 70.0;
$IDR::MaxChunkTurn = 0.55;         // max heading change (rad) per chunk, before the safety clamp below

// North bias: pull free-walk heading back toward a fixed preferred direction,
// proportional to how far it's currently drifted. Keeps the track from
// accumulating the kind of large heading swings that force an unsafe sharp
// turn when a fork later has to rejoin main.
$IDR::NorthHeading = -$piOver2;
$IDR::NorthBiasStrength = 0.35;

//=============================================================================
// Width
//=============================================================================
$IDR::MinWidth = 16.0;
$IDR::MaxWidth = 64.0;
$IDR::WidthMaxNodeDelta = 8.0;     // max width change from one control node to the next

//=============================================================================
// Heading range limit -- the self-intersection guarantee
//
// Track the min and max heading seen over a trailing window spanning
// TurnLimitWindowArclen of travel (sized to cover the whole currently-active
// road), and clamp every new heading so that range (max - min) never exceeds
// TurnLimitRadians. This is what actually prevents the road from ever
// crossing itself -- see prototype/road_gen.py's constants-block comment for
// the two simpler approaches that were tried and failed before this one.
//=============================================================================
$IDR::TurnLimitWindowArclen = $IDR::GenerateAhead + $IDR::TrailBehind;
$IDR::TurnLimitRadians = 2.2;      // ~126 degrees of heading range allowed within the window

//=============================================================================
// Forks / rejoin (road splitting into two paths that later rejoin)
//=============================================================================
// ForkChance is turned up high for now so forks are easy to see while
// testing; dial it back down (e.g. 0.01-0.03) once the feel is right.
$IDR::ForkChance = 0.15;                  // probability per chunk of starting a fork
$IDR::ForkCooldownChunks = 6;             // minimum chunks between forks
$IDR::ForkMinChunksBeforeRejoin = 3;      // branch must diverge at least this many chunks first
$IDR::ForkMaxChunksBeforeRejoin = 9;      // force the rejoin decision by this many chunks
$IDR::RejoinChance = 0.35;                // probability per eligible chunk of deciding to rejoin
$IDR::RejoinApproachChunks = 3;           // nominal chunks both paths spend curving into the merge node

// How far a branch's very first chunk may kink away from the shared fork
// point (sign chosen at random), before every chunk after that goes back to
// the normal MaxChunkTurn / heading-window limits. Deliberately larger than
// MaxChunkTurn, with a floor so it can never land near zero (which would
// send the branch off parallel to, and briefly overlapping, the road it just
// split from).
$IDR::ForkAbruptTurnMin = mDegToRad(45);
$IDR::ForkAbruptTurnMax = 1.3;

//=============================================================================
// Obstacle types -- ordered registry + per-type data
//
// Rolled against a single shared dice throw, in this order, by
// IDRObstacleGen::rollType() -- first type whose cumulative chance threshold
// exceeds the roll wins. Chances should sum to comfortably less than 1.
//
// ColorID indices are approximate matches (picked from colorSet.txt) to the
// prototype's placeholder RGB colors -- purely cosmetic, retune freely.
//=============================================================================
$IDR::Obstacle::Types = "Gap" TAB "Holes" TAB "Bumps" TAB "Pillars";

$IDR::Obstacle::Chance["Gap"] = 0.10;
$IDR::Obstacle::MinSections["Gap"] = 1;
$IDR::Obstacle::MaxSections["Gap"] = 1;
$IDR::Obstacle::ColorID["Gap"] = 0;        // Standard red        (prototype: 200,60,60)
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

$IDR::Obstacle::CooldownEdges = 5;         // min plain-road edges between obstacle instances, per chain
$IDR::Obstacle::Gap::RunLength = 3;        // vertically-consecutive square cells needed to cut a clean gap
$IDR::NoRow = -2147483647;                 // "no gap row found" sentinel (a real grid-y never reaches this)

//=============================================================================
// Brick grid
//=============================================================================
// $IDR::Grid::BrickSize (cell width) and $IDR::Grid::BaseZ (world Z all
// ground bricks sit at -- the track is flat for now, see rough-plan.txt
// Stage 1) are not set here: BrickGrid::init() computes both from the square
// brick's datablock, so they match the installed brick pack.
// ClassifyLagArclen depends on BrickSize, so it's also finalized there.
$IDR::ClassifyLagArclen = 0;
// After a merging fork retires, how much further main's placed road must
// advance before the last shape decisions held for that merge are released
// (see BrickGrid::mergeHoldFrom). Set to ClassifyLagArclen in BrickGrid::init()
// -- measured in the prototype (2026-11-27): 0 corner pieces stranded inside
// merged road, with no loss of lead over the leader; 2x and 3x only cut lead.
$IDR::MergeHoldPastMerge = 0;

$IDR::ControlNodePlacementLookback = 4;    // control nodes a live chain's brick placement stays behind the frontier
$IDR::Grid::ClientID = 888888;             // non-player server-ownership client id for spawned bricks (retail convention)
$IDR::Grid::PlainRoadColorID = 20;         // Soft sand (255,224,156) -- untagged road/corner/ramp cells

// Print (texture) put on every road brick, as "<aspectRatio>/<file name>" from
// Print_ModTer_Default. It is partly transparent, so the brick color shows
// through and obstacle colors stay visible.
$IDR::Brick::PrintName = "ModTer/sand03";

$IDR::Brick::SquareDatablock = "brick8Cube1Data";
$IDR::Brick::WedgeDatablock = "brick8Wedge1Data";
$IDR::Brick::RampDatablock = "brick8Ramp1Data";

// angleID (0-3) orients the wedge/ramp model in 90-degree steps. The
// spawner turns it into a real rotation (IDRBrickSpawner::angleRotation,
// same as the base game's save loader) -- angleID by itself rotates nothing.
//
// Every value below was MEASURED live (2026-11-27): one brick planted per
// angleID with the real rotation, then raycast straight down at each
// quadrant to see which part of the footprint is solid. Grid -> world is
// direct (world X = grid x, world Y = grid y), so the prototype's names map
// as: "tl" = -X/-Y corner, "tr" = +X/-Y, "br" = +X/+Y, "bl" = -X/+Y, and
// north = -Y (see prototype/brick_layer.py's _CORNER_CUTS: the cut corner
// is diagonally opposite the filled neighbor pair).
//
//   angleID   wedge cuts corner   ramp climbs toward
//      0        -X -Y  (tl)            +X
//      1        -X +Y  (bl)            -Y
//      2        +X +Y  (br)            -X
//      3        +X -Y  (tr)            +Y
//
// Increasing angleID turns the model CLOCKWISE seen from above -- the
// opposite of what the earlier (2026-09-16) values assumed, which is why
// "tr"/"bl" and the ramp used to be swapped.
$IDR::Brick::WedgeAngleID["tl"] = 0;
$IDR::Brick::WedgeAngleID["bl"] = 1;
$IDR::Brick::WedgeAngleID["br"] = 2;
$IDR::Brick::WedgeAngleID["tr"] = 3;

// The gap ramp is always on the row south (+Y) of the deleted gap row, per
// Gap.modify_bricks, and the road runs north (-Y, NorthHeading), so the ramp
// must climb toward -Y, i.e. toward the gap.
$IDR::Brick::RampAngleID["S"] = 1;

//=============================================================================
// Player / vehicle spawning (scripts/gameplay/vehicle_spawn.cs)
//=============================================================================
// Where on the track a (re)spawned player appears, as a fraction of the main
// chain's active placed-node window: 0.0 = the oldest end (about to be
// deleted), 1.0 = the newest end. With TrailBehind 200 and GenerateAhead 500
// the leader sits near 0.3.
$IDR::Spawn::TrackFraction = 0.3;
$IDR::Spawn::VehicleDatablock = "JeepVehicle";   // Vehicle_Jeep
$IDR::Spawn::HeightAboveRoad = 1.0;             // world units above the road surface
// Players spawned at the same node are spread across the road, cycling
// through LaneCount lanes this far apart (clamped to the road width).
$IDR::Spawn::LaneSpacing = 7.0;
$IDR::Spawn::LaneCount = 3;
$IDR::Spawn::EdgeMargin = 3.0;                  // keep a lane this far inside the road edge
// If no brick is under the chosen node (a gap, or bricks not spawned yet),
// try this many nodes on each side before giving up.
$IDR::Spawn::SearchNodes = 6;
// Spline parameter step used to measure the road's direction at the spawn
// node (see IDRVehicleSpawn::headingAt). sampleSegment uses 0.001; that is a
// step of only ~0.05 units, which TorqueScript's 6-digit numbers make
// ~1 degree noisy at |coordinates| in the hundreds. 0.01 (~0.5 units) keeps
// the noise near 0.1 degree, with no visible curve bias.
$IDR::Spawn::TangentStep = 0.01;

//=============================================================================
// Debug / test harness (TEMPORARY -- Stage 2 only, see scripts/debug/)
//=============================================================================
$IDR::Debug::LeaderSpeed = 20.0;      // world units/sec the simulated leader advances under /dstart
$IDR::Debug::TickIntervalMS = 100;
