//-----------------------------------------------------------------------------
// Infinite Deathrace config: the brick grid, brick datablocks, prints, colors
// and angle IDs.
//
// $IDR::ClassifyLagArclen and $IDR::MergeHoldPastMerge are placeholders here.
// They depend on the size of the installed Brick_ModTer_BasicPack brick.
// IDRDeriveGridConfig() (scripts/road_generation/bricks/brick_grid.cs) sets
// them. BrickGrid::init() calls it at startup, and main.cs calls it after a
// reload. BrickGrid::init() also sets $IDR::Grid::BrickSize and
// $IDR::Grid::BaseZ, which it reads from the datablock of that brick.
//
// main.cs loads this file.
//-----------------------------------------------------------------------------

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
