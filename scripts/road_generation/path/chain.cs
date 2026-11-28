//-----------------------------------------------------------------------------
// IDRChain -- one continuous sequence of control nodes: the main path
// (branchId 0), or a fork branch. Direct port of prototype/road_gen.py's
// _Chain class. Control nodes are placed one chunk at a time; the actual
// renderable curve for a chunk [nodes[i], nodes[i+1]] is only sampled once
// nodes[i+2] exists (Catmull-Rom needs a point on each side of a segment for
// the tangent) -- sampling always lags one chunk behind placement.
//
// Data-structure notes (see the Stage 2 plan's leak-avoidance table) --
// REVISED 2026-09-16 after live testing proved TorqueScript's SimSet does
// NOT preserve insertion order across removals (confirmed via a diagnostic:
// removing an element scrambled the array exactly as a swap-with-last-
// element removal would). That broke every part of this file that assumed
// "index 0 = oldest, index count-1 = most recent" -- which was nearly
// everything here. Replaced with hand-rolled FIFO queues using per-chain
// object-field arrays (%chain.someArr[i]) plus head/tail index counters --
// these are just plain named variables under the hood, immune to any
// container reordering, exactly like the plan's original "4 rolling scalar
// handles" suggestion, generalized to arbitrary length:
//   nodeArr/nodeHead/nodeTail        small rolling window (~3-4 live
//                                    entries) of the most recent control
//                                    nodes needed for spline tangent
//                                    context -- mirrors Python's self.nodes.
//                                    References only; never owns the nodes.
//   placedArr/placedHead/placedTail  every control node still in the active
//                                    window -- the one collection that
//                                    actually OWNS control-node objects.
//                                    prune() is the only place they're
//                                    deleted.
//   histArclen/histHeading/          parallel arrays for the turn-limit
//   histHead/histTail                sliding-window clamp -- no wrapper
//                                    objects needed since there's no object
//                                    identity to track, just two numbers
//                                    per slot.
// All three are FIFO-only (append at tail, remove only from head), which is
// exactly the access pattern needed everywhere they're used -- no code here
// ever needs to insert or remove from the middle.
//
// Also: chain.cs no longer takes id allocators as injected callback names,
// and no longer fires $IDR::Hook::OnNewEdge/OnNewSample via
// call() with a dynamically-named function string -- live testing also
// proved call()'s return-value propagation is unreliable for a
// "Namespace::Function" string (new control nodes were silently getting an
// empty id from `call(%allocControlIdFn)`, while target-arrival nodes,
// whose id came from a literal direct IDRPathGenerator::allocControlId()
// call, were fine). This file now calls IDRPathGenerator:: and IDRPipeline::
// directly by literal name -- a small, deliberate increase in coupling
// (chain.cs is no longer fully hook-decoupled from those two files) traded
// for actual correctness, given two separate dynamic-dispatch mechanisms
// (schedule() and call()) have now both proven unreliable with dynamically-
// named "Namespace::Function" strings in this environment.
//
// A chain's per-edge obstacle-roll cooldown/pending-run state (obstacleCoo-
// ldown/pendingObstacleHandle/pendingEdgesPlaced) lives here too, as plain
// fields, so it's freed automatically when the chain itself is deleted on
// branch retirement -- see obstacle_generator.cs, the sole owner of what
// these fields mean; chain.cs only reserves them.
//-----------------------------------------------------------------------------

function IDRChain(%branchId)
{
	%chain = new ScriptObject()
	{
		class = "IDRChain";
		branchId = %branchId;
		heading = 0.0;              // unwrapped/odometer-style -- see clampHeading()
		arclenOwn = 0.0;            // this chain's own walked distance (see prototype note on why this is distinct from ControlNode.arclen)
		retired = 0;
		awaitingRetirement = 0;

		hasTarget = 0;
		targetNodeId = 0;
		targetX = 0.0;
		targetY = 0.0;
		targetWidth = 0.0;
		chunksUntilTarget = 0;

		sampledIndex = 0;           // first index (relative to nodeHead) into the node window not yet sampled
		lastSampleArclen = 0.0;    // arclen of the most recent sample produced (mirrors Python's samples[-1].arclen without retaining samples)

		nodeHead = 0;
		nodeTail = 0;
		placedHead = 0;
		placedTail = 0;
		histHead = 0;
		histTail = 0;

		// Reserved for obstacle_generator.cs's exclusive use, lazily
		// initialized there on this chain's first considered edge so this
		// file stays obstacle-agnostic. -1 is the "not yet initialized"
		// sentinel -- a real cooldown is always >= 0.
		obstacleCooldown = -1.0;
		pendingObstacleHandle = 0;
		pendingEdgesPlaced = 0;
	};
	return %chain;
}

