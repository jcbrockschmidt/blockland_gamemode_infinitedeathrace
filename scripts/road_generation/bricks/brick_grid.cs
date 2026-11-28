//-----------------------------------------------------------------------------
// BrickGrid -- stage 3: rasterizes the road's fine samples onto a fixed grid
// of brick-sized cells, classifies each cell's shape once it's safe to do
// so, and lets an obstacle manipulate its own footprint before anything is
// ever spawned. Direct port of prototype/brick_layer.py's BrickLayer.
//
// A cell's shape is decided once, lagged behind placement by
// $IDR::ClassifyLagArclen of travel, and never revisited -- see
// prototype/brick_layer.py's module docstring for the two approaches that
// were tried and failed (classify-on-placement flickered near the leading
// edge; delaying placement alone just relocated the same problem) before
// landing on separating "placed" from "classified".
//
// Data model (see the Stage 2 plan's leak-avoidance table):
//   $IDR::Grid::CellObj[gx,gy]   the ONE spatial index -- holds either an
//                                IDRPendingCell (not yet spawned) or a real
//                                spawned fxDTSBrick (see brick_spawner.cs),
//                                interchangeably: both carry the same
//                                .gx/.gy/.shape/.classified/.arclen/
//                                .obstacleHandle fields, so classification,
//                                neighbor-presence checks (isPresent/
//                                shapeOf), and obstacle footprint-complete
//                                checks all work identically regardless of
//                                which one currently occupies a cell.
//   $IDR::Grid::Pending          SimSet of cells not yet spawned -- the only
//                                collection that actually OWNS
//                                IDRPendingCell objects.
//   $IDR::Grid::Ready            SimSet of obstacle instances whose full
//                                footprint has been tagged (edgesSeenCount
//                                >= sections) and is awaiting resolution.
//   $IDR::Grid::SampleQueue      small FIFO of not-yet-placed samples,
//                                buffered by queueSample() (called from
//                                IDRPipeline::onNewSample, itself called
//                                directly by literal name from chain.cs) and
//                                drained by flushPendingSamples() once per
//                                IDRPipeline::tick() -- this replaces the
//                                prototype's per-branch "safe to place yet"
//                                filtering, which relied on batching all of
//                                a tick's samples together before checking.
//
// An obstacle instance's memberCells (see obstacle_base.cs) holds tiny
// {gx;gy;} coordinate markers, NOT direct references to cell objects -- so
// a cell transitioning from pending to spawned (or being removed entirely)
// never leaves a stale reference behind; every lookup re-resolves through
// $IDR::Grid::CellObj fresh. BrickGrid::forgetCell() is the one centralized
// place that purges an obstacle's marker when its cell goes away, called
// from every deletion path (obstacle-driven removeCell, prune, and brick_
// spawner.cs's pruneStaleBricks).
//-----------------------------------------------------------------------------

