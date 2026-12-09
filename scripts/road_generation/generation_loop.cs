//-----------------------------------------------------------------------------
// IDRPipeline: the orchestrator. This is the ONLY file that knows all four
// parts of the road pipeline (path, obstacles, brick grid, brick spawner) and
// the checkpoints, and it connects them. Every other part knows only the part
// or parts immediately before it. This mirrors the rule in prototype/README.md:
// "each stage depends only on the public interface of the stage before it."
//
// path_generator.cs and chain.cs do not reference the obstacle, brick, or
// checkpoint files by name. chain.cs calls these functions directly by their
// literal names (see the header comment in chain.cs):
//   - IDRPipeline::onNewEdge
//   - IDRPipeline::onSegmentBegin
//   - IDRPipeline::onNewSample
//   - IDRPipeline::onSegmentEnd
//   - IDRPipeline::onNodeRemoved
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
//     section. It prunes road more than the trail length
//     (IDRRacers::trailBehind) behind the leader. A pruned control node also
//     removes its checkpoint (onNodeRemoved).
//-----------------------------------------------------------------------------

IDRCheckpoints::addListener("IDRPipeline");

function IDRPipeline::init()
{
	$IDR::Pipeline::LeaderArclen = 0.0;
	cancel($IDR::Pipeline::PruneSchedule);
	$IDR::Pipeline::PruneArclen = 0.0;
	$IDR::Pipeline::PrunedArclen = 0.0;
	$IDR::Pipeline::QueuedLimit = 0.0;
	IDRBrickSpawner::clearStaleQueue();
	$IDR::Pipeline::LeaderSpeed = 0.0;
	$IDR::Pipeline::LastMoveTime = getSimTime();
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

	echo("Infinite Death Race: IDRPipeline::init() complete. brickCount=" @ $IDR::Grid::BrickSet.getCount() SPC "spawnOK=" @ $IDR::Debug::SpawnSuccessCount SPC "spawnFail=" @ $IDR::Debug::SpawnFailureCount SPC "iteration=" @ IDRPathGenerator::iteration() SPC "checkpoints=" @ IDRCheckpoints::count());
}

// Deletes every checkpoint, every spawned brick, all data of pending cells,
// obstacles, and samples, and the road chain data. Then it runs init() again to
// make a new, clean track. It is safe to call at any time. This IS the "reset
// the gamemode" operation. It matches real gamemodes such as
// Gamemode_Crumbling_Arena, whose MinigameSO::reset clears and builds again
// every time, with no first-time guard. A minigame reset (hooks.cs)
// and /dreset both use it.
function IDRPipeline::resetAndRegenerate()
{
	// Clear the checkpoints first. The deletion of pending cells below releases
	// work tokens, and a token whose checkpoint no longer exists does nothing.
	IDRCheckpoints::clear();

	BrickGrid::clear();
	if (isObject($IDR::Pipeline::WorkGroup))
		$IDR::Pipeline::WorkGroup.deleteAll();
	IDRPathGenerator::clear();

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
	$IDR::Pipeline::SampleCount = 0;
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
	{
		IDRSectionVolume::addCrossSection(%x, %y, %heading, %width);
		// The samples of this segment, for the positions of ammo piles and walkers.
		$IDR::Pipeline::Sample[$IDR::Pipeline::SampleCount + 0] = %x SPC %y SPC %heading SPC %width SPC %arclen;
		$IDR::Pipeline::SampleCount++;
	}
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
		%cp = IDRCheckpoints::add(%p2.sectionId, %obb, -$IDR::Checkpoint::Below, $IDR::Grid::RoadTopZ + $IDR::Checkpoint::Height, %p1.arclen);
		%p2.checkpoint = %cp;
		%work.checkpoint = %cp;
		// Before seal(), which can arm the checkpoint.
		IDRPickups::plan(%chain, %cp, %p2, $IDR::Pipeline::Sample[mFloor($IDR::Pipeline::SampleCount / 2)]);
		IDRWalkers::plan(%chain, %cp, %p2, $IDR::Pipeline::Sample[mFloor($IDR::Pipeline::SampleCount / 2)]);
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
	echo("Infinite Death Race: checkpoint armed section=" @ %cp.sectionId SPC "lag=" @ (IDRPathGenerator::iteration() - %cp.sectionId) SPC "W=" @ IDRCheckpoints::watermark());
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

// Runs one generator iteration, then one brick pass.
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
		echo("Infinite Death Race: topUp ran" SPC %extra SPC "extra iteration(s) -- live=" @ IDRCheckpoints::liveCount() SPC "W=" @ IDRCheckpoints::watermark() SPC "iteration=" @ IDRPathGenerator::iteration());
	return %extra;
}

//-----------------------------------------------------------------------------
// Gradual prune
//
// The prune cutoff ($IDR::Pipeline::PruneArclen) only moves forward. Every
// tick it moves toward the target (leader arclen - trail length). Bricks,
// pending cells, and control nodes (with their checkpoints) are deleted in
// order of arclen, so a segment is never deleted before the segment in front
// of it is fully deleted. The speed of the cutoff follows the speed of the
// leader (arclen per second, smoothed), and it increases when the cutoff is
// far behind the target. One scan of all bricks fills a queue, sorted by arclen
// (IDRBrickSpawner::queueStale). Each tick deletes only the queued bricks that
// are behind the cutoff, the furthest-back bricks first.
//-----------------------------------------------------------------------------

