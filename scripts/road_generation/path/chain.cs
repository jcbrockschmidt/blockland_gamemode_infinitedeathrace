//-----------------------------------------------------------------------------
// IDRChain: one continuous sequence of control nodes. It is the main path
// (branchId 0) or a fork branch. A direct port of the _Chain class in
// prototype/road_gen.py. The chain places control nodes one chunk at a time.
// It samples the curve of a chunk [nodes[i], nodes[i+1]] only after nodes[i+2]
// exists. The reason: Catmull-Rom needs a point on each side of a segment for
// the tangent. Thus, sampling is always one chunk behind placement.
//
// Notes on data structures (see the leak-avoidance table in the Stage 2 plan).
// REVISED 2026-09-16: live tests proved that a TorqueScript SimSet does NOT
// keep the insertion order after a removal. A diagnostic confirmed it: the
// removal of an element scrambled the array, exactly as a "swap with the last
// element" removal would. This broke every part of this file that assumed
// "index 0 = oldest, index count-1 = most recent", which was almost all of it.
// The replacement is hand-written FIFO queues. They use arrays in object fields
// of each chain (%chain.someArr[i]), with head and tail index counters. These
// are only plain named variables, so no container can change their order. This
// is the "4 rolling scalar handles" suggestion of the original plan, extended
// to any length:
//   nodeArr/nodeHead/nodeTail        A small window (~3-4 live entries) of the
//                                    most recent control nodes, which the
//                                    spline tangents need. It mirrors
//                                    self.nodes in Python. It holds only
//                                    references and never owns the nodes.
//   placedArr/placedHead/placedTail  Every control node that is still in the
//                                    active window. This is the one collection
//                                    that OWNS control node objects. Only
//                                    prune() deletes them.
//   histArclen/histHeading/          Parallel arrays for the sliding window of
//   histHead/histTail                the turn limit clamp. Wrapper objects are
//                                    not necessary, because there is no object
//                                    identity to track, only two numbers for
//                                    each slot.
// All three are FIFO only (add at the tail, remove only from the head). Every
// user of them needs exactly this access pattern. No code here inserts or
// removes in the middle.
//
// Also: chain.cs no longer receives id allocators as callback names. It no
// longer calls $IDR::Hook::OnNewEdge/OnNewSample through call() with a function
// name string that is built at run time. Live tests also proved that call()
// does not reliably return a value for a "Namespace::Function" string.
// call(%allocControlIdFn) silently gave new control nodes an empty id. But
// target arrival nodes were correct, because their id came from a literal,
// direct call to IDRPathGenerator::allocControlId(). This file now calls
// IDRPathGenerator:: and IDRPipeline:: directly by their literal names. This
// small, intentional increase in coupling (hooks no longer fully separate
// chain.cs from those two files) gives correct behavior. Two separate dynamic
// dispatch mechanisms (schedule() and call()) have now both proven unreliable
// in this environment with "Namespace::Function" strings that are built at run
// time.
//
// The obstacle state of a chain is also here, as plain fields: the cooldown and
// the pending run (obstacleCooldown and the pending* fields).
// Thus, the deletion of the chain at branch retirement automatically frees it.
// Only obstacle_generator.cs defines what these fields mean. chain.cs only
// reserves them.
//-----------------------------------------------------------------------------

function IDRChain(%branchId)
{
	%chain = new ScriptObject()
	{
		class = "IDRChain";
		branchId = %branchId;
		heading = 0.0;              // not wrapped (like an odometer), see clampHeading()
		arclenOwn = 0.0;            // distance that this chain walked (the prototype note tells why it differs from ControlNode.arclen)
		retired = 0;
		awaitingRetirement = 0;

		hasTarget = 0;
		targetNodeId = 0;
		targetX = 0.0;
		targetY = 0.0;
		targetWidth = 0.0;
		chunksUntilTarget = 0;

		sampledIndex = 0;           // first index (relative to nodeHead) in the node window that is not yet sampled
		lastSampleArclen = 0.0;    // arclen of the most recent sample (mirrors samples[-1].arclen in Python, but keeps no samples)

		nodeHead = 0;
		nodeTail = 0;
		placedHead = 0;
		placedTail = 0;
		histHead = 0;
		histTail = 0;

		// Only obstacle_generator.cs uses these fields. It initializes them on
		// the first edge of this chain that it considers, so that this file
		// does not depend on obstacles. -1 means "not yet initialized". A real
		// cooldown is always more than -1.
		obstacleCooldown = -1.0;
		pendingType = "";
		pendingSections = 0;
		pendingObstacleHandle = 0;
		pendingEdgesPlaced = 0;
	};
	return %chain;
}

