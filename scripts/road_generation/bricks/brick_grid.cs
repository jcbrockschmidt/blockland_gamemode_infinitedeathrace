//-----------------------------------------------------------------------------
// BrickGrid: the brick grid part of the road pipeline. It rasterizes the fine road samples onto a fixed grid of
// brick-sized cells. It classifies the shape of each cell when that is safe.
// Then it lets an obstacle change its own footprint before any brick spawns. A
// direct port of BrickLayer in prototype/brick_layer.py.
//
// The code decides the shape of a cell once, $IDR::ClassifyLagArclen of travel
// after placement, and never changes it. Two earlier methods failed:
//   - Classification at placement caused flicker near the leading edge.
//   - A delay of placement alone only moved the same problem.
// The solution separates "placed" from "classified". See the module docstring
// of prototype/brick_layer.py.
//
// Data model:
//   $IDR::Grid::CellObj[gx,gy]   The ONE spatial index. An entry holds an
//                                IDRPendingCell (not yet spawned) or a real
//                                spawned fxDTSBrick (see brick_spawner.cs). The
//                                two are interchangeable, because both have the
//                                same .gx/.gy/.shape/.classified/.arclen/
//                                .obstacleHandle fields. Thus, these checks
//                                work the same way for both types:
//                                classification, neighbor presence
//                                (isPresent/shapeOf), and complete obstacle
//                                footprints.
//   $IDR::Grid::Pending          SimSet of cells that are not yet spawned. It
//                                is the only collection that OWNS
//                                IDRPendingCell objects.
//   $IDR::Grid::Ready            SimSet of obstacle instances whose full
//                                footprint is tagged (edgesSeenCount >=
//                                sections) and that wait for resolution.
//   .work (optional)             A sample, and a pending cell that a sample
//                                CREATED, can carry an IDRPendingWork token
//                                (scripts/util/pending_work.cs). Each one holds
//                                the token while it exists and releases it in
//                                onRemove. Thus, the owner of the token learns
//                                when every brick from its samples is resolved
//                                (spawned, removed, or pruned). This file never
//                                looks inside the token.
//   $IDR::Grid::SampleQueue      Small FIFO of samples that are not yet placed.
//                                queueSample() puts the samples in it.
//                                (IDRPipeline::onNewSample calls queueSample(),
//                                and chain.cs calls onNewSample directly by its
//                                literal name.) flushPendingSamples() empties
//                                it once for each generator iteration. This
//                                replaces the "safe to place yet" filter of the
//                                prototype for each branch. That filter needed
//                                all samples of a tick in one batch before the
//                                check.
//
// The memberCells set of an obstacle instance (see obstacle_base.cs) holds
// small {gx;gy;} coordinate markers, NOT direct references to cell objects.
// Thus, when a cell changes from pending to spawned (or is removed), no stale
// reference stays. Every lookup resolves again through $IDR::Grid::CellObj.
// BrickGrid::forgetCell() is the one central function that removes the obstacle
// marker of a cell that goes away. Every deletion path calls it: removeCell
// (from an obstacle), prune, and pruneStaleBricks in brick_spawner.cs.
//-----------------------------------------------------------------------------

// Sets the config values that depend on the brick size. A config reload sets
// them to 0 (scripts/config/bricks.cs). Thus, scripts/config/main.cs also calls
// this function.
function IDRDeriveGridConfig()
{
	$IDR::ClassifyLagArclen = $IDR::ChunkLengthMax + $IDR::Grid::BrickSize;
	$IDR::MergeHoldPastMerge = $IDR::ClassifyLagArclen;
}

