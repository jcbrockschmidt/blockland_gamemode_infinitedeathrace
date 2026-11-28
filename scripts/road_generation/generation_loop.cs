//-----------------------------------------------------------------------------
// IDRPipeline -- the orchestrator. The ONLY file that knows about all four
// pipeline stages (path, obstacles, bricks, spawner) and wires them
// together; every other file only knows the stage(s) immediately before it,
// mirroring prototype/README.md's "each stage only depends on the public
// surface of the stage before it" rule.
//
// path_generator.cs/chain.cs still don't reference obstacle or brick files
// by name -- but chain.cs now calls IDRPipeline::onNewEdge/onNewSample
// directly by literal name rather than through a dynamically-dispatched
// hook variable (see chain.cs's header comment: live testing proved call()
// doesn't reliably propagate return values for a "Namespace::Function"
// string, the same class of bug found earlier with schedule()). This is a
// small, deliberate coupling trade-off for correctness.
//-----------------------------------------------------------------------------

function IDRPipeline::init()
{
	BrickGrid::init();        // must exist before IDRPathGenerator::init() below, which starts queuing samples immediately
	IDRPathGenerator::init(); // generates + queues the initial GenerateAhead window (see IDRPathGenerator::seedStart)

	// Turn those initial queued samples into real spawned bricks right now,
	// at leader arclen 0 -- the same starting point the debug harness's
	// simulated leader begins at -- so the first patch of track exists as
	// soon as this runs (triggered by the first player spawning -- see
	// hooks.cs), independent of /dstart.
	IDRPipeline::tick(0.0);

	echo("Infinite Deathrace: IDRPipeline::init() complete. brickCount=" @ $IDR::Grid::BrickGroup.getCount() SPC "spawnOK=" @ $IDR::Debug::SpawnSuccessCount SPC "spawnFail=" @ $IDR::Debug::SpawnFailureCount);
}

// Stops any running debug tick, deletes every spawned brick and all
// in-flight pending/obstacle/sample state, deletes the road chain state,
// then re-runs init() for a clean regenerated track. Safe to call any time
// -- this IS the "reset the gamemode" operation (matches real gamemodes
// like Gamemode_Crumbling_Arena, whose MinigameSO::reset unconditionally
// clears and rebuilds every time it fires, no first-time-only guard) --
// used by both hooks.cs's MinigameSO::reset hook and /dreset.
function IDRPipeline::resetAndRegenerate()
{
	cancel($IDR::Debug::TickSchedule);
	$IDR::Debug::TickSchedule = 0;
	$IDR::Debug::LeaderArclen = 0.0;

	if (isObject($IDR::Grid::BrickGroup))
		$IDR::Grid::BrickGroup.deleteAll();
	if (isObject($IDR::Grid::Pending))
		$IDR::Grid::Pending.deleteAll();
	if (isObject($IDR::Grid::Ready))
		$IDR::Grid::Ready.deleteAll();
	if (isObject($IDR::Grid::SampleQueue))
		$IDR::Grid::SampleQueue.deleteAll();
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

function IDRPipeline::onNewEdge(%chain, %newNode)
{
	IDRObstacleGen::considerEdge(%chain, %newNode);
}

function IDRPipeline::onNewSample(%branchId, %edgeId, %arclen, %x, %y, %heading, %width, %advancesFrontier, %obstacleHandle)
{
	BrickGrid::queueSample(%branchId, %edgeId, %arclen, %x, %y, %heading, %width, %advancesFrontier, %obstacleHandle);
}

// Advance the whole pipeline by one step for a given simulated/real leader
// position: generate (which fires the edge/sample hooks as it goes),
// place/tag/classify/resolve bricks, then prune anything that fell behind.
function IDRPipeline::tick(%leaderArclen)
{
	IDRPathGenerator::update(%leaderArclen);

	BrickGrid::openMergeHold();
	BrickGrid::flushPendingSamples();
	BrickGrid::runClassifyPass();
	BrickGrid::runPendingObstacleManipulations();

	%cutoff = %leaderArclen - $IDR::TrailBehind;
	BrickGrid::prune(%cutoff);
	IDRBrickSpawner::pruneStaleBricks(%cutoff);

	// TEMPORARY debug summary (Stage 2) -- one line per tick so the whole
	// pipeline's state is visible in console.log without needing to guess;
	// remove once Stage 2 is confirmed working end to end.
	echo("Infinite Deathrace: tick leaderArclen=" @ %leaderArclen SPC "frontArclen=" @ IDRPathGenerator::frontArclen()
		SPC "sampleQueue=" @ $IDR::Grid::SampleQueue.getCount() SPC "pending=" @ $IDR::Grid::Pending.getCount()
		SPC "ready=" @ $IDR::Grid::Ready.getCount() SPC "bricks=" @ $IDR::Grid::BrickGroup.getCount()
		SPC "spawnOK=" @ $IDR::Debug::SpawnSuccessCount SPC "spawnFail=" @ $IDR::Debug::SpawnFailureCount);
}
