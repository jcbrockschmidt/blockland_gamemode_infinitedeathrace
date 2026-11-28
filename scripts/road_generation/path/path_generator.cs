//-----------------------------------------------------------------------------
// IDRPathGenerator: owns the main chain, one active fork branch at most, and
// the life cycle of control node ids. A direct port of the RoadGenerator class
// in prototype/road_gen.py.
//
// This is a singleton module (plain $IDR::Road::* globals and namespace
// functions with no %this), not a ScriptObject instance. The reason: each
// server session has exactly one (see the Stage 2 plan).
//
// chain.cs calls IDRPipeline::onNewEdge/onNewSample directly by their literal
// names. This file has no part in that. For why the earlier design with dynamic
// hook dispatch was removed, see the header comment in chain.cs.
//
// $IDR::Road::Branches stays a plain SimSet. Each use of it here is a full
// linear scan (search by branchId) or a removal pass in reverse that keeps or
// discards each entry. Both are safe for any removal order of a SimSet. Unlike
// the node, placed, and heading windows in chain.cs, nothing here needs
// "index 0 = oldest" positions.
//-----------------------------------------------------------------------------

function IDRPathGenerator::allocControlId()
{
	$IDR::Road::NextControlId++;
	return $IDR::Road::NextControlId;
}

function IDRPathGenerator::init()
{
	echo("Infinite Deathrace: IDRPathGenerator::init() starting...");
	$IDR::Road::NextControlId = 0;
	$IDR::Road::NextBranchId = 1;
	$IDR::Road::Iteration = 0;

	$IDR::Road::Main = IDRChain(0);
	%startWidth = ($IDR::MinWidth + $IDR::MaxWidth) / 2.0;

	// A synthetic point behind the true start. It goes directly into the
	// tangent window (without extendChunk), only to give the spline a tangent.
	// As in the prototype, it is intentionally NEVER added to the window of
	// placed nodes. Thus, obstacle selection and brick placement never see it.
	%prior = IDRControlNode(IDRPathGenerator::allocControlId(), -$IDR::StepLength, 0.0, %startWidth, -$IDR::StepLength, 0);
	%start = IDRControlNode(IDRPathGenerator::allocControlId(), 0.0, 0.0, %startWidth, 0.0, 0);
	$IDR::Road::Main.seedNode(%prior);
	$IDR::Road::Main.seedNode(%start);
	$IDR::Road::Main.heading = $IDR::NorthHeading;

	$IDR::Road::Branches = new SimSet();

	// Fork state machine: "none" -> "diverging" -> "converging" -> "none"
	$IDR::Road::ForkState = "none";
	$IDR::Road::ForkBranch = 0;
	$IDR::Road::ForkCooldown = 0;
	$IDR::Road::ForkChunksElapsed = 0;

	IDRPathGenerator::seedStart();
	echo("Infinite Deathrace: IDRPathGenerator::init() done. frontArclen=" @ IDRPathGenerator::frontArclen() SPC "placedNodes=" @ $IDR::Road::Main.placedCount());
}

// Makes an initial window of road immediately at startup, so that the very
// first track segment exists as soon as the pipeline starts (see hooks.cs). A
// tick limit changes a stall in the generation loop into a console error that
// you can diagnose, not a silent freeze with no end. In a run on 2026-11-27,
// startup needed 11 ticks to reach a GenerateAhead of 500.
//
// TODO: set a large production value again (for example, 10000). The limit was
// TEMPORARILY lowered to 200 for fast debug iteration on a real stall of this
// type. That stall was fixed on 2026-09-16.
function IDRPathGenerator::seedStart()
{
	%guard = 0;
	while (IDRPathGenerator::frontArclen() < $IDR::GenerateAhead)
	{
		IDRPathGenerator::tick();
		%guard++;
		if (%guard > 200)
		{
			error("IDRPathGenerator::seedStart(): exceeded 200 ticks without reaching GenerateAhead -- aborting to avoid an infinite loop. frontArclen=" @ IDRPathGenerator::frontArclen());
			break;
		}
	}
}

// Mirrors samples[-1].arclen in Python, but keeps no sample list (see the
// lastSampleArclen field in chain.cs). If a caller uses it before
// IDRPathGenerator::init() runs, it returns 0 and no script error occurs.
function IDRPathGenerator::frontArclen()
{
	if (!isObject($IDR::Road::Main))
		return 0.0;
	return $IDR::Road::Main.lastSampleArclen;
}

//-----------------------------------------------------------------------------
// Public API
//-----------------------------------------------------------------------------