function BrickGrid::init()
{
	// Datablock sizes are not world units. One brickSizeX stud is 0.5 units
	// wide, and one brickSizeZ plate is 0.2 units tall (the base game uses the
	// same factors). The center of a ground brick is half of its height above
	// z=0.
	%squareId = nameToID($IDR::Brick::SquareDatablock);
	$IDR::Grid::BrickSize = %squareId.brickSizeX * 0.5;
	$IDR::Grid::BaseZ = %squareId.brickSizeZ * 0.2 / 2.0;
	// The road surface: the top of a ground brick.
	$IDR::Grid::RoadTopZ = $IDR::Grid::BaseZ * 2.0;
	// A ramp brick sits on the road surface.
	%rampId = nameToID($IDR::Brick::RampDatablock);
	$IDR::Grid::RampZ = $IDR::Grid::RoadTopZ + %rampId.brickSizeZ * 0.2 / 2.0;
	// A bump quarter also sits on the road surface (see obstacle_bumps.cs).
	%bumpId = nameToID($IDR::Brick::BumpDatablock);
	$IDR::Grid::BumpQuarterSize = %bumpId.brickSizeX * 0.5;
	$IDR::Grid::BumpZ = $IDR::Grid::RoadTopZ + %bumpId.brickSizeZ * 0.2 / 2.0;
	// The brick of the Ramp obstacle also sits on the road surface.
	%obstacleRampId = nameToID($IDR::Brick::ObstacleRampDatablock);
	$IDR::Grid::ObstacleRampWidth = %obstacleRampId.brickSizeX * 0.5;
	$IDR::Grid::ObstacleRampZ = $IDR::Grid::RoadTopZ + %obstacleRampId.brickSizeZ * 0.2 / 2.0;
	// All spike bricks have the same width (see obstacle_spikes.cs).
	%spikeId = nameToID(getField($IDR::Brick::SpikeDatablocks, 0));
	$IDR::Grid::SpikeWidth = %spikeId.brickSizeX * 0.5;
	echo("Infinite Death Race: BrickGrid::init() BrickSize =" SPC $IDR::Grid::BrickSize SPC "BaseZ =" SPC $IDR::Grid::BaseZ);
	IDRDeriveGridConfig();

	// The one merge hold (see BrickGrid::openMergeHold/mergeHoldFrom).
	$IDR::Grid::MergeHoldBranch = "";
	$IDR::Grid::MergeHoldStart = 0.0;
	$IDR::Grid::MergeHoldRetireFront = "";

	$IDR::Grid::Pending = new SimSet();
	$IDR::Grid::Ready = new SimSet();
	$IDR::Grid::SampleQueue = new SimSet();
	$IDR::Grid::MaxPlacedArclen = 0.0;

	IDRBrickSpawner::init();
}

// Deletes every spawned road brick, every pending cell, obstacle instance and
// queued sample, and the sets that hold them. init() makes new, empty sets. The
// deletions release the work tokens of the cells and samples.
//
// This intentionally does not clear $IDR::Grid::CellObj (the spatial cache in a
// fake array). Each entry is already stale (isObject() on a deleted handle
// safely returns false), or the next placement at that coordinate overwrites
// it.
function BrickGrid::clear()
{
	IDRBrickSpawner::shutdown();
	// These sets do not own their objects: delete the objects, then the set.
	if (isObject($IDR::Grid::Pending))
	{
		$IDR::Grid::Pending.deleteAll();
		$IDR::Grid::Pending.delete();
	}
	if (isObject($IDR::Grid::Ready))
	{
		$IDR::Grid::Ready.deleteAll();
		$IDR::Grid::Ready.delete();
	}
	if (isObject($IDR::Grid::SampleQueue))
	{
		$IDR::Grid::SampleQueue.deleteAll();
		$IDR::Grid::SampleQueue.delete();
	}
}

//-----------------------------------------------------------------------------
// Sample intake (see $IDR::Grid::SampleQueue above for why the code puts
// samples in a buffer and does not place them immediately).
//-----------------------------------------------------------------------------

function BrickGrid::queueSample(%branchId, %edgeId, %arclen, %x, %y, %heading, %width, %advancesFrontier, %obstacleHandle, %work)
{
	%s = new ScriptObject()
	{
		class = "IDRPendingSample";
		branchId = %branchId;
		edgeId = %edgeId;
		arclen = %arclen;
		x = %x;
		y = %y;
		heading = %heading;
		width = %width;
		advancesFrontier = %advancesFrontier;
		obstacleHandle = %obstacleHandle;
		work = %work;
	};
	if (isObject(%work))
		%work.hold();
	$IDR::Grid::SampleQueue.add(%s);
}