function IDRChain::onRemove(%this)
{
	// nodeArr holds references only (placedArr owns the actual objects) --
	// just clear the fake-array fields so no stale handles linger on this
	// (about to be deleted) chain object.
	for (%i = %this.nodeHead; %i < %this.nodeTail; %i++)
		%this.nodeArr[%i] = "";

	// placedArr DOES own its objects -- should already be empty (drained)
	// by the time a chain is deleted; delete anything left as cheap
	// insurance.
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
// Node window helpers (spline tangent context) -- FIFO: add at tail, trim
// from head only.
//-----------------------------------------------------------------------------

function IDRChain::nodeCount(%this)
{
	return %this.nodeTail - %this.nodeHead;
}

// %relIndex is 0-based relative to the current head (0 = oldest live entry).
function IDRChain::nodeAt(%this, %relIndex)
{
	return %this.nodeArr[%this.nodeHead + %relIndex];
}

function IDRChain::pushNode(%this, %node)
{
	%this.nodeArr[%this.nodeTail] = %node;
	%this.nodeTail++;
}

// Seed the tangent-context window directly with 1 or 2 starting nodes,
// bypassing extendChunk -- mirrors the prototype's constructor-time direct
// list assignment (main's synthetic "prior" + "start" seed, or a fork
// branch's single shared point). Never added to placedArr -- see
// path_generator.cs's callers for why.
function IDRChain::seedNode(%this, %node)
{
	%this.pushNode(%node);
}

//-----------------------------------------------------------------------------
// Placed-node window (every control node still in the active window; the
// one collection that owns control-node objects) -- FIFO: add at tail,
// prune from head only.
//-----------------------------------------------------------------------------

function IDRChain::placedCount(%this)
{
	return %this.placedTail - %this.placedHead;
}

function IDRChain::placedAt(%this, %relIndex)
{
	return %this.placedArr[%this.placedHead + %relIndex];
}

function IDRChain::pushPlaced(%this, %node)
{
	%this.placedArr[%this.placedTail] = %node;
	%this.placedTail++;
}

//-----------------------------------------------------------------------------
// Heading safety -- the self-intersection guarantee (see config.cs's
// TurnLimitRadians/TurnLimitWindowArclen comments). Parallel arrays, FIFO:
// add at tail, trim from head only.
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

// Clamp so (max - min) of the trailing heading window never exceeds
// TurnLimitRadians. Only for headings that are actually being *chosen*
// (free extension, or blending toward a seek target) -- use recordHeading()
// instead for a heading that's a fixed consequence of geometry already
// committed to (arriving exactly at a shared merge node).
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

// Record a heading that actually happened without altering it.
function IDRChain::recordHeading(%this, %heading, %currentArclen)
{
	%this.trimHeadingHist(%currentArclen);
	%this.pushHeadingSample(%heading, %currentArclen);
}

//-----------------------------------------------------------------------------
// Chunk placement
//-----------------------------------------------------------------------------

// Place one new control node ahead of the chain's current front. Notifies
// IDRPipeline::onNewEdge(chain, newNode) directly (see this file's header
// comment on why this is a literal call rather than a dynamically-dispatched
// hook). %obstaclesAllowed is only relevant to the free-extension path (an
// edge created while converging on a fork-merge target never allows
// obstacles, matching ControlNode's obstacles_allowed=False default in the
// prototype).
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

	// A branch's very first chunk (still sitting on just the single control
	// node it shares with its parent) is allowed to kink away abruptly
	// instead of matching MaxChunkTurn like every other chunk -- see
	// ForkAbruptTurnMin/Max in config.cs. Drawn separately from the usual
	// north-bias blend below: a deliberate one-off separation kink, not a
	// step in the ongoing wandering walk.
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

		// self.heading accumulates *unwrapped* everywhere in this chain
		// (never re-clamped to (-pi,pi]) so the heading-window min/max
		// means anything; seekHeading comes from mAtan and IS wrapped, so
		// it must be reconciled via the shortest signed delta, not
		// assigned directly (that was a real, not just visual, bug at
		// merge points that straddled the +-pi boundary).
		%newHeading = %this.heading + IDRMath::wrapAngle(%seekHeading - %this.heading);
		%this.recordHeading(%newHeading, %this.arclenOwn);
		%dist = vectorLen(%dx SPC %dy);
		%this.arclenOwn += %dist;

		// Each chain gets its OWN ControlNode for the shared merge
		// position, correct for its own walk's arclen -- never write a
		// corrected arclen back onto a shared target, since main and the
		// branch can arrive on different ticks. obstaclesAllowed is
		// forced to 0 here (matching ControlNode's dataclass default in
		// the prototype, which _extend_toward_target never overrides).
		%arrivalNode = IDRControlNode(%this.targetNodeId, %this.targetX, %this.targetY, %this.targetWidth, %prev.arclen + %dist, 0);
		%this.heading = %newHeading;
		return %arrivalNode;
	}

	// Same per-chunk turn cap as free extension -- without this, seeking a
	// target chosen when the chain had drifted far off-heading could demand
	// an arbitrarily sharp single-chunk turn, producing a local hairpin
	// tight enough to cross the road just laid down.
	%desiredDelta = IDRMath::wrapAngle(%seekHeading - %this.heading) / %remaining;
	%desiredDelta = mClampF(%desiredDelta, -$IDR::MaxChunkTurn, $IDR::MaxChunkTurn);
	%newHeading = %this.clampHeading(%this.heading + %desiredDelta, %this.arclenOwn);
	%chunkLength = vectorLen(%dx SPC %dy) / %remaining;
	%this.arclenOwn += %chunkLength;

	%newX = %prev.x + mCos(%newHeading) * %chunkLength;
	%newY = %prev.y + mSin(%newHeading) * %chunkLength;
	%newWidth = mClampF(%prev.width + IDRMath::randRange(-$IDR::WidthMaxNodeDelta, $IDR::WidthMaxNodeDelta), $IDR::MinWidth, $IDR::MaxWidth);

	// obstaclesAllowed forced to 0 -- mid-approach edges never allow
	// obstacles either, matching the prototype's dataclass default.
	%newNode = IDRControlNode(IDRPathGenerator::allocControlId(), %newX, %newY, %newWidth, %prev.arclen + %chunkLength, 0);
	%this.chunksUntilTarget = %remaining - 1;
	%this.heading = %newHeading;
	return %newNode;
}

