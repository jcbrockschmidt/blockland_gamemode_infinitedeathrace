//-----------------------------------------------------------------------------
// IDRObstacleGen: the obstacle part of the road pipeline. It decides which
// control node edges get an obstacle.
// A direct port of ObstacleGenerator and _ChainObstacles in
// prototype/obstacle_gen.py. The architecture of this port makes it simpler.
// IDRPipeline::onNewEdge (see generation_loop.cs) calls considerEdge() exactly
// once for each edge, synchronously. IDRChain::extendChunk() calls onNewEdge
// directly by its literal name. No pass on each tick reads "every new control
// node since the last one seen". Thus, a "last seen id" record for each branch
// is not necessary (this port has no equivalent of the
// ObstacleGenerator._last_seen_id dict in the prototype).
//
// The IDRChain object directly holds the state of the cooldown and the pending
// run (see the reserved fields in chain.cs). There is no separate dict for
// each branch. Thus, the deletion of a chain at branch retirement
// automatically frees it. The code writes the result for each edge directly
// onto the IDRControlNode (obstacleType/obstacleHandle), not into a separate
// "by edge id" table. This fixes a real, unlimited leak in the prototype: the
// prototype never prunes the by_edge_id dict of the main chain during the race
// (see control_node.cs).
//
// This file never references brick_grid.cs or brick_spawner.cs. It only uses
// the IDRChain and IDRControlNode handles that it receives. It makes
// IDRObstacle instances with the generic constructor in obstacle_base.cs.
//
// An obstacle run covers 1 or more edges. Usually, the full run is one instance.
// For a type with $IDR::Obstacle::PerSection = 1, each edge of the run is its
// own instance of 1 section.
//-----------------------------------------------------------------------------

// IDRPipeline::onNewEdge calls this once for each new control node edge.
function IDRObstacleGen::considerEdge(%chain, %node)
{
	// Initialize each chain only on its first use. Thus, chain.cs does not
	// depend on obstacles (it only reserves the field, and this file defines
	// its meaning). The IDRChain constructor sets -1, which means "not yet
	// initialized". Compare with exactly -1. A fractional cooldown counts down
	// to a value between -1 and 0, and that value is not the marker.
	if (%chain.obstacleCooldown == -1)
		%chain.obstacleCooldown = IDRMath::randRange(0.0, $IDR::Obstacle::CooldownEdges);

	// A run that started before a fork continues onto the split road, but not
	// for a type with StopsAtFork. Its run ends here.
	if (%chain.pendingType !$= "" && !%node.obstaclesAllowed && $IDR::Obstacle::StopsAtFork[%chain.pendingType])
		IDRObstacleGen::endRun(%chain);

	if (%chain.pendingType !$= "")
	{
		if ($IDR::Obstacle::PerSection[%chain.pendingType])
			%obstacle = IDRObstacle(%chain.pendingType, 1);
		else
			%obstacle = %chain.pendingObstacleHandle;
		%node.obstacleType = %chain.pendingType;
		%node.obstacleHandle = %obstacle;
		%chain.pendingEdgesPlaced++;
		if (%chain.pendingEdgesPlaced >= %chain.pendingSections)
			IDRObstacleGen::endRun(%chain);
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
		return;  // no obstacle on this edge: most edges take this path

	%sections = getRandom($IDR::Obstacle::MinSections[%typeName], $IDR::Obstacle::MaxSections[%typeName]);
	%obstacle = IDRObstacle(%typeName, $IDR::Obstacle::PerSection[%typeName] ? 1 : %sections);
	%node.obstacleType = %typeName;
	%node.obstacleHandle = %obstacle;

	if (%sections <= 1)
		%chain.obstacleCooldown = $IDR::Obstacle::CooldownEdges;
	else
	{
		%chain.pendingType = %typeName;
		%chain.pendingSections = %sections;
		%chain.pendingObstacleHandle = %obstacle;  // not used for a PerSection type
		%chain.pendingEdgesPlaced = 1;  // the edge of the roll already counts as one
	}
}

// Ends the pending run of a chain and starts the cooldown.
function IDRObstacleGen::endRun(%chain)
{
	%chain.pendingType = "";
	%chain.pendingObstacleHandle = 0;
	%chain.pendingEdgesPlaced = 0;
	%chain.obstacleCooldown = $IDR::Obstacle::CooldownEdges;
}

// One shared random roll against the ordered, weighted obstacle registry
// ($IDR::Obstacle::Types in config/obstacles.cs). The first type whose cumulative chance
// threshold is more than the roll wins. Returns "" for "no obstacle". This is
// the usual result, because the sum of the chances is well below 1.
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