// The code deletes a queued sample after it places or discards the sample. In
// both cases, the work of this sample is done (the cells that it created hold
// the token on their own).
function IDRPendingSample::onRemove(%this)
{
	if (isObject(%this.work))
		%this.work.release();
}

// The code deletes a pending cell on every path: spawn (the real brick replaces
// it), plant failure, removeCell, prune, and reset.
function IDRPendingCell::onRemove(%this)
{
	if (isObject(%this.work))
		%this.work.release();
}

// IDRPipeline::processBricks calls this once for each generator iteration,
// after IDRPathGenerator::tick(). It has the same granularity as
// BrickLayer.update() in the prototype, which always receives all new samples
// of a tick in one batch.
function BrickGrid::flushPendingSamples()
{
	for (%i = $IDR::Grid::SampleQueue.getCount() - 1; %i >= 0; %i--)
	{
		%s = $IDR::Grid::SampleQueue.getObject(%i);

		%chain = IDRPathGenerator::getChain(%s.branchId);
		if (!isObject(%chain))
		{
			// The chain no longer exists: discard the sample, so that it does
			// not leak.
			// This is not expected in normal operation. The code deletes a
			// branch only after it has no more control nodes. That is long
			// after the flush of all of its samples (see the timing notes for
			// prune() in path_generator.cs).
			$IDR::Grid::SampleQueue.remove(%s);
			%s.delete();
			continue;
		}

		%safeArclen = BrickGrid::safeArclenFor(%s.branchId);
		if (%safeArclen $= "" || %s.arclen > %safeArclen)
			continue;  // not yet safe to place: try again at the next flush

		BrickGrid::placeAndTagSample(%s.branchId, %s.edgeId, %s.arclen, %s.x, %s.y, %s.heading, %s.width, %s.advancesFrontier, %s.obstacleHandle, %s.work);
		// The placement front of this chain. The arclens of different chains do
		// not align, so each chain keeps its own front (see
		// BrickGrid::openMergeHold).
		if (%s.arclen > %chain.placedFront)
			%chain.placedFront = %s.arclen;
		$IDR::Grid::SampleQueue.remove(%s);
		%s.delete();
	}
}

// Returns the arclen up to which the code can place bricks on a branch. For a
// live chain, placement stays $IDR::ControlNodePlacementLookback nodes behind
// the control node frontier. (road_gen.py never has sample data ready past the
// second-newest node. This lookback adds more safety margin.) For a retired
// chain, placement goes to the last node, because nothing more comes from it.
function BrickGrid::safeArclenFor(%branchId)
{
	%chain = IDRPathGenerator::getChain(%branchId);
	if (!isObject(%chain))
		return "";

	%count = %chain.placedCount();

	if (IDRPathGenerator::isBranchRetired(%branchId))
	{
		if (%count < 1)
			return "";
		return %chain.placedAt(%count - 1).arclen;
	}

	if (%count < $IDR::ControlNodePlacementLookback)
		return "";
	return %chain.placedAt(%count - $IDR::ControlNodePlacementLookback).arclen;
}

//-----------------------------------------------------------------------------
// Steps 1 and 2, place and tag. This part knows nothing about shape
// classification. It only decides which cells exist and, for a tagged cell,
// which obstacle owns it.
//-----------------------------------------------------------------------------

