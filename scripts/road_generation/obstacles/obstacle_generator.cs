//-----------------------------------------------------------------------------
// IDRObstacleGen -- stage 2: decides which control-node edges get occupied
// by an obstacle. Direct port of prototype/obstacle_gen.py's
// ObstacleGenerator/_ChainObstacles, simplified by this port's architecture:
// considerEdge() is called exactly once per edge, synchronously, straight
// from IDRPipeline::onNewEdge (see generation_loop.cs), itself called
// directly by literal name from IDRChain::extendChunk() -- there is no
// per-tick batch
// pass over "every new control node since last seen", so no per-branch
// "last seen id" bookkeeping is needed at all (the prototype's
// ObstacleGenerator._last_seen_id dict has no equivalent here).
//
// Cooldown/pending-run state lives directly on the IDRChain object (see
// chain.cs's reserved fields) rather than a separate per-branch dict, so it
// is freed automatically when a chain is deleted on branch retirement.
// Per-edge results are written directly onto the IDRControlNode itself
// (obstacleType/obstacleHandle) rather than a separate "by edge id" lookup
// table -- see control_node.cs for why this specifically fixes a real
// unbounded leak present in the prototype (its by_edge_id dict is never
// pruned for the main chain over the life of the race).
//
// This file never references brick_grid.cs or brick_spawner.cs -- it only
// ever touches the IDRChain/IDRControlNode handles it's given, and creates
// IDRObstacle instances via obstacle_base.cs's generic constructor.
//-----------------------------------------------------------------------------

// Called once per new control-node edge (see IDRPipeline::onNewEdge).
function IDRObstacleGen::considerEdge(%chain, %node)
{
	// Lazy per-chain init -- keeps chain.cs itself obstacle-agnostic (it
	// only reserves the field; this file owns what it means). -1 is the
	// "not yet initialized" sentinel set by IDRChain's constructor.
	if (%chain.obstacleCooldown < 0.0)
		%chain.obstacleCooldown = IDRMath::randRange(0.0, $IDR::Obstacle::CooldownEdges);

	if (%chain.pendingObstacleHandle)
	{
		%obstacle = %chain.pendingObstacleHandle;
		%node.obstacleType = %obstacle.typeName;
		%node.obstacleHandle = %obstacle;
		%chain.pendingEdgesPlaced++;
		if (%chain.pendingEdgesPlaced >= %obstacle.sections)
		{
			%chain.pendingObstacleHandle = 0;
			%chain.pendingEdgesPlaced = 0;
			%chain.obstacleCooldown = $IDR::Obstacle::CooldownEdges;
		}
		return;
	}

	if (!%node.obstaclesAllowed)
		return;

	if (%chain.obstacleCooldown > 0)
	{
		%chain.obstacleCooldown--;
		return;
	}

	%typeName = IDRObstacleGen::rollType();
	if (%typeName $= "")
		return;  // no obstacle this edge -- most edges take this path

	%sections = getRandom($IDR::Obstacle::MinSections[%typeName], $IDR::Obstacle::MaxSections[%typeName]);
	%obstacle = IDRObstacle::create(%typeName, %sections);
	%node.obstacleType = %typeName;
	%node.obstacleHandle = %obstacle;

	if (%sections <= 1)
		%chain.obstacleCooldown = $IDR::Obstacle::CooldownEdges;
	else
	{
		%chain.pendingObstacleHandle = %obstacle;
		%chain.pendingEdgesPlaced = 1;  // the edge it was rolled on already counts as one
	}
}

// Single shared dice throw against the ordered, weighted obstacle registry
// (config.cs's $IDR::Obstacle::Types) -- first type whose cumulative chance
// threshold exceeds the roll wins. Returns "" for "no obstacle" (the common
// case: chances sum to comfortably less than 1).
function IDRObstacleGen::rollType()
{
	%roll = getRandom();
	%threshold = 0.0;
	%count = getFieldCount($IDR::Obstacle::Types);
	for (%i = 0; %i < %count; %i++)
	{
		%typeName = getField($IDR::Obstacle::Types, %i);
		%threshold += $IDR::Obstacle::Chance[%typeName];
		if (%roll >= %threshold)
			continue;
		return %typeName;
	}
	return "";
}