// Runs %iterations generator iterations. Each iteration extends every live
// chain by one chunk and is one track section. tick() gives every new control
// node a .sectionId equal to the number of the iteration. Checkpoints
// (scripts/progress/checkpoints.cs) decide when to call this.
function IDRPathGenerator::advance(%iterations)
{
	if (!isObject($IDR::Road::Main))
	{
		error("IDRPathGenerator::advance() called before IDRPathGenerator::init() -- ignoring.");
		return;
	}
	for (%i = 0; %i < %iterations; %i++)
		IDRPathGenerator::tick();
}

// Returns the number of the last generator iteration (= the newest section id).
function IDRPathGenerator::iteration()
{
	return $IDR::Road::Iteration;
}

// Returns the chain object for a branch id (0 = main), or 0 if that branch no
// longer exists (fully drained and deleted).
function IDRPathGenerator::getChain(%branchId)
{
	if (%branchId == 0)
		return $IDR::Road::Main;
	for (%i = 0; %i < $IDR::Road::Branches.getCount(); %i++)
	{
		%branch = $IDR::Road::Branches.getObject(%i);
		if (%branch.branchId == %branchId)
			return %branch;
	}
	return 0;
}

// Returns true after a branch merges into main and stops its extension. From
// then on, its window of placed nodes does not change (nothing more is added).
// This is important to brick_grid.cs, which otherwise assumes that more data
// will come.
function IDRPathGenerator::isBranchRetired(%branchId)
{
	if (%branchId == 0)
		return false;
	for (%i = 0; %i < $IDR::Road::Branches.getCount(); %i++)
	{
		%branch = $IDR::Road::Branches.getObject(%i);
		if (%branch.branchId == %branchId)
			return %branch.retired;
	}
	return true;  // not found: already fully drained and deleted
}

// Returns the branchId of the fork that merges into main now, or "" if there is
// none. A fork counts from the rejoin decision until its branch retires. Until
// then, the merged part of the road is not final. The code samples the last
// segment of the branch only at retirement, and both chains bend sharply into
// the shared node. brick_grid.cs uses this to delay shape decisions there (see
// BrickGrid::mergeHoldFrom). A port of merging_branch_id() in road_gen.py.
function IDRPathGenerator::mergingBranchId()
{
	if ($IDR::Road::ForkState $= "converging" && isObject($IDR::Road::ForkBranch))
		return $IDR::Road::ForkBranch.branchId;
	return "";
}

// Returns the control node at the middle of the active window of the main
// chain, for /dtele. This intentionally excludes branches, because a player
// considers the main chain to be "the track." Returns 0 if the main chain has
// no placed nodes yet.
function IDRPathGenerator::midControlNode()
{
	if (!isObject($IDR::Road::Main))
		return 0;
	%count = $IDR::Road::Main.placedCount();
	if (%count == 0)
		return 0;
	return $IDR::Road::Main.placedAt(mFloor(%count / 2));
}

//-----------------------------------------------------------------------------
// Internals
//-----------------------------------------------------------------------------

function IDRPathGenerator::tick()
{
	$IDR::Road::Iteration++;
	IDRPathGenerator::maybeStartFork();
	IDRPathGenerator::maybeStartRejoin();

	// Edges that are made during a fork never allow obstacles (see
	// ControlNode.obstaclesAllowed). This keeps obstacles fully off the more
	// complex geometry of the fork and the rejoin.
	%obstaclesAllowed = ($IDR::Road::ForkState $= "none");

	%main = $IDR::Road::Main;
	%newNode = %main.extendChunk(%obstaclesAllowed);
	%newNode.sectionId = $IDR::Road::Iteration;
	%main.trySample();

	for (%i = 0; %i < $IDR::Road::Branches.getCount(); %i++)
	{
		%branch = $IDR::Road::Branches.getObject(%i);
		if (%branch.retired || %branch.awaitingRetirement)
			continue;
		%newNode = %branch.extendChunk(%obstaclesAllowed);
		%newNode.sectionId = $IDR::Road::Iteration;
		%branch.trySample();
	}

	IDRPathGenerator::checkForkArrival();

	if ($IDR::Road::ForkCooldown > 0)
		$IDR::Road::ForkCooldown--;
}

function IDRPathGenerator::maybeStartFork()
{
	if ($IDR::Road::ForkState !$= "none" || $IDR::Road::ForkCooldown > 0)
		return;

	%main = $IDR::Road::Main;
	if (%main.nodeCount() < 2 || getRandom() >= $IDR::ForkChance)
		return;

	%branch = IDRChain($IDR::Road::NextBranchId);
	$IDR::Road::NextBranchId++;

	// Share the last control node of the main chain directly. The branch starts
	// at exactly the same point (no offset jump), with the same heading as
	// main. Its first chunk can then turn away sharply (see the isForkKickoff
	// case in extendFreely). The branch intentionally gets only ONE seed node.
	// For why two seed nodes would defeat the intended flat tangent at the
	// abrupt entry, see the comment in prototype/road_gen.py.
	%lastMainNode = %main.nodeAt(%main.nodeCount() - 1);
	%branch.seedNode(%lastMainNode);
	%branch.heading = %main.heading;

	$IDR::Road::Branches.add(%branch);
	$IDR::Road::ForkBranch = %branch;
	$IDR::Road::ForkState = "diverging";
	$IDR::Road::ForkChunksElapsed = 0;
}