function BrickGrid::init()
{
	if ($IDR::Grid::BrickSize <= 0.0)
	{
		// NOT brickSizeX directly: confirmed via an isolated live test
		// (2026-09-16) that brickSizeX=8 for brick8Cube1Data, but the
		// REAL world-space footprint measured via getWorldBox() on an
		// actually-planted instance is only 4x4 -- brickSizeX/Y/Z are
		// evidently in some internal half-world-unit convention, not raw
		// world units. Rather than hardcode an unverified general
		// conversion factor (e.g. *0.5, which might not hold for every
		// brick/version), measure it directly: plant one throwaway
		// instance, read its true width off getWorldBox(), delete it.
		%squareId = nameToID($IDR::Brick::SquareDatablock);
		%testBrick = new fxDTSBrick()
		{
			client = $IDR::Grid::ClientID;
			dataBlock = $IDR::Brick::SquareDatablock;
			// Far from any real play area but at $IDR::Grid::BaseZ, the one
			// height confirmed (2026-09-16) to actually rest on the ground
			// without a "float"/"stuck" plant() error -- planting far below
			// the world instead would just fail with "float" since there's
			// nothing to rest on down there either.
			position = "50000 50000" SPC $IDR::Grid::BaseZ;
			rotation = "0 0 0 0";
			angleID = 0;
			colorID = 0;
			scale = "1 1 1";
			isPlanted = 1;
			stackBL_ID = $IDR::Grid::ClientID;
		};
		%err = %testBrick.plant();
		if (%err)
		{
			error("BrickGrid::init(): measurement brick failed to plant (error" SPC %err @ ") -- falling back to raw brickSizeX =" SPC %squareId.brickSizeX SPC "(known wrong scale, expect visible gaps).");
			$IDR::Grid::BrickSize = %squareId.brickSizeX;
		}
		else
		{
			%box = %testBrick.getWorldBox();
			$IDR::Grid::BrickSize = getWord(%box, 3) - getWord(%box, 0);  // maxX - minX
			%testBrick.delete();
		}
	}
	echo("Infinite Deathrace: BrickGrid::init() resolved BrickSize =" SPC $IDR::Grid::BrickSize SPC "(measured via getWorldBox())");
	$IDR::ClassifyLagArclen = $IDR::ChunkLengthMax + $IDR::Grid::BrickSize;
	$IDR::MergeHoldPastMerge = $IDR::ClassifyLagArclen;

	// The one merge hold -- see BrickGrid::openMergeHold/mergeHoldFrom.
	$IDR::Grid::MergeHoldBranch = "";
	$IDR::Grid::MergeHoldStart = 0.0;
	$IDR::Grid::MergeHoldRetireFront = "";

	$IDR::Grid::Pending = new SimSet();
	$IDR::Grid::Ready = new SimSet();
	$IDR::Grid::SampleQueue = new SimSet();
	$IDR::Grid::MaxPlacedArclen = 0.0;

	IDRBrickSpawner::init();
}

//-----------------------------------------------------------------------------
// Sample intake (see $IDR::Grid::SampleQueue above for why this is buffered
// rather than placed immediately).
//-----------------------------------------------------------------------------

function BrickGrid::queueSample(%branchId, %edgeId, %arclen, %x, %y, %heading, %width, %advancesFrontier, %obstacleHandle)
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
	};
	$IDR::Grid::SampleQueue.add(%s);
}

// Called once per IDRPipeline::tick(), after IDRPathGenerator::update() --
// mirrors the granularity of the prototype's BrickLayer.update(), which
// only ever sees a whole tick's worth of new samples at once, batched the
// same way.
function BrickGrid::flushPendingSamples()
{
	for (%i = $IDR::Grid::SampleQueue.getCount() - 1; %i >= 0; %i--)
	{
		%s = $IDR::Grid::SampleQueue.getObject(%i);

		%chain = IDRPathGenerator::getChain(%s.branchId);
		if (!isObject(%chain))
		{
			// Chain fully gone -- discard rather than leak. Should not
			// normally happen (a branch is only ever deleted once fully
			// drained of control nodes, long after all its samples were
			// flushed -- see path_generator.cs's prune() timing notes).
			$IDR::Grid::SampleQueue.remove(%s);
			%s.delete();
			continue;
		}

		%safeArclen = BrickGrid::safeArclenFor(%s.branchId);
		if (%safeArclen $= "" || %s.arclen > %safeArclen)
			continue;  // not safe to place yet -- retry next flush

		BrickGrid::placeAndTagSample(%s.branchId, %s.edgeId, %s.arclen, %s.x, %s.y, %s.heading, %s.width, %s.advancesFrontier, %s.obstacleHandle);
		// This chain's own placement front -- arclens of different chains
		// don't line up, so each keeps its own (see BrickGrid::openMergeHold).
		if (%s.arclen > %chain.placedFront)
			%chain.placedFront = %s.arclen;
		$IDR::Grid::SampleQueue.remove(%s);
		%s.delete();
	}
}