function BrickGrid::placeAndTagSample(%branchId, %edgeId, %arclen, %x, %y, %heading, %width, %advancesFrontier, %obstacleHandle, %work)
{
	// An obstacle can put an object on the centerline of its road (Ramp).
	if (isObject(%obstacleHandle))
		%obstacleHandle.addCenterSample(%arclen, %x, %y, %heading);

	%half = %width / 2.0;
	// Step across the road width in half-brick steps, so that the cross-section
	// reliably includes every cell that it touches. A hard limit applies for
	// every BrickSize. Without it, a bad (zero or very small) BrickSize would
	// make an endless, silent loop.
	%steps = getMax(1, mCeil(%width / ($IDR::Grid::BrickSize / 2.0)));
	%steps = getMin(%steps, 256);

	for (%i = 0; %i <= %steps; %i++)
	{
		%offset = -%half + (%i / %steps) * %width;
		%pt = IDRMath::pointAtOffset(%x, %y, %heading, %offset);
		%gx = mFloor(getWord(%pt, 0) / $IDR::Grid::BrickSize);
		%gy = mFloor(getWord(%pt, 1) / $IDR::Grid::BrickSize);

		%cellObj = $IDR::Grid::CellObj[%gx, %gy];
		if (isObject(%cellObj))
		{
			// The cell is already placed, or a later sample in the same pass
			// touched it again (it can already be a spawned brick). Keep it for
			// a longer time.
			%cellObj.arclen = getMax(%cellObj.arclen, %arclen);
		}
		else
		{
			%cellObj = new ScriptObject()
			{
				class = "IDRPendingCell";
				gx = %gx;
				gy = %gy;
				arclen = %arclen;
				classified = 0;
				shape = "";
				obstacleHandle = 0;
				branchId = %branchId;
				work = %work;
			};
			if (isObject(%work))
				%work.hold();
			$IDR::Grid::Pending.add(%cellObj);
			$IDR::Grid::CellObj[%gx, %gy] = %cellObj;
		}

		if (%advancesFrontier)
			$IDR::Grid::MaxPlacedArclen = getMax($IDR::Grid::MaxPlacedArclen, %arclen);

		BrickGrid::tagObstacleCell(%cellObj, %obstacleHandle, %edgeId);
	}
}

function BrickGrid::tagObstacleCell(%cellObj, %obstacleHandle, %edgeId)
{
	if (!%obstacleHandle)
		return;

	// The cell is already spawned. After a cell is visible as a real brick,
	// nothing can change it, obstacle or not. Thus, this obstacle cannot claim
	// it.
	if (%cellObj.isSpawned)
		return;

	// The first tag wins. A cell that an earlier obstacle tagged keeps that
	// tag. This is true even if the road of a different chain crosses the same
	// grid cell and tries to tag it again.
	if (!%cellObj.obstacleHandle)
	{
		%cellObj.obstacleHandle = %obstacleHandle;
		%marker = new ScriptObject() { class = "IDRCellMarker"; gx = %cellObj.gx; gy = %cellObj.gy; };
		%obstacleHandle.memberCells.add(%marker);
	}

	// Record this edge for the obstacle, even if the obstacle did not claim
	// this cell. An edge whose cells all belonged to something else still
	// counts toward the complete footprint of this obstacle.
	if (!%obstacleHandle.edgeSeen[%edgeId])
	{
		%obstacleHandle.edgeSeen[%edgeId] = 1;
		%obstacleHandle.edgesSeenCount++;
		if (%obstacleHandle.edgesSeenCount >= %obstacleHandle.sections)
			$IDR::Grid::Ready.add(%obstacleHandle);
	}
}

//-----------------------------------------------------------------------------
// Step 3a, classify. Only a clean convex corner pattern (exactly two
// adjacent orthogonal neighbors are present) becomes a wedge. All other cells
// stay plain squares.
//-----------------------------------------------------------------------------

function BrickGrid::runClassifyPass()
{
	// This runs after the code places the samples of this tick. Thus, the tail
	// of a branch that retired in this tick is placed before its merge hold can
	// end.
	%holdFrom = BrickGrid::mergeHoldFrom();

	for (%i = $IDR::Grid::Pending.getCount() - 1; %i >= 0; %i--)
	{
		%cell = $IDR::Grid::Pending.getObject(%i);
		if ($IDR::Grid::MaxPlacedArclen - %cell.arclen < $IDR::ClassifyLagArclen)
			continue;  // not enough lead yet: try again at the next pass
		if (%holdFrom !$= "" && %cell.arclen >= %holdFrom)
			continue;  // held for a merge, see BrickGrid::mergeHoldFrom

		%cell.shape = BrickGrid::classify(%cell.gx, %cell.gy);
		%cell.classified = 1;

		%obstacle = %cell.obstacleHandle;
		if (%obstacle && %obstacle.modifiesBricks)
			continue;  // held: the code does not spawn it until modifyBricks() runs

		BrickGrid::resolveAndSpawn(%cell);
	}
}