// Records how far the leader moved at an advance, and updates the smoothed
// leader speed.
function IDRPipeline::noteLeaderMove(%gain)
{
	%now = getSimTime();
	if (%gain > 0)
	{
		%dt = getMax(%now - $IDR::Pipeline::LastMoveTime, $IDR::Prune::MinSampleMS) / 1000.0;
		%a = $IDR::Prune::SpeedSmoothing;
		$IDR::Pipeline::LeaderSpeed = $IDR::Pipeline::LeaderSpeed * (1.0 - %a) + (%gain / %dt) * %a;
		$IDR::Pipeline::LastMoveTime = %now;
	}
	if (!isEventPending($IDR::Pipeline::PruneSchedule))
		$IDR::Pipeline::PruneSchedule = schedule($IDR::Prune::TickMS, 0, "IDRPipelinePruneTick");
}

// A plain name (no namespace), so that schedule() can call it.
function IDRPipelinePruneTick()
{
	cancel($IDR::Pipeline::PruneSchedule);
	$IDR::Pipeline::PruneSchedule = schedule($IDR::Prune::TickMS, 0, "IDRPipelinePruneTick");

	%target = $IDR::Pipeline::LeaderArclen - IDRRacers::trailBehind();

	// The queue holds the bricks below QueuedLimit, sorted by arclen. When it is
	// empty and the target is far enough ahead, scan the bricks one time and
	// fill it again. The cutoff never goes past QueuedLimit.
	if (!IDRBrickSpawner::staleQueueCount() && %target - $IDR::Pipeline::QueuedLimit >= $IDR::Prune::ScanArclen)
	{
		IDRBrickSpawner::queueStale(%target);
		$IDR::Pipeline::QueuedLimit = %target;
	}

	%limit = getMin(%target, $IDR::Pipeline::QueuedLimit);
	%backlog = %limit - $IDR::Pipeline::PruneArclen;
	if (%backlog <= 0)
		return;

	%speed = getMax($IDR::Pipeline::LeaderSpeed, $IDR::Prune::MinSpeed);
	%rate = %speed * (1.0 + %backlog / $IDR::Prune::CatchupArclen);
	%rate = getMin(%rate, $IDR::Prune::MaxSpeed);
	%next = getMin($IDR::Pipeline::PruneArclen + %rate * $IDR::Prune::TickMS / 1000.0, %limit);
	$IDR::Pipeline::PruneArclen = %next;

	// Delete the oldest bricks first, only those behind the cutoff.
	IDRBrickSpawner::pruneQueued(%next);

	// Pending cells and control nodes (with their checkpoints) are few. Prune
	// them in steps.
	if (%next - $IDR::Pipeline::PrunedArclen >= $IDR::Prune::StepArclen || %next >= %limit)
	{
		$IDR::Pipeline::PrunedArclen = %next;
		IDRPathGenerator::prune(%next);
		BrickGrid::prune(%next);
	}
}

// Runs %iterations generator iterations, then the stall top-up. Then it moves
// the leader to %leaderArclen (never backward). The prune follows over time
// (see "Gradual prune" above).
function IDRPipeline::advance(%iterations, %leaderArclen)
{
	for (%i = 0; %i < %iterations; %i++)
		IDRPipeline::runIteration();
	%extra = IDRPipeline::topUp();

	%old = $IDR::Pipeline::LeaderArclen;
	$IDR::Pipeline::LeaderArclen = getMax($IDR::Pipeline::LeaderArclen, %leaderArclen);
	%leader = $IDR::Pipeline::LeaderArclen;
	%trail = IDRRacers::trailBehind();
	IDRPipeline::noteLeaderMove(%leader - %old);
	// The prune does not happen here. IDRPipelinePruneTick moves the prune
	// cutoff toward (leader - trail) over time.

	// Debug summary: one line for each advance, so that console.log shows the
	// state of the whole pipeline.
	echo("Infinite Death Race: advance n=" @ %iterations SPC "topUp=" @ %extra SPC "iteration=" @ IDRPathGenerator::iteration() SPC "W=" @ IDRCheckpoints::watermark()
		SPC "leaderArclen=" @ %leader SPC "trail=" @ %trail SPC "frontArclen=" @ IDRPathGenerator::frontArclen()
		SPC "checkpoints=" @ IDRCheckpoints::count() SPC "work=" @ $IDR::Pipeline::WorkGroup.getCount()
		SPC "sampleQueue=" @ $IDR::Grid::SampleQueue.getCount() SPC "pending=" @ $IDR::Grid::Pending.getCount()
		SPC "ready=" @ $IDR::Grid::Ready.getCount() SPC "bricks=" @ $IDR::Grid::BrickSet.getCount()
		SPC "spawnOK=" @ $IDR::Debug::SpawnSuccessCount SPC "spawnFail=" @ $IDR::Debug::SpawnFailureCount);
}