function IDRChain::onRemove(%this)
{
	// nodeArr holds only references (placedArr owns the real objects). Only
	// clear the fake array fields, so that no stale handles stay on this chain
	// object, which is about to be deleted.
	for (%i = %this.nodeHead; %i < %this.nodeTail; %i++)
		%this.nodeArr[%i] = "";

	// placedArr DOES own its objects. It is expected to be empty (drained) when
	// the code deletes a chain. As a low-cost safety measure, delete everything
	// that remains.
	for (%i = %this.placedHead; %i < %this.placedTail; %i++)
	{
		%node = %this.placedArr[%i];
		if (isObject(%node))
			%node.delete();
		%this.placedArr[%i] = "";
	}

	for (%i = %this.histHead; %i < %this.histTail; %i++)
	{
		%this.histArclen[%i] = "";
		%this.histHeading[%i] = "";
	}
}

//-----------------------------------------------------------------------------
// Helpers for the node window (tangent context for the spline). FIFO: add at
// the tail, remove only from the head.
//-----------------------------------------------------------------------------

function IDRChain::nodeCount(%this)
{
	return %this.nodeTail - %this.nodeHead;
}

// %relIndex starts at 0 at the current head (0 = oldest live entry).
function IDRChain::nodeAt(%this, %relIndex)
{
	return %this.nodeArr[%this.nodeHead + %relIndex];
}

function IDRChain::pushNode(%this, %node)
{
	%this.nodeArr[%this.nodeTail] = %node;
	%this.nodeTail++;
}

// Puts 1 or 2 start nodes directly into the tangent window, without
// extendChunk. This mirrors the direct list assignment in the prototype
// constructor. That assignment sets the synthetic "prior" and "start" nodes of
// main, or the one shared point of a fork branch. These nodes never go into
// placedArr. For the reason, see the callers in path_generator.cs.
function IDRChain::seedNode(%this, %node)
{
	%this.pushNode(%node);
}

//-----------------------------------------------------------------------------
// Window of placed nodes: every control node that is still in the active
// window. This is the one collection that owns control node objects. FIFO: add
// at the tail, prune only from the head.
//-----------------------------------------------------------------------------

function IDRChain::placedCount(%this)
{
	return %this.placedTail - %this.placedHead;
}

function IDRChain::placedAt(%this, %relIndex)
{
	return %this.placedArr[%this.placedHead + %relIndex];
}

// Absolute indices. A placed node keeps the same absolute index until prune()
// removes it, also when older nodes are removed. The valid range is
// placedFirstIndex() <= index < placedEndIndex(). The bots
// (scripts/gameplay/bots.cs) use these to keep a stable reference to a road
// segment.
function IDRChain::placedFirstIndex(%this)
{
	return %this.placedHead;
}

function IDRChain::placedEndIndex(%this)
{
	return %this.placedTail;
}

function IDRChain::placedAtIndex(%this, %index)
{
	return %this.placedArr[%index];
}

function IDRChain::pushPlaced(%this, %node)
{
	%this.placedArr[%this.placedTail] = %node;
	%this.placedTail++;
}

//-----------------------------------------------------------------------------
// Heading safety: the guarantee against self-intersection (see the comments on
// TurnLimitRadians and TurnLimitWindowArclen in config/track.cs). Parallel arrays,
// FIFO: add at the tail, remove only from the head.
//-----------------------------------------------------------------------------

function IDRChain::trimHeadingHist(%this, %currentArclen)
{
	%cutoff = %currentArclen - $IDR::TurnLimitWindowArclen;
	while (%this.histHead < %this.histTail)
	{
		if (%this.histArclen[%this.histHead] >= %cutoff)
			break;
		%this.histArclen[%this.histHead] = "";
		%this.histHeading[%this.histHead] = "";
		%this.histHead++;
	}
}

function IDRChain::pushHeadingSample(%this, %heading, %currentArclen)
{
	%this.histArclen[%this.histTail] = %currentArclen;
	%this.histHeading[%this.histTail] = %heading;
	%this.histTail++;
}