//-----------------------------------------------------------------------------
// Merge hold: a port of _open_merge_hold and _merge_hold_from in
// brick_layer.py. While a fork merges into main, the code delays shape
// decisions near the merge until the merged road is complete. Early decisions
// left corner pieces in the middle of the merged road, and the other chain then
// filled the cells around them. The code never replaces a placed brick later.
//
// Only one hold exists at a time. A new fork needs ForkCooldownChunks plus
// ForkMinChunksBeforeRejoin of main road before it can merge. This is much more
// than MergeHoldPastMerge, which is how long a hold continues after its branch
// retires.
//-----------------------------------------------------------------------------

// Call this once for each iteration, after IDRPathGenerator::tick() and before
// the code places the samples of this tick. Thus, a new hold starts from what
// was placed *before* the rejoin decision. The hold starts at the lower of the
// PLACED fronts of main and the branch, not at their control node fronts. Each
// chain places bricks several control nodes behind its front. Thus, the
// unplaced part of the branch can be directly beside placed main road.
function BrickGrid::openMergeHold()
{
	%branchId = IDRPathGenerator::mergingBranchId();
	if (%branchId $= "" || %branchId $= $IDR::Grid::MergeHoldBranch)
		return;

	%mainFront = $IDR::Road::Main.placedFront + 0;
	%branch = IDRPathGenerator::getChain(%branchId);
	%branchFront = %mainFront;
	if (isObject(%branch) && %branch.placedFront !$= "")
		%branchFront = %branch.placedFront;

	$IDR::Grid::MergeHoldBranch = %branchId;
	$IDR::Grid::MergeHoldStart = getMin(%mainFront, %branchFront);
	$IDR::Grid::MergeHoldRetireFront = "";
}

// Returns the lowest arclen that a merge holds now, or "" if there is no hold.
// No cell at or past that arclen gets a shape yet. A hold has two phases:
//   1. While the branch converges: hold everything from MergeHoldStart. The
//      code places the last segment of the branch only after the branch
//      retires.
//   2. After the branch retires (its tail is placed by then): hold only part
//      of the main road. That part starts ClassifyLagArclen behind the placed
//      front of main at that moment. Continue until that front moves
//      MergeHoldPastMerge farther. Main bends sharply through the merge node.
//      Thus, its road just past the node can touch its own approach later than
//      ClassifyLagArclen allows for. Because the code releases all other road
//      at retirement, held road stays ahead of the leader.
function BrickGrid::mergeHoldFrom()
{
	if ($IDR::Grid::MergeHoldBranch $= "")
		return "";
	if (IDRPathGenerator::mergingBranchId() $= $IDR::Grid::MergeHoldBranch)
		return $IDR::Grid::MergeHoldStart;

	%mainFront = $IDR::Road::Main.placedFront + 0;
	if ($IDR::Grid::MergeHoldRetireFront $= "")
		$IDR::Grid::MergeHoldRetireFront = %mainFront;
	if (%mainFront >= $IDR::Grid::MergeHoldRetireFront + $IDR::MergeHoldPastMerge)
	{
		$IDR::Grid::MergeHoldBranch = "";
		return "";
	}
	return getMax($IDR::Grid::MergeHoldStart, $IDR::Grid::MergeHoldRetireFront - $IDR::ClassifyLagArclen);
}

function BrickGrid::classify(%gx, %gy)
{
	%n = BrickGrid::isPresent(%gx, %gy - 1);
	%s = BrickGrid::isPresent(%gx, %gy + 1);
	%e = BrickGrid::isPresent(%gx + 1, %gy);
	%w = BrickGrid::isPresent(%gx - 1, %gy);

	%count = 0;
	if (%n) %count++;
	if (%s) %count++;
	if (%e) %count++;
	if (%w) %count++;

	if (%count == 2)
	{
		// The cut corner is always diagonally opposite the filled pair.
		if (%n && %e) return "corner_cut_bl";
		if (%e && %s) return "corner_cut_tl";
		if (%s && %w) return "corner_cut_tr";
		if (%w && %n) return "corner_cut_br";
	}
	return "square";
}

