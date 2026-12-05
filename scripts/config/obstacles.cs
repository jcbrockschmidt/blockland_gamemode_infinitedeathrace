//-----------------------------------------------------------------------------
// Infinite Death Race config: obstacle types, chances and placement rules. The
// bricks of the obstacles are in bricks.cs.
//
// main.cs loads this file.
//-----------------------------------------------------------------------------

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
// StopsAtFork = 1: a run of this type never continues onto a split road (a new
// obstacle never starts there). Use it only with PerSection = 1. One instance
// for the full run would wait for the sections that the run no longer gets.
$IDR::Obstacle::StopsAtFork["Holes"] = 1;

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