// Clamps the heading, so that (max - min) of the recent heading window never
// exceeds TurnLimitRadians. Use this only for a heading that the code *chooses*
// (free extension, or a blend toward a seek target). For a heading that
// existing geometry already fixes (the exact arrival at a shared merge node),
// use recordHeading() instead.
function IDRChain::clampHeading(%this, %prospectiveHeading, %currentArclen)
{
	%this.trimHeadingHist(%currentArclen);

	if (%this.histHead < %this.histTail)
	{
		%windowMin = %this.histHeading[%this.histHead];
		%windowMax = %windowMin;
		for (%i = %this.histHead + 1; %i < %this.histTail; %i++)
		{
			%h = %this.histHeading[%i];
			%windowMin = getMin(%windowMin, %h);
			%windowMax = getMax(%windowMax, %h);
		}
		%prospectiveHeading = getMin(%prospectiveHeading, %windowMin + $IDR::TurnLimitRadians);
		%prospectiveHeading = getMax(%prospectiveHeading, %windowMax - $IDR::TurnLimitRadians);
	}

	%this.pushHeadingSample(%prospectiveHeading, %currentArclen);
	return %prospectiveHeading;
}

// Records a heading that really occurred, without a change to it.
function IDRChain::recordHeading(%this, %heading, %currentArclen)
{
	%this.trimHeadingHist(%currentArclen);
	%this.pushHeadingSample(%heading, %currentArclen);
}

//-----------------------------------------------------------------------------
// Chunk placement
//-----------------------------------------------------------------------------

// Places one new control node ahead of the current front of the chain. Calls
// IDRPipeline::onNewEdge(chain, newNode) directly (see the header comment of
// this file for why this is a literal call, not a hook with dynamic dispatch).
// %obstaclesAllowed applies only to free extension. An edge that is made while
// the chain converges on a fork merge target never allows obstacles. This
// matches the default obstacles_allowed=False of ControlNode in the prototype.
function IDRChain::extendChunk(%this, %obstaclesAllowed)
{
	if (%this.hasTarget)
		%newNode = %this.extendToTarget();
	else
		%newNode = %this.extendFreely(%obstaclesAllowed);

	%this.pushNode(%newNode);
	%this.pushPlaced(%newNode);

	IDRPipeline::onNewEdge(%this, %newNode);
	return %newNode;
}

function IDRChain::extendFreely(%this, %obstaclesAllowed)
{
	%prev = %this.nodeAt(%this.nodeCount() - 1);
	%chunkLength = IDRMath::randRange($IDR::ChunkLengthMin, $IDR::ChunkLengthMax);

	// The very first chunk of a branch can turn away sharply. At that time,
	// the branch still has only the one control node that it shares with its
	// parent. All other chunks obey MaxChunkTurn. See ForkAbruptTurnMin/Max in
	// config/track.cs. The code draws this turn separately from the usual north bias
	// blend below. It is one intentional separation turn, not a step in the
	// continuous random walk.
	%isForkKickoff = (%this.branchId != 0) && (%this.nodeCount() == 1);
	if (%isForkKickoff)
	{
		%magnitude = IDRMath::randRange($IDR::ForkAbruptTurnMin, $IDR::ForkAbruptTurnMax);
		if (getRandom() < 0.5)
			%rawTurn = %magnitude;
		else
			%rawTurn = -%magnitude;
	}
	else
	{
		%deviationFromNorth = IDRMath::wrapAngle(%this.heading - $IDR::NorthHeading);
		%rawTurn = (-%deviationFromNorth * $IDR::NorthBiasStrength) + IDRMath::randRange(-$IDR::MaxChunkTurn, $IDR::MaxChunkTurn);
		%rawTurn = mClampF(%rawTurn, -$IDR::MaxChunkTurn, $IDR::MaxChunkTurn);
	}

	%newHeading = %this.clampHeading(%this.heading + %rawTurn, %this.arclenOwn);
	%this.arclenOwn += %chunkLength;

	%newX = %prev.x + mCos(%newHeading) * %chunkLength;
	%newY = %prev.y + mSin(%newHeading) * %chunkLength;
	%newWidth = mClampF(%prev.width + IDRMath::randRange(-$IDR::WidthMaxNodeDelta, $IDR::WidthMaxNodeDelta), $IDR::MinWidth, $IDR::MaxWidth);

	%newNode = IDRControlNode(IDRPathGenerator::allocControlId(), %newX, %newY, %newWidth, %prev.arclen + %chunkLength, %obstaclesAllowed);
	%this.heading = %newHeading;
	return %newNode;
}

