//-----------------------------------------------------------------------------
// IDRPipeline -- the orchestrator. The ONLY file that knows about all four
// pipeline stages (path, obstacles, bricks, spawner) and the checkpoints,
// and wires them together; every other file only knows the stage(s)
// immediately before it, mirroring prototype/README.md's "each stage only
// depends on the public surface of the stage before it" rule.
//
// path_generator.cs/chain.cs still don't reference obstacle, brick or
// checkpoint files by name -- but chain.cs calls IDRPipeline::onNewEdge/
// onSegmentBegin/onNewSample/onSegmentEnd/onNodeRemoved directly by literal
// name rather than through a dynamically-dispatched hook variable (see
// chain.cs's header comment: live testing proved call() doesn't reliably
// propagate return values for a "Namespace::Function" string, the same class
// of bug found earlier with schedule()). This is a small, deliberate
// coupling trade-off for correctness.
//
// Generation is driven by checkpoints (scripts/progress/checkpoints.cs):
//   - Every generator iteration is one track section. Each segment the path
//     generator samples gets one checkpoint, fitted to the segment's road
//     (IDRSectionVolume), with the section id of the segment's end node.
//   - A checkpoint is armed only when every brick from its samples is
//     resolved (an IDRPendingWork token that brick_grid.cs holds per queued
//     sample and per pending cell).
//   - When a player reaches a live checkpoint, IDRPipeline_onReached runs
//     that many iterations, moves the leader to the section's start, and
//     prunes TrailBehind behind the leader. A pruned control node takes its
//     checkpoint with it (onNodeRemoved).
//-----------------------------------------------------------------------------

IDRCheckpoints::addListener("IDRPipeline");

function IDRPipeline::init()
{
	$IDR::Pipeline::LeaderArclen = 0.0;
	$IDR::Pipeline::SegmentWork = 0;
	$IDR::Pipeline::Carrying = 0;
	$IDR::Pipeline::CarryCount = 0;
	IDRPendingWorkInitGroup();

	BrickGrid::init();        // must exist before IDRPathGenerator::init() below, which starts queuing samples immediately
	IDRPathGenerator::init(); // generates + queues the initial GenerateAhead window (see IDRPathGenerator::seedStart)

	// Turn those initial queued samples into real spawned bricks right now,
	// so the first patch of track exists as soon as this runs (triggered by
	// the first player spawning -- see hooks.cs).
	IDRPipeline::processBricks();
	IDRPipeline::topUp();

	IDRCheckpoints::init();

	echo("Infinite Deathrace: IDRPipeline::init() complete. brickCount=" @ $IDR::Grid::BrickSet.getCount() SPC "spawnOK=" @ $IDR::Debug::SpawnSuccessCount SPC "spawnFail=" @ $IDR::Debug::SpawnFailureCount SPC "iteration=" @ IDRPathGenerator::iteration() SPC "checkpoints=" @ IDRCheckpoints::count());
}

// Deletes every checkpoint, every spawned brick and all in-flight pending/
// obstacle/sample state, deletes the road chain state, then re-runs init()
// for a clean regenerated track. Safe to call any time -- this IS the
// "reset the gamemode" operation (matches real gamemodes like
// Gamemode_Crumbling_Arena, whose MinigameSO::reset unconditionally clears
// and rebuilds every time it fires, no first-time-only guard) -- used by
// both hooks.cs's MinigameSO::reset hook and /dreset.
function IDRPipeline::resetAndRegenerate()
{
	// Checkpoints first: deleting pending cells below releases work tokens,
	// and a token whose checkpoint is gone does nothing.
	IDRCheckpoints::clear();

	if (isObject($IDR::Grid::BrickSet))
		$IDR::Grid::BrickSet.deleteAll();
	if (isObject($IDR::Grid::Pending))
		$IDR::Grid::Pending.deleteAll();
	if (isObject($IDR::Grid::Ready))
		$IDR::Grid::Ready.deleteAll();
	if (isObject($IDR::Grid::SampleQueue))
		$IDR::Grid::SampleQueue.deleteAll();
	if (isObject($IDR::Pipeline::WorkGroup))
		$IDR::Pipeline::WorkGroup.deleteAll();
	// $IDR::Grid::CellObj (the fake-array spatial cache) is intentionally
	// left alone here -- every entry is either already stale (isObject()
	// on a deleted handle safely returns false) or will be naturally
	// overwritten the next time something is placed at that coordinate.

	if (isObject($IDR::Road::Main))
		$IDR::Road::Main.delete();
	if (isObject($IDR::Road::Branches))
	{
		for (%i = $IDR::Road::Branches.getCount() - 1; %i >= 0; %i--)
			$IDR::Road::Branches.getObject(%i).delete();
		$IDR::Road::Branches.delete();
	}

	$IDR::Debug::SpawnSuccessCount = 0;
	$IDR::Debug::SpawnFailureCount = 0;

	IDRPipeline::init();
}