//-----------------------------------------------------------------------------
// Step 3b, manipulate. When the full footprint of an obstacle instance is
// placed *and* classified, let the instance change the grid before any of its
// cells spawn.
//-----------------------------------------------------------------------------

function BrickGrid::runPendingObstacleManipulations()
{
	for (%i = $IDR::Grid::Ready.getCount() - 1; %i >= 0; %i--)
	{
		%obstacle = $IDR::Grid::Ready.getObject(%i);
		$IDR::Grid::Ready.remove(%obstacle);

		if (%obstacle.memberCells.getCount() == 0)
		{
			// A prune removed every cell of this obstacle before the code
			// could manipulate it. An example is a very short-lived obstacle
			// at the start of the race. Nothing remains to do.
			%obstacle.delete();
			continue;
		}

		%allClassified = true;
		for (%j = 0; %j < %obstacle.memberCells.getCount(); %j++)
		{
			%m = %obstacle.memberCells.getObject(%j);
			%cellObj = $IDR::Grid::CellObj[%m.gx, %m.gy];
			if (!isObject(%cellObj) || !%cellObj.classified)
			{
				%allClassified = false;
				break;
			}
		}
		if (!%allClassified)
		{
			$IDR::Grid::Ready.add(%obstacle);  // add it to the queue again for the next pass
			continue;
		}

		// The code calls this also for an obstacle that changes nothing,
		// exactly as the prototype does. This keeps symmetry and gives a hook
		// point if a future obstacle type needs it.
		%obstacle.modifyBricks(%obstacle.memberCells);

		// Spawn all member cells that are still pending. For an obstacle that
		// modifies bricks, the code intentionally held them until now. For
		// other obstacles, the cells usually spawned immediately at
		// classification, so this loop finds none.
		for (%j = 0; %j < %obstacle.memberCells.getCount(); %j++)
		{
			%m = %obstacle.memberCells.getObject(%j);
			%cellObj = $IDR::Grid::CellObj[%m.gx, %m.gy];
			if (isObject(%cellObj) && !%cellObj.isSpawned)
				BrickGrid::resolveAndSpawn(%cellObj);
		}
		%obstacle.afterSpawn(%obstacle.memberCells);

		%obstacle.delete();
	}
}

//-----------------------------------------------------------------------------
// Public helpers: the narrow interface that obstacles (obstacle_gap.cs) can
// call. Code outside this file must never access $IDR::Grid::Pending or CellObj
// directly.
//-----------------------------------------------------------------------------

function BrickGrid::isPresent(%gx, %gy)
{
	return isObject($IDR::Grid::CellObj[%gx, %gy]);
}

function BrickGrid::shapeOf(%gx, %gy)
{
	%cellObj = $IDR::Grid::CellObj[%gx, %gy];
	if (!isObject(%cellObj))
		return "";
	return %cellObj.shape;
}

// Returns the spawned road brick of a cell, or 0 if the cell is absent or not
// yet spawned.
function BrickGrid::spawnedBrickAt(%gx, %gy)
{
	%cellObj = $IDR::Grid::CellObj[%gx, %gy];
	if (!isObject(%cellObj) || !%cellObj.isSpawned)
		return 0;
	return %cellObj;
}

// Deletes a cell fully. It is safe to call this for an absent cell, or for a
// cell that is placed but not yet classified. (An obstacle such as Gap can
// flood fill into such a neighbor cell.) It is also safe to call this for a
// spawned brick. This is an extension for Blockland, which remove_cell in the
// prototype never needed (see the comment in obstacle_gap.cs).
function BrickGrid::removeCell(%gx, %gy)
{
	%cellObj = $IDR::Grid::CellObj[%gx, %gy];
	if (!isObject(%cellObj))
		return;

	%isSpawned = %cellObj.isSpawned;
	BrickGrid::forgetCell(%gx, %gy);  // remove each obstacle marker reference BEFORE the object is deleted

	if (%isSpawned)
		IDRBrickSpawner::deleteRoadBrick(%cellObj);
	else
	{
		$IDR::Grid::Pending.remove(%cellObj);
		%cellObj.delete();
	}
}