// How far behind a branch's control-node frontier brick placement stays --
// $IDR::ControlNodePlacementLookback nodes for a live chain (road_gen.py
// never has more than the second-most-recent node's sample data ready
// anyway; this adds extra safety margin on top), or all the way to the
// last node for a retired chain (nothing more is ever coming from it).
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
// Place + tag -- sub-stages 1 and 2. Unaware of shape classification; only
// decides which cells exist and, for a tagged one, which obstacle owns it.
//-----------------------------------------------------------------------------

function BrickGrid::placeAndTagSample(%branchId, %edgeId, %arclen, %x, %y, %heading, %width, %advancesFrontier, %obstacleHandle)
{
	%half = %width / 2.0;
	// March across the road's width in half-brick steps so the footprint's
	// cross-section reliably covers every cell it touches. Hard-capped
	// regardless of BrickSize -- a bad (zero/tiny) BrickSize would otherwise
	// turn this into an unbounded, silent infinite loop (see config.cs's
	// $IDR::Grid::BrickSizeFallback comment for the real incident this
	// guards against).
	%steps = IDRMath::max(1, mCeil(%width / ($IDR::Grid::BrickSize / 2.0)));
	%steps = IDRMath::min(%steps, 256);

	for (%i = 0; %i <= %steps; %i++)
	{
		%offset = -%half + (%i / %steps) * %width;
		%pt = IDRMath::pointAtOffset(%x, %y, %heading, %offset);
		%gx = mFloor(getWord(%pt, 0) / $IDR::Grid::BrickSize);
		%gy = mFloor(getWord(%pt, 1) / $IDR::Grid::BrickSize);

		%cellObj = $IDR::Grid::CellObj[%gx, %gy];
		if (isObject(%cellObj))
		{
			// Already placed (or touched again by a later sample in the
			// same pass, possibly already a spawned brick) -- keep it
			// alive longer.
			%cellObj.arclen = IDRMath::max(%cellObj.arclen, %arclen);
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
			};
			$IDR::Grid::Pending.add(%cellObj);
			$IDR::Grid::CellObj[%gx, %gy] = %cellObj;
		}

		if (%advancesFrontier)
			$IDR::Grid::MaxPlacedArclen = IDRMath::max($IDR::Grid::MaxPlacedArclen, %arclen);

		BrickGrid::tagObstacleCell(%cellObj, %obstacleHandle, %edgeId);
	}
}

function BrickGrid::tagObstacleCell(%cellObj, %obstacleHandle, %edgeId)
{
	if (!%obstacleHandle)
		return;

	// Already spawned -- once a cell is exposed as a real brick it must
	// never be touched again, obstacle or not, so this obstacle simply
	// doesn't get to claim it.
	if (%cellObj.isSpawned)
		return;

	// First tag wins -- a cell already tagged by an earlier obstacle keeps
	// that tag even if a different chain's road happens to cross the same
	// grid cell and try to tag it again.
	if (!%cellObj.obstacleHandle)
	{
		%cellObj.obstacleHandle = %obstacleHandle;
		%marker = new ScriptObject() { class = "IDRCellMarker"; gx = %cellObj.gx; gy = %cellObj.gy; };
		%obstacleHandle.memberCells.add(%marker);
	}

	// Record this edge against the obstacle regardless of whether it
	// actually claimed this specific cell -- an edge whose cells all
	// happened to already belong to something else still counts toward
	// this obstacle's own footprint completeness.
	if (!%obstacleHandle.edgeSeen[%edgeId])
	{
		%obstacleHandle.edgeSeen[%edgeId] = 1;
		%obstacleHandle.edgesSeenCount++;
		if (%obstacleHandle.edgesSeenCount >= %obstacleHandle.sections)
			$IDR::Grid::Ready.add(%obstacleHandle);
	}
}

//-----------------------------------------------------------------------------
// Classify -- sub-stage 3a. Only a clean convex-corner neighbor pattern
// (exactly two adjacent orthogonal neighbors present) becomes a wedge;
// everything else stays a plain square.
//-----------------------------------------------------------------------------