function IDRChain::extendToTarget(%this)
{
	%prev = %this.nodeAt(%this.nodeCount() - 1);

	%dx = %this.targetX - %prev.x;
	%dy = %this.targetY - %prev.y;
	%seekHeading = mAtan(%dy, %dx);
	%remaining = %this.chunksUntilTarget;

	if (%remaining <= 1)
	{
		%this.hasTarget = 0;
		%this.chunksUntilTarget = 0;
		%this.awaitingRetirement = 1;

		// Everywhere in this chain, self.heading accumulates *without wrap*
		// (nothing clamps it to (-pi,pi] again). Thus, the minimum and maximum
		// of the heading window have a meaning. seekHeading comes from mAtan
		// and IS wrapped. Thus, add the shortest signed difference. Do not
		// assign seekHeading directly. A direct assignment caused a real bug
		// (not only a visual one) at merge points that crossed the +-pi
		// boundary.
		%newHeading = %this.heading + IDRMath::wrapAngle(%seekHeading - %this.heading);
		%this.recordHeading(%newHeading, %this.arclenOwn);
		%dist = vectorLen(%dx SPC %dy);
		%this.arclenOwn += %dist;

		// Each chain gets its OWN ControlNode at the shared merge position,
		// with the correct arclen for its own walk. Never write a corrected
		// arclen back onto a shared target, because main and the branch can
		// arrive on different ticks. obstaclesAllowed is always 0 here. This
		// matches the dataclass default of ControlNode in the prototype, which
		// _extend_toward_target never overrides.
		%arrivalNode = IDRControlNode(%this.targetNodeId, %this.targetX, %this.targetY, %this.targetWidth, %prev.arclen + %dist, 0);
		%this.heading = %newHeading;
		return %arrivalNode;
	}

	// The same turn limit for each chunk as in free extension. A chain can
	// drift far from the heading of its target. Without this limit, the chain
	// could then need a very sharp turn in one chunk. This would make a local
	// hairpin that is tight enough to cross the road that was just made.
	%desiredDelta = IDRMath::wrapAngle(%seekHeading - %this.heading) / %remaining;
	%desiredDelta = mClampF(%desiredDelta, -$IDR::MaxChunkTurn, $IDR::MaxChunkTurn);
	%newHeading = %this.clampHeading(%this.heading + %desiredDelta, %this.arclenOwn);
	%chunkLength = vectorLen(%dx SPC %dy) / %remaining;
	%this.arclenOwn += %chunkLength;

	%newX = %prev.x + mCos(%newHeading) * %chunkLength;
	%newY = %prev.y + mSin(%newHeading) * %chunkLength;
	%newWidth = mClampF(%prev.width + IDRMath::randRange(-$IDR::WidthMaxNodeDelta, $IDR::WidthMaxNodeDelta), $IDR::MinWidth, $IDR::MaxWidth);

	// obstaclesAllowed is always 0: edges in the middle of an approach never
	// allow obstacles either. This matches the dataclass default in the
	// prototype.
	%newNode = IDRControlNode(IDRPathGenerator::allocControlId(), %newX, %newY, %newWidth, %prev.arclen + %chunkLength, 0);
	%this.chunksUntilTarget = %remaining - 1;
	%this.heading = %newHeading;
	return %newNode;
}

//-----------------------------------------------------------------------------
// Sampling into fine points that can be rendered. Calls
// IDRPipeline::onNewSample directly (see the header comment of this file) once
// for each fine sample, synchronously. It keeps none of the samples. The only
// consumer is the brick grid, which uses each sample exactly once, in the same
// tick. See the leak-avoidance table in the Stage 2 plan: a retained sample
// list, as in Python, would only add cost here.
//-----------------------------------------------------------------------------

function IDRChain::trySample(%this)
{
	while (%this.nodeCount() >= %this.sampledIndex + 3)
	{
		%i = %this.sampledIndex;
		%p1 = %this.nodeAt(%i);
		%p2 = %this.nodeAt(%i + 1);
		%p3 = %this.nodeAt(%i + 2);
		if (%i - 1 >= 0)
			%p0 = %this.nodeAt(%i - 1);
		else
			%p0 = %p1;

		%this.sampleSegment(%p0, %p1, %p2, %p3, 1);
		%this.sampledIndex++;
	}
	%this.trimNodes();
}

// Samples each last chunk that will never get a real "next" node for tangent
// context, because this chain retires now. advancesFrontier is always 0 here.
// These samples can be briefly ahead of the true generation frontier (this
// function does not wait one chunk, as trySample does). They must never mislead
// the frontier that the brick grid tracks for its classification lag.
function IDRChain::finalizeSampling(%this)
{
	while (%this.nodeCount() >= %this.sampledIndex + 2)
	{
		%i = %this.sampledIndex;
		%p1 = %this.nodeAt(%i);
		%p2 = %this.nodeAt(%i + 1);
		if (%i - 1 >= 0)
			%p0 = %this.nodeAt(%i - 1);
		else
			%p0 = %p1;
		%p3 = %p2;  // no real next point: flatten the exit tangent

		%this.sampleSegment(%p0, %p1, %p2, %p3, 0);
		%this.sampledIndex++;
	}
	%this.trimNodes();
}