//-----------------------------------------------------------------------------
// Sampling into fine, renderable points -- notifies IDRPipeline::onNewSample
// directly (see this file's header comment) once per fine sample,
// synchronously, and does not retain any of them: the only consumer is the
// brick grid, exactly once, in the same tick they're produced (see the
// Stage 2 plan's leak-avoidance table for why retaining a Python-style
// samples list would be pure overhead here).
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

// Sample any trailing chunk that will never get a real "next" node for
// tangent context, because this chain is retiring now. advancesFrontier is
// always 0 here: this can produce samples briefly ahead of the true
// generation frontier (it doesn't wait a chunk like trySample does), which
// must never fool the brick grid's classify-lag frontier tracking.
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
		%p3 = %p2;  // no real next point -- flatten the exit tangent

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

	// Brackets this segment's samples, so the pipeline can group them into
	// one track section (checkpoint volume, brick work token).
	IDRPipeline::onSegmentBegin(%this, %p1, %p2);

	for (%k = 1; %k <= %n; %k++)
	{
		%t = %k / %n;
		%pt = IDRMath::centripetalEval(%p0.x, %p0.y, %p1.x, %p1.y, %p2.x, %p2.y, %p3.x, %p3.y, %t0, %t1, %t2, %t3, %t);
		%x = getWord(%pt, 0);
		%y = getWord(%pt, 1);

		%ta = getMax(0.0, %t - %headingEps);
		%tb = getMin(1.0, %t + %headingEps);
		%pa = IDRMath::centripetalEval(%p0.x, %p0.y, %p1.x, %p1.y, %p2.x, %p2.y, %p3.x, %p3.y, %t0, %t1, %t2, %t3, %ta);
		%pb = IDRMath::centripetalEval(%p0.x, %p0.y, %p1.x, %p1.y, %p2.x, %p2.y, %p3.x, %p3.y, %t0, %t1, %t2, %t3, %tb);
		%xa = getWord(%pa, 0); %ya = getWord(%pa, 1);
		%xb = getWord(%pb, 0); %yb = getWord(%pb, 1);

		if (%xb != %xa || %yb != %ya)
			%heading = mAtan(%yb - %ya, %xb - %xa);
		else
			%heading = %this.heading;

		%width = %p1.width + (%p2.width - %p1.width) * IDRMath::smoothstep(%t);
		%arclen = %p1.arclen + (%p2.arclen - %p1.arclen) * %t;
		%this.lastSampleArclen = %arclen;

		// %p2.obstacleHandle is passed straight through since it's already
		// in hand here -- this is what lets brick_grid.cs tag a cell
		// without needing any separate "obstacle_at(branch,edge)" query API
		// the way the prototype's ObstacleGenerator exposes one.
		IDRPipeline::onNewSample(%this.branchId, %edgeId, %arclen, %x, %y, %heading, %width, %advancesFrontier, %p2.obstacleHandle);
	}

	IDRPipeline::onSegmentEnd(%this, %p1, %p2);
}

// Drop control nodes no longer needed for future tangent lookups (clears
// window membership only -- never deletes the node objects themselves,
// which the placed-node window still owns and will free later via
// prune()).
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
// Pruning -- the only place a control node object is actually deleted.
//-----------------------------------------------------------------------------

function IDRChain::prune(%this, %cutoff)
{
	while (%this.placedHead < %this.placedTail)
	{
		%oldest = %this.placedArr[%this.placedHead];
		if (%oldest.arclen >= %cutoff)
			break;
		IDRPipeline::onNodeRemoved(%this, %oldest);  // its section is gone -- e.g. delete its checkpoint
		%oldest.delete();
		%this.placedArr[%this.placedHead] = "";
		%this.placedHead++;
	}
}