// Returns the obstacle that owns a cell, or 0 if the cell is absent or has no
// obstacle.
function BrickGrid::ownerOf(%gx, %gy)
{
	%cellObj = $IDR::Grid::CellObj[%gx, %gy];
	if (!isObject(%cellObj) || !%cellObj.obstacleHandle)
		return 0;
	return %cellObj.obstacleHandle;
}

// Changes a cell that is already placed and classified into a ramp.
function BrickGrid::setRamp(%gx, %gy)
{
	BrickGrid::setShape(%gx, %gy, "ramp");
}

// Changes the shape of a cell that is placed and classified but not yet spawned
// ("square", "ramp" or "corner_cut_<tl|tr|br|bl>", see
// IDRBrickSpawner::spawnCell). A spawned brick never changes.
function BrickGrid::setShape(%gx, %gy, %shape)
{
	%cellObj = $IDR::Grid::CellObj[%gx, %gy];
	if (isObject(%cellObj) && !%cellObj.isSpawned)
		%cellObj.shape = %shape;
}

//-----------------------------------------------------------------------------
// Spawn + prune
//-----------------------------------------------------------------------------

// Spawns the real brick for a resolved pending cell and retires the tracking
// object. This is the one place where a cell in $IDR::Grid::CellObj changes
// from "pending" to "spawned".
function BrickGrid::resolveAndSpawn(%cell)
{
	%colorId = $IDR::Grid::PlainRoadColorID;
	if (%cell.obstacleHandle)
		%colorId = %cell.obstacleHandle.colorID;

	%brick = IDRBrickSpawner::spawnCell(%cell.gx, %cell.gy, %cell.shape, %colorId, %cell.branchId, %cell.arclen, %cell.obstacleHandle);
	$IDR::Grid::Pending.remove(%cell);

	if (!isObject(%brick))
	{
		// plant() failed. Remove this cell fully, so that no pending entry
		// stays stuck permanently.
		BrickGrid::forgetCell(%cell.gx, %cell.gy);
		%cell.delete();
		return;
	}

	// Replace the pending record with the real brick. Each obstacle marker for
	// this coordinate continues to work, because markers use coordinates and
	// resolve again through this cache.
	$IDR::Grid::CellObj[%cell.gx, %cell.gy] = %brick;
	%cell.delete();
}

// The one central function that stops the tracking of a cell. Every deletion
// path calls it (removeCell, prune, IDRBrickSpawner::pruneStaleBricks). It
// first removes each obstacle marker that references the cell. Thus, a lookup
// through a stale marker can never restore a dead cell or crash on a missing
// object.
function BrickGrid::forgetCell(%gx, %gy)
{
	%cellObj = $IDR::Grid::CellObj[%gx, %gy];
	if (isObject(%cellObj) && %cellObj.obstacleHandle)
	{
		%obstacle = %cellObj.obstacleHandle;
		if (isObject(%obstacle.memberCells))
		{
			for (%i = 0; %i < %obstacle.memberCells.getCount(); %i++)
			{
				%m = %obstacle.memberCells.getObject(%i);
				if (%m.gx == %gx && %m.gy == %gy)
				{
					%obstacle.memberCells.remove(%m);
					%m.delete();
					break;
				}
			}
		}
	}
	$IDR::Grid::CellObj[%gx, %gy] = "";
}

// Prunes pending (not yet spawned) cells whose arclen is less than %cutoff (the
// end of the trail behind the leader). IDRBrickSpawner::pruneStaleBricks prunes
// spawned bricks independently, with the same cutoff (see the comment there).
function BrickGrid::prune(%cutoff)
{
	for (%i = $IDR::Grid::Pending.getCount() - 1; %i >= 0; %i--)
	{
		%cell = $IDR::Grid::Pending.getObject(%i);
		if (%cell.arclen >= %cutoff)
			continue;
		$IDR::Grid::Pending.remove(%cell);
		BrickGrid::forgetCell(%cell.gx, %cell.gy);
		%cell.delete();
	}
}