// Arclen of the start of the furthest-reached section (0 before any reach).
// Prune and respawn are measured from here.
function IDRPipeline::leaderArclen()
{
	return $IDR::Pipeline::LeaderArclen + 0;
}

//-----------------------------------------------------------------------------
// Hooks called by chain.cs
//-----------------------------------------------------------------------------

function IDRPipeline::onNewEdge(%chain, %newNode)
{
	IDRObstacleGen::considerEdge(%chain, %newNode);
}

// A segment with no section id is the synthetic prior->start segment at the
// road start: it gets no checkpoint and no work token. Its road (a short
// stub, as wide as the road) still has bricks, so its cross-sections are
// kept and added to the next segment's box (section 1).
function IDRPipeline::onSegmentBegin(%chain, %p1, %p2)
{
	if (%p2.sectionId $= "")
	{
		$IDR::Pipeline::SegmentWork = 0;
		$IDR::Pipeline::Carrying = 1;
		return;
	}

	$IDR::Pipeline::SegmentWork = IDRPendingWork("IDRPipelineArmCheckpoint");
	IDRSectionVolume::begin(%p1.x, %p1.y, %p2.x, %p2.y);
	for (%i = 0; %i < $IDR::Pipeline::CarryCount; %i++)
	{
		%c = $IDR::Pipeline::Carry[%i];
		IDRSectionVolume::addCrossSection(getWord(%c, 0), getWord(%c, 1), getWord(%c, 2), getWord(%c, 3));
		$IDR::Pipeline::Carry[%i] = "";
	}
	$IDR::Pipeline::CarryCount = 0;
	$IDR::Pipeline::Carrying = 0;
}

function IDRPipeline::onNewSample(%branchId, %edgeId, %arclen, %x, %y, %heading, %width, %advancesFrontier, %obstacleHandle)
{
	if ($IDR::Pipeline::Carrying)
	{
		$IDR::Pipeline::Carry[$IDR::Pipeline::CarryCount] = %x SPC %y SPC %heading SPC %width;
		$IDR::Pipeline::CarryCount++;
	}
	else
		IDRSectionVolume::addCrossSection(%x, %y, %heading, %width);
	BrickGrid::queueSample(%branchId, %edgeId, %arclen, %x, %y, %heading, %width, %advancesFrontier, %obstacleHandle, $IDR::Pipeline::SegmentWork);
}

function IDRPipeline::onSegmentEnd(%chain, %p1, %p2)
{
	%work = $IDR::Pipeline::SegmentWork;
	$IDR::Pipeline::SegmentWork = 0;
	if (!isObject(%work))
		return;

	%obb = IDRSectionVolume::finish();
	if (%obb !$= "")
	{
		%roadTop = $IDR::Grid::BaseZ * 2.0;  // BaseZ is the brick's center height
		%cp = IDRCheckpoints::add(%p2.sectionId, %obb, -$IDR::Checkpoint::Below, %roadTop + $IDR::Checkpoint::Height, %p1.arclen);
		%p2.checkpoint = %cp;
		%work.checkpoint = %cp;
	}
	%work.seal();
}

function IDRPipeline::onNodeRemoved(%chain, %node)
{
	if (isObject(%node.checkpoint))
		IDRCheckpoints::remove(%node.checkpoint);
}

//-----------------------------------------------------------------------------
// Callbacks (plain names -- see IDRPendingWork and IDRCheckpoints)
//-----------------------------------------------------------------------------