function BrickGrid::runClassifyPass()
{
	// Called after this tick's samples are placed, so a branch that retired
	// this tick has its tail placed before its merge hold can be released.
	%holdFrom = BrickGrid::mergeHoldFrom();

	for (%i = $IDR::Grid::Pending.getCount() - 1; %i >= 0; %i--)
	{
		%cell = $IDR::Grid::Pending.getObject(%i);
		if ($IDR::Grid::MaxPlacedArclen - %cell.arclen < $IDR::ClassifyLagArclen)
			continue;  // not enough lead time yet -- try again next pass
		if (%holdFrom !$= "" && %cell.arclen >= %holdFrom)
			continue;  // held for a merge -- see BrickGrid::mergeHoldFrom

		%cell.shape = BrickGrid::classify(%cell.gx, %cell.gy);
		%cell.classified = 1;

		%obstacle = %cell.obstacleHandle;
		if (%obstacle && %obstacle.modifiesBricks)
			continue;  // held -- not spawned until modifyBricks() has had its say

		BrickGrid::resolveAndSpawn(%cell);
	}
}

//-----------------------------------------------------------------------------
// Merge hold -- port of brick_layer.py's _open_merge_hold/_merge_hold_from.
// While a fork merges back into main, shape decisions near the merge are
// held until the merged road is complete. Deciding early left corner pieces
// stranded in the middle of the merged road, with the other chain filling in
// around them -- and a placed brick is never swapped afterwards.
//
// Only one hold exists at a time: a new fork needs ForkCooldownChunks plus
// ForkMinChunksBeforeRejoin of main road before it can merge, far more than
// the MergeHoldPastMerge a hold outlives its branch's retirement by.
//-----------------------------------------------------------------------------

// Called once per tick, after IDRPathGenerator::update() and before this
// tick's samples are placed, so a new hold starts from what was placed
// *before* the rejoin was decided. The hold starts at the lower of main's
// and the branch's PLACED fronts -- not their control-node fronts: each
// chain places bricks several control nodes behind its front, and the
// branch's unplaced stretch can lie right next to main road already placed.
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
	$IDR::Grid::MergeHoldStart = IDRMath::min(%mainFront, %branchFront);
	$IDR::Grid::MergeHoldRetireFront = "";
}

// The lowest arclen currently held for a merge, or "" for none. No cell at
// or past it gets a shape yet. Two phases:
//   1. While the branch is converging: hold everything from MergeHoldStart.
//      The branch's last segment is only placed once it retires.
//   2. After it retires (its tail is placed by then): hold only main's road
//      from ClassifyLagArclen behind its placed front at that moment, until
//      that front has moved MergeHoldPastMerge further. Main bends sharply
//      through the merge node, so its road just past the node can touch its
//      own approach later than ClassifyLagArclen allows for. Releasing
//      everything else at retirement keeps held road ahead of the leader.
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
	return IDRMath::max($IDR::Grid::MergeHoldStart, $IDR::Grid::MergeHoldRetireFront - $IDR::ClassifyLagArclen);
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
// Manipulate -- sub-stage 3b. Give each obstacle instance whose full
// footprint is now placed *and* classified a chance to alter the grid
// before any of its cells are ever spawned.
//-----------------------------------------------------------------------------

