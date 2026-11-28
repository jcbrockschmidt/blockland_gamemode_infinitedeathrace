//-----------------------------------------------------------------------------
// IDRPathGenerator -- owns the main chain, at most one active fork branch,
// and control-node id lifecycle. Direct port of prototype/road_gen.py's
// RoadGenerator class.
//
// Implemented as a singleton module (plain $IDR::Road::* globals, namespace
// functions with no %this) rather than a ScriptObject instance, since there
// is exactly one of these per server session -- see the Stage 2 plan.
//
// chain.cs calls IDRPipeline::onNewEdge/onNewSample directly by literal
// name (see chain.cs's header comment on why the earlier dynamically-
// dispatched hook design was abandoned) -- this file has no part in that.
// $IDR::Road::Branches remains a plain SimSet: every use of it here is
// either a full linear scan (search by branchId) or a backward "keep or
// discard" removal pass, both safe regardless of SimSet's actual removal
// ordering semantics -- unlike chain.cs's node/placed/heading windows,
// nothing here needs "index 0 = oldest" positional semantics.
//-----------------------------------------------------------------------------

function IDRPathGenerator::allocControlId()
{
	$IDR::Road::NextControlId++;
	return $IDR::Road::NextControlId;
}

function IDRPathGenerator::allocSampleId()
{
	$IDR::Road::NextSampleId++;
	return $IDR::Road::NextSampleId;
}

function IDRPathGenerator::init()
{
	echo("Infinite Deathrace: IDRPathGenerator::init() starting...");
	$IDR::Road::NextControlId = 0;
	$IDR::Road::NextSampleId = 0;
	$IDR::Road::NextBranchId = 1;

	$IDR::Road::Main = IDRChain(0);
	%startWidth = ($IDR::MinWidth + $IDR::MaxWidth) / 2.0;

	// A synthetic point behind the true start, seeded directly into the
	// tangent-context window (bypassing extendChunk) purely for spline
	// tangent context -- like the prototype, this is deliberately NEVER
	// added to the placed-node window, so it's never visible to obstacle
	// consideration or brick placement.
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

// Generate an initial window immediately at startup, so the very first
// track segment exists as soon as the pipeline is triggered -- see
// hooks.cs. Capped so any stall in the generation loop becomes a
// diagnosable console error instead of a silent, indefinite freeze -- a
// real such stall is currently being debugged (2026-09-16), so this cap is
// TEMPORARILY lowered to 200 (from a normal-operation value of ~40 needed
// to reach GenerateAhead) for fast iteration; restore to a generous
// production value (e.g. 10000) once fixed.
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

// Mirrors Python's samples[-1].arclen without retaining a samples list --
// see chain.cs's lastSampleArclen field. Guards against being called before
// IDRPathGenerator::init() has run (e.g. /dstart pressed before hooks.cs's
// deferred init fires) -- returns 0 rather than a script error.
function IDRPathGenerator::frontArclen()
{
	if (!isObject($IDR::Road::Main))
		return 0.0;
	return $IDR::Road::Main.lastSampleArclen;
}

//-----------------------------------------------------------------------------
// Public API
//-----------------------------------------------------------------------------

// Advance generation to keep GenerateAhead of road in front of
// %leaderArclen, and prune anything more than TrailBehind of road behind it.
function IDRPathGenerator::update(%leaderArclen)
{
	if (!isObject($IDR::Road::Main))
	{
		error("IDRPathGenerator::update() called before IDRPathGenerator::init() -- ignoring. Has the deferred IDRScheduledInit fired yet? See hooks.cs.");
		return;
	}

	%guard = 0;
	while (IDRPathGenerator::frontArclen() < %leaderArclen + $IDR::GenerateAhead)
	{
		IDRPathGenerator::tick();
		%guard++;
		if (%guard > 200)  // TEMPORARILY lowered for fast debug iteration -- see seedStart()'s comment
		{
			error("IDRPathGenerator::update(): exceeded 200 ticks in one call -- aborting to avoid an infinite loop. leaderArclen=" @ %leaderArclen SPC "frontArclen=" @ IDRPathGenerator::frontArclen());
			break;
		}
	}
	IDRPathGenerator::prune(%leaderArclen);
}

// The chain object for a branch id (0 = main), or 0 if that branch no longer
// exists (fully drained and gone).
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

// True once a branch has merged back into main and stopped extending -- its
// placed-node window is frozen from then on (nothing more will ever be
// appended), which matters to brick_grid.cs, which otherwise assumes "more
// is still coming."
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
	return true;  // not found at all -- already fully drained and gone
}