function IDRPathGenerator::maybeStartRejoin()
{
	if ($IDR::Road::ForkState !$= "diverging")
		return;
	$IDR::Road::ForkChunksElapsed++;
	%ready = $IDR::Road::ForkChunksElapsed >= $IDR::ForkMinChunksBeforeRejoin;
	%forced = $IDR::Road::ForkChunksElapsed >= $IDR::ForkMaxChunksBeforeRejoin;
	if (!(%ready && (%forced || getRandom() < $IDR::RejoinChance)))
		return;

	%main = $IDR::Road::Main;
	%branch = $IDR::Road::ForkBranch;
	%mainFront = %main.nodeAt(%main.nodeCount() - 1);
	%branchFront = %branch.nodeAt(%branch.nodeCount() - 1);

	%midX = (%mainFront.x + %branchFront.x) / 2.0;
	%midY = (%mainFront.y + %branchFront.y) / 2.0;
	%heading = %main.heading;
	%approachLen = (($IDR::ChunkLengthMin + $IDR::ChunkLengthMax) / 2.0) * $IDR::RejoinApproachChunks;

	%targetId = IDRPathGenerator::allocControlId();
	%targetX = %midX + mCos(%heading) * %approachLen;
	%targetY = %midY + mSin(%heading) * %approachLen;
	%targetWidth = (%mainFront.width + %branchFront.width) / 2.0;
	// (The code intentionally does not track a target arclen. See the comment
	// in extendToTarget(): nothing ever reads it from the shared target, only
	// from the arrival node that each chain calculates.)

	// The number of chunks that each chain uses to reach the shared target is
	// NOT fixed at RejoinApproachChunks. Each chain uses as many chunks as it
	// needs, so that no chunk turns more sharply than MaxChunkTurn.
	%main.hasTarget = 1;
	%main.targetNodeId = %targetId;
	%main.targetX = %targetX;
	%main.targetY = %targetY;
	%main.targetWidth = %targetWidth;
	%main.chunksUntilTarget = IDRPathGenerator::planRejoinChunks(%main, %mainFront.x, %mainFront.y, %targetX, %targetY);

	%branch.hasTarget = 1;
	%branch.targetNodeId = %targetId;
	%branch.targetX = %targetX;
	%branch.targetY = %targetY;
	%branch.targetWidth = %targetWidth;
	%branch.chunksUntilTarget = IDRPathGenerator::planRejoinChunks(%branch, %branchFront.x, %branchFront.y, %targetX, %targetY);

	$IDR::Road::ForkState = "converging";
}

function IDRPathGenerator::planRejoinChunks(%chain, %frontX, %frontY, %targetX, %targetY)
{
	%requiredHeading = mAtan(%targetY - %frontY, %targetX - %frontX);
	%angle = mAbs(IDRMath::wrapAngle(%requiredHeading - %chain.heading));
	%chunks = mCeil(%angle / $IDR::MaxChunkTurn) + 1;
	return getMax($IDR::RejoinApproachChunks, %chunks);
}

function IDRPathGenerator::checkForkArrival()
{
	if ($IDR::Road::ForkState !$= "converging" || !isObject($IDR::Road::ForkBranch))
		return;

	%main = $IDR::Road::Main;
	%branch = $IDR::Road::ForkBranch;
	if (%main.hasTarget || %branch.hasTarget)
		return;  // not yet at the target

	%branch.finalizeSampling();
	%branch.retired = 1;
	$IDR::Road::ForkBranch = 0;
	$IDR::Road::ForkState = "none";
	$IDR::Road::ForkCooldown = $IDR::ForkCooldownChunks;
}

function IDRPathGenerator::prune(%leaderArclen)
{
	%cutoff = %leaderArclen - $IDR::TrailBehind;
	$IDR::Road::Main.prune(%cutoff);

	// Iterate in reverse, so that the removal of an entry never moves the index
	// of an entry that the loop did not visit yet.
	for (%i = $IDR::Road::Branches.getCount() - 1; %i >= 0; %i--)
	{
		%branch = $IDR::Road::Branches.getObject(%i);
		%branch.prune(%cutoff);
		if (%branch.retired && %branch.placedCount() == 0)
		{
			// The branch is fully drained: remove and delete it. Without this,
			// branch records would grow by one small entry for each fork during
			// an "infinite" race.
			$IDR::Road::Branches.remove(%branch);
			%branch.delete();
		}
	}
}
