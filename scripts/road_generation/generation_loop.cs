//-----------------------------------------------------------------------------
// IDRPipeline: the orchestrator. This is the ONLY file that knows all four
// pipeline stages (path, obstacles, bricks, spawner) and the checkpoints, and
// it connects them. Every other file knows only the stage or stages immediately
// before it. This mirrors the rule in prototype/README.md: "each stage depends
// only on the public interface of the stage before it."
//
// path_generator.cs and chain.cs still do not reference the obstacle, brick, or
// checkpoint files by name. But chain.cs calls these functions directly by
// their literal names, not through a hook variable with dynamic dispatch:
//   - IDRPipeline::onNewEdge
//   - IDRPipeline::onSegmentBegin
//   - IDRPipeline::onNewSample
//   - IDRPipeline::onSegmentEnd
//   - IDRPipeline::onNodeRemoved
// Live tests proved that call() does not reliably return values for a
// "Namespace::Function" string. This is the same class of bug that appeared
// earlier with schedule() (see the header comment in chain.cs). This small
// coupling is an intentional trade-off for correct behavior.
//
// Checkpoints drive generation (scripts/progress/checkpoints.cs):
//   - Every generator iteration is one track section. Each segment that the
//     path generator samples gets one checkpoint, fitted to the road of the
//     segment (IDRSectionVolume). The checkpoint gets the section id of the end
//     node of the segment.
//   - A checkpoint becomes armed only when every brick from its samples is
//     resolved. An IDRPendingWork token tracks this. brick_grid.cs holds the
//     token for each queued sample and each pending cell.
//   - When a player reaches a live checkpoint, IDRPipeline_onReached runs the
//     related number of iterations. It moves the leader to the start of the
//     section. It prunes road more than TrailBehind behind the leader. A
//     pruned control node also removes its checkpoint (onNodeRemoved).
//-----------------------------------------------------------------------------

IDRCheckpoints::addListener("IDRPipeline");

function IDRPipeline::init()
{
	$IDR::Pipeline::LeaderArclen = 0.0;
	$IDR::Pipeline::SegmentWork = 0;
	$IDR::Pipeline::Carrying = 0;
	$IDR::Pipeline::CarryCount = 0;
	IDRPendingWorkInitGroup();

	BrickGrid::init();        // must exist before IDRPathGenerator::init() below, which queues samples immediately
	IDRPathGenerator::init(); // makes and queues the initial GenerateAhead window (see IDRPathGenerator::seedStart)

	// Change those initial queued samples into real spawned bricks now. Thus,
	// the first part of the track exists as soon as this function runs. The
	// first player spawn starts it (see hooks.cs).
	IDRPipeline::processBricks();
	IDRPipeline::topUp();

	IDRCheckpoints::init();

	echo("Infinite Deathrace: IDRPipeline::init() complete. brickCount=" @ $IDR::Grid::BrickSet.getCount() SPC "spawnOK=" @ $IDR::Debug::SpawnSuccessCount SPC "spawnFail=" @ $IDR::Debug::SpawnFailureCount SPC "iteration=" @ IDRPathGenerator::iteration() SPC "checkpoints=" @ IDRCheckpoints::count());
}

// Deletes every checkpoint, every spawned brick, all data of pending cells,
// obstacles, and samples, and the road chain data. Then it runs init() again to
// make a new, clean track. It is safe to call at any time. This IS the "reset
// the gamemode" operation. It matches real gamemodes such as
// Gamemode_Crumbling_Arena, whose MinigameSO::reset clears and builds again
// every time, with no first-time guard. The MinigameSO::reset hook in hooks.cs
// and /dreset both use it.
function IDRPipeline::resetAndRegenerate()
{
	// Clear the checkpoints first. The deletion of pending cells below releases
	// work tokens, and a token whose checkpoint no longer exists does nothing.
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
	// This code intentionally does not clear $IDR::Grid::CellObj (the spatial
	// cache in a fake array). Each entry is already stale (isObject() on a
	// deleted handle safely returns false), or the next placement at that
	// coordinate will overwrite it.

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

// Returns the arclen of the start of the furthest-reached section (0 before a
// player reaches one). Prune and respawn distances start from this point.
function IDRPipeline::leaderArclen()
{
	return $IDR::Pipeline::LeaderArclen + 0;
}

//-----------------------------------------------------------------------------
// Hooks that chain.cs calls
//-----------------------------------------------------------------------------

function IDRPipeline::onNewEdge(%chain, %newNode)
{
	IDRObstacleGen::considerEdge(%chain, %newNode);
}

// A segment with no section id is the synthetic segment from the prior node to
// the start node at the beginning of the road. It gets no checkpoint and no
// work token. Its road (a short stub, as wide as the road) still has bricks.
// Thus, the code keeps its cross-sections and adds them to the box of the next
// segment (section 1).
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
		%roadTop = $IDR::Grid::BaseZ * 2.0;  // BaseZ is the height of the brick center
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
// Callbacks (plain names, see IDRPendingWork and IDRCheckpoints)
//-----------------------------------------------------------------------------

// Every brick from the samples of this section is resolved: arm its checkpoint.
function IDRPipelineArmCheckpoint(%token)
{
	%cp = %token.checkpoint;
	if (!isObject(%cp))
		return;  // a prune or a reset removed it before its bricks were done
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

// Places, tags, classifies, and resolves bricks for all samples that are ready.
function IDRPipeline::processBricks()
{
	BrickGrid::openMergeHold();
	BrickGrid::flushPendingSamples();
	BrickGrid::runClassifyPass();
	BrickGrid::runPendingObstacleManipulations();
}

// Runs one generator iteration, then one brick pass (the same step size as the
// old loop that ran on each tick).
function IDRPipeline::runIteration()
{
	IDRPathGenerator::advance(1);
	IDRPipeline::processBricks();
}

// Prevents a stall. A checkpoint is not armed until its bricks are done. Some
// bricks wait for more iterations: a merge hold continues until the fork
// merges and main advances farther. If players use all armed checkpoints ahead
// of W before that, no player can ever reach a live checkpoint again. Thus,
// while no checkpoint can trigger, run one more iteration,
// $IDR::Checkpoint::MaxTopUp times at most. Usually, this does nothing.
// Returns the number of extra iterations.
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

// Runs %iterations generator iterations, then the stall top-up. Then it moves
// the leader to %leaderArclen (never backward) and prunes everything more than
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

	// Debug summary: one line for each advance, so that console.log shows the
	// state of the whole pipeline.
	echo("Infinite Deathrace: advance n=" @ %iterations SPC "topUp=" @ %extra SPC "iteration=" @ IDRPathGenerator::iteration() SPC "W=" @ IDRCheckpoints::watermark()
		SPC "leaderArclen=" @ %leader SPC "frontArclen=" @ IDRPathGenerator::frontArclen()
		SPC "checkpoints=" @ IDRCheckpoints::count() SPC "work=" @ $IDR::Pipeline::WorkGroup.getCount()
		SPC "sampleQueue=" @ $IDR::Grid::SampleQueue.getCount() SPC "pending=" @ $IDR::Grid::Pending.getCount()
		SPC "ready=" @ $IDR::Grid::Ready.getCount() SPC "bricks=" @ $IDR::Grid::BrickSet.getCount()
		SPC "spawnOK=" @ $IDR::Debug::SpawnSuccessCount SPC "spawnFail=" @ $IDR::Debug::SpawnFailureCount);
}