// The branchId of the fork currently merging back into main -- from the
// rejoin decision until it retires -- or "" when none is. Until it retires
// the merged stretch is not final: the branch's last segment is only sampled
// at retirement, and both chains bend sharply into the shared node.
// brick_grid.cs uses this to hold back shape decisions there (see
// BrickGrid::mergeHoldFrom). Port of road_gen.py's merging_branch_id().
function IDRPathGenerator::mergingBranchId()
{
	if ($IDR::Road::ForkState $= "converging" && isObject($IDR::Road::ForkBranch))
		return $IDR::Road::ForkBranch.branchId;
	return "";
}

// The main chain's control node at the middle of its currently active
// window -- used by /dtele. Branches are deliberately excluded: the main
// chain is what a player would consider "the track." Returns 0 if the main
// chain has no placed nodes yet.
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
	IDRPathGenerator::maybeStartFork();
	IDRPathGenerator::maybeStartRejoin();

	// Edges created while a fork is in progress never allow obstacles (see
	// ControlNode.obstaclesAllowed) -- keeps them off the more complex
	// branching/rejoining geometry entirely.
	%obstaclesAllowed = ($IDR::Road::ForkState $= "none");

	%main = $IDR::Road::Main;
	%main.extendChunk(%obstaclesAllowed);
	%main.trySample();

	for (%i = 0; %i < $IDR::Road::Branches.getCount(); %i++)
	{
		%branch = $IDR::Road::Branches.getObject(%i);
		if (%branch.retired || %branch.awaitingRetirement)
			continue;
		%branch.extendChunk(%obstaclesAllowed);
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

	// Share the main chain's last control node directly -- the branch
	// starts at the exact same point (no offset jump), heading matched to
	// main's, with its first chunk then free to kink away abruptly (see
	// extendFreely's isForkKickoff case). Deliberately seeded with only
	// ONE node -- see prototype/road_gen.py's comment on why seeding with
	// two would defeat the intended abrupt-entry tangent flattening.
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
	// (target arclen intentionally not tracked -- see extendToTarget()'s
	// comment: nothing ever reads it off the shared target, only off each
	// chain's own freshly-computed arrival node.)

	// How many chunks each chain spends closing in on the shared target is
	// NOT fixed at RejoinApproachChunks -- it's however many that chain
	// needs so no single chunk turns more sharply than MaxChunkTurn.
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
	%requiredHeading = IDRMath::atan2(%targetY - %frontY, %targetX - %frontX);
	%angle = mAbs(IDRMath::wrapAngle(%requiredHeading - %chain.heading));
	%chunks = mCeil(%angle / $IDR::MaxChunkTurn) + 1;
	return IDRMath::max($IDR::RejoinApproachChunks, %chunks);
}

function IDRPathGenerator::checkForkArrival()
{
	if ($IDR::Road::ForkState !$= "converging" || !isObject($IDR::Road::ForkBranch))
		return;

	%main = $IDR::Road::Main;
	%branch = $IDR::Road::ForkBranch;
	if (%main.hasTarget || %branch.hasTarget)
		return;  // still en route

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

	// Iterate backwards so removing an entry never shifts the index of one
	// not yet visited.
	for (%i = $IDR::Road::Branches.getCount() - 1; %i >= 0; %i--)
	{
		%branch = $IDR::Road::Branches.getObject(%i);
		%branch.prune(%cutoff);
		if (%branch.retired && %branch.placedCount() == 0)
		{
			// Fully drained -- drop and delete it. Without this, branch
			// bookkeeping would grow by one small entry per fork ever
			// created over the life of an "infinite" race.
			$IDR::Road::Branches.remove(%branch);
			%branch.delete();
		}
	}
}