function BrickGrid::runPendingObstacleManipulations()
{
	for (%i = $IDR::Grid::Ready.getCount() - 1; %i >= 0; %i--)
	{
		%obstacle = $IDR::Grid::Ready.getObject(%i);
		$IDR::Grid::Ready.remove(%obstacle);

		if (%obstacle.memberCells.getCount() == 0)
		{
			// Every cell of this obstacle was pruned before we ever got a
			// chance to manipulate it (e.g. a very short-lived one right
			// as the race starts) -- nothing left to do.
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
			$IDR::Grid::Ready.add(%obstacle);  // requeue for the next pass
			continue;
		}

		// Called even for a non-modifying (no-op) obstacle, matching the
		// prototype exactly -- symmetry, and a hook point if a future
		// obstacle type needs it.
		%obstacle.modifyBricks(%obstacle.memberCells);

		// Spawn whatever member cells are still pending -- for a
		// modifies-bricks obstacle these were deliberately withheld until
		// now; for any other obstacle they're typically already spawned
		// (immediately, at classify time) and this loop finds nothing left.
		for (%j = 0; %j < %obstacle.memberCells.getCount(); %j++)
		{
			%m = %obstacle.memberCells.getObject(%j);
			%cellObj = $IDR::Grid::CellObj[%m.gx, %m.gy];
			if (isObject(%cellObj) && !%cellObj.isSpawned)
				BrickGrid::resolveAndSpawn(%cellObj);
		}

		%obstacle.delete();
	}
}

//-----------------------------------------------------------------------------
// Public helpers -- the narrow interface obstacles (obstacle_gap.cs) are
// allowed to call. Never reach into $IDR::Grid::Pending/CellObj directly
// from outside this file.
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

// Delete a cell outright -- safe to call on an absent cell, or one that's
// placed but not yet classified (an obstacle like Gap can flood-fill
// outward into a neighboring, not-yet-classified cell). Also safe to call
// on an already-spawned brick (a Blockland-specific extension the
// prototype's own remove_cell never needed -- see obstacle_gap.cs's
// comment on this).
function BrickGrid::removeCell(%gx, %gy)
{
	%cellObj = $IDR::Grid::CellObj[%gx, %gy];
	if (!isObject(%cellObj))
		return;

	if (%cellObj.isSpawned)
		$IDR::Grid::BrickGroup.remove(%cellObj);
	else
		$IDR::Grid::Pending.remove(%cellObj);

	BrickGrid::forgetCell(%gx, %gy);  // purge any obstacle-marker reference BEFORE the object is gone
	%cellObj.delete();
}

// Turn an already-placed, already-classified cell into a ramp.
function BrickGrid::setRamp(%gx, %gy)
{
	%cellObj = $IDR::Grid::CellObj[%gx, %gy];
	if (isObject(%cellObj))
		%cellObj.shape = "ramp";
}

//-----------------------------------------------------------------------------
// Spawn + prune
//-----------------------------------------------------------------------------

// Spawns the real brick for a resolved pending cell and retires the
// tracking object -- the one place a cell transitions from "pending" to
// "spawned" in $IDR::Grid::CellObj.
function BrickGrid::resolveAndSpawn(%cell)
{
	%colorId = $IDR::Grid::PlainRoadColorID;
	if (%cell.obstacleHandle)
		%colorId = %cell.obstacleHandle.colorID;

	%brick = IDRBrickSpawner::spawnCell(%cell.gx, %cell.gy, %cell.shape, %colorId, %cell.branchId, %cell.arclen, %cell.obstacleHandle);
	$IDR::Grid::Pending.remove(%cell);

	if (!isObject(%brick))
	{
		// plant() failed -- forget this cell entirely rather than leaving
		// a permanently-stuck pending entry.
		BrickGrid::forgetCell(%cell.gx, %cell.gy);
		%cell.delete();
		return;
	}

	// Supersede the pending record with the real brick -- any obstacle
	// marker for this coordinate keeps working unchanged, since markers
	// are coordinate-based and re-resolve through this cache fresh.
	$IDR::Grid::CellObj[%cell.gx, %cell.gy] = %brick;
	%cell.delete();
}

// The single centralized place that stops tracking a cell, called from
// every deletion path (removeCell, prune, IDRBrickSpawner::pruneStaleBricks)
// -- purges any obstacle marker referencing it first, so a lookup through a
// stale marker can never resurrect a dead cell or crash on a missing object.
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

// Prunes pending (not yet spawned) cells whose arclen has fallen more than
// TrailBehind behind the leader. Spawned bricks are pruned independently by
// IDRBrickSpawner::pruneStaleBricks using the same cutoff -- see that file's
// comment for why these are two separate passes.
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