function IDRChain::sampleSegment(%this, %p0, %p1, %p2, %p3, %advancesFrontier)
{
	%chunkLength = vectorDist(%p1.x SPC %p1.y, %p2.x SPC %p2.y);
	%n = mFloor((%chunkLength / $IDR::StepLength) + 0.5);
	%n = getMax($IDR::MinSamplesPerChunk, %n);

	%knots = IDRMath::centripetalKnots(%p0.x, %p0.y, %p1.x, %p1.y, %p2.x, %p2.y, %p3.x, %p3.y);
	%t0 = getWord(%knots, 0);
	%t1 = getWord(%knots, 1);
	%t2 = getWord(%knots, 2);
	%t3 = getWord(%knots, 3);
	%headingEps = 0.001;
	%edgeId = %p2.nodeId;

	// This call and onSegmentEnd enclose the samples of this segment. Thus, the
	// pipeline can group them into one track section (checkpoint box and brick
	// work token).
	IDRPipeline::onSegmentBegin(%this, %p1, %p2);

	for (%k = 1; %k <= %n; %k++)
	{
		%t = %k / %n;
		// Relative to p1, for precision (see IDRMath::centripetalEvalRel).
		%pt = IDRMath::centripetalEvalRel(%p0.x, %p0.y, %p1.x, %p1.y, %p2.x, %p2.y, %p3.x, %p3.y, %t0, %t1, %t2, %t3, %t);
		%x = %p1.x + getWord(%pt, 0);
		%y = %p1.y + getWord(%pt, 1);

		%ta = getMax(0.0, %t - %headingEps);
		%tb = getMin(1.0, %t + %headingEps);
		%pa = IDRMath::centripetalEvalRel(%p0.x, %p0.y, %p1.x, %p1.y, %p2.x, %p2.y, %p3.x, %p3.y, %t0, %t1, %t2, %t3, %ta);
		%pb = IDRMath::centripetalEvalRel(%p0.x, %p0.y, %p1.x, %p1.y, %p2.x, %p2.y, %p3.x, %p3.y, %t0, %t1, %t2, %t3, %tb);
		%xa = getWord(%pa, 0); %ya = getWord(%pa, 1);
		%xb = getWord(%pb, 0); %yb = getWord(%pb, 1);

		if (%xb != %xa || %yb != %ya)
			%heading = mAtan(%yb - %ya, %xb - %xa);
		else
			%heading = %this.heading;

		%width = %p1.width + (%p2.width - %p1.width) * IDRMath::smoothstep(%t);
		%arclen = %p1.arclen + (%p2.arclen - %p1.arclen) * %t;
		%this.lastSampleArclen = %arclen;

		// Pass %p2.obstacleHandle directly, because it is already available
		// here. Thus, brick_grid.cs can tag a cell without a separate
		// "obstacle_at(branch,edge)" query, such as the one that
		// ObstacleGenerator supplies in the prototype.
		IDRPipeline::onNewSample(%this.branchId, %edgeId, %arclen, %x, %y, %heading, %width, %advancesFrontier, %p2.obstacleHandle);
	}

	IDRPipeline::onSegmentEnd(%this, %p1, %p2);
}

// Removes control nodes that future tangent lookups no longer need. This only
// removes them from the window. It never deletes the node objects. The window
// of placed nodes still owns them, and prune() frees them later.
function IDRChain::trimNodes(%this)
{
	%keepFrom = %this.sampledIndex - 1;
	if (%keepFrom <= 0)
		return;
	for (%i = 0; %i < %keepFrom; %i++)
	{
		%this.nodeArr[%this.nodeHead] = "";
		%this.nodeHead++;
	}
	%this.sampledIndex -= %keepFrom;
}

//-----------------------------------------------------------------------------
// Pruning: the only place that deletes a control node object.
//-----------------------------------------------------------------------------

function IDRChain::prune(%this, %cutoff)
{
	while (%this.placedHead < %this.placedTail)
	{
		%oldest = %this.placedArr[%this.placedHead];
		if (%oldest.arclen >= %cutoff)
			break;
		IDRPipeline::onNodeRemoved(%this, %oldest);  // its section no longer exists: for example, delete its checkpoint
		%oldest.delete();
		%this.placedArr[%this.placedHead] = "";
		%this.placedHead++;
	}
}