// Every brick from this section's samples is resolved: arm its checkpoint.
function IDRPipelineArmCheckpoint(%token)
{
	%cp = %token.checkpoint;
	if (!isObject(%cp))
		return;  // pruned (or reset) before its bricks were done
	IDRCheckpoints::arm(%cp);
	echo("Infinite Deathrace: checkpoint armed section=" @ %cp.sectionId SPC "lag=" @ (IDRPathGenerator::iteration() - %cp.sectionId) SPC "W=" @ IDRCheckpoints::watermark());
}

function IDRPipeline_onReached(%sectionId, %advanceBy, %anchor)
{
	IDRPipeline::advance(%advanceBy, %anchor);
}

//-----------------------------------------------------------------------------
// Advancing
//-----------------------------------------------------------------------------

// Place/tag/classify/resolve bricks for whatever samples are ready.
function IDRPipeline::processBricks()
{
	BrickGrid::openMergeHold();
	BrickGrid::flushPendingSamples();
	BrickGrid::runClassifyPass();
	BrickGrid::runPendingObstacleManipulations();
}

// One generator iteration, then a brick pass (the same grain as the old
// per-tick loop).
function IDRPipeline::runIteration()
{
	IDRPathGenerator::advance(1);
	IDRPipeline::processBricks();
}

// Safety against a stall. Arming waits for bricks, and some bricks wait for
// more iterations (a merge hold lasts until the fork has merged and main
// has moved on). If every armed checkpoint ahead of W is used up before
// that, no player can ever reach a live checkpoint again. So while no
// checkpoint can trigger, run one more iteration, at most
// $IDR::Checkpoint::MaxTopUp times. Normally this does nothing. Returns the
// number of extra iterations.
function IDRPipeline::topUp()
{
	%extra = 0;
	while (IDRCheckpoints::liveCount() < $IDR::Checkpoint::MinLive && %extra < $IDR::Checkpoint::MaxTopUp)
	{
		IDRPipeline::runIteration();
		%extra++;
	}
	if (%extra > 0)
		echo("Infinite Deathrace: topUp ran" SPC %extra SPC "extra iteration(s) -- live=" @ IDRCheckpoints::liveCount() SPC "W=" @ IDRCheckpoints::watermark() SPC "iteration=" @ IDRPathGenerator::iteration());
	return %extra;
}

// Run %iterations generator iterations, then the stall top-up, move the
// leader to %leaderArclen (never backwards), then prune everything
// TrailBehind behind the leader.
function IDRPipeline::advance(%iterations, %leaderArclen)
{
	for (%i = 0; %i < %iterations; %i++)
		IDRPipeline::runIteration();
	%extra = IDRPipeline::topUp();

	$IDR::Pipeline::LeaderArclen = getMax($IDR::Pipeline::LeaderArclen, %leaderArclen);
	%leader = $IDR::Pipeline::LeaderArclen;
	%cutoff = %leader - $IDR::TrailBehind;
	IDRPathGenerator::prune(%leader);
	BrickGrid::prune(%cutoff);
	IDRBrickSpawner::pruneStaleBricks(%cutoff);

	// Debug summary -- one line per advance so the whole pipeline's state is
	// visible in console.log.
	echo("Infinite Deathrace: advance n=" @ %iterations SPC "topUp=" @ %extra SPC "iteration=" @ IDRPathGenerator::iteration() SPC "W=" @ IDRCheckpoints::watermark()
		SPC "leaderArclen=" @ %leader SPC "frontArclen=" @ IDRPathGenerator::frontArclen()
		SPC "checkpoints=" @ IDRCheckpoints::count() SPC "work=" @ $IDR::Pipeline::WorkGroup.getCount()
		SPC "sampleQueue=" @ $IDR::Grid::SampleQueue.getCount() SPC "pending=" @ $IDR::Grid::Pending.getCount()
		SPC "ready=" @ $IDR::Grid::Ready.getCount() SPC "bricks=" @ $IDR::Grid::BrickSet.getCount()
		SPC "spawnOK=" @ $IDR::Debug::SpawnSuccessCount SPC "spawnFail=" @ $IDR::Debug::SpawnFailureCount);
}
