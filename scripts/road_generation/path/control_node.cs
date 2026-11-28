//-----------------------------------------------------------------------------
// IDRControlNode -- a sparse road waypoint. Curves are fit through
// consecutive control nodes (see chain.cs). Plain data object, no methods --
// direct port of prototype/road_gen.py's ControlNode dataclass.
//
// Fields:
//   id                unique control-node id, unique across every chain
//   x, y              world position
//   width             road width at this node
//   arclen            this chain's own cumulative arc length at this node
//   obstaclesAllowed  0/1 -- false for a node created while a fork is
//                     diverging/converging. Only obstacle_generator.cs reads
//                     this; the path generator itself never acts on it.
//   obstacleType      "" or the rolled obstacle type name for the edge
//                     ending at this node (set by obstacle_generator.cs).
//                     Storing this directly on the node -- instead of a
//                     separate per-chain "by edge id" lookup table, as the
//                     Python prototype does -- ties its lifetime to the
//                     node's own prune cycle, fixing a real unbounded leak
//                     present in the prototype (its by_edge_id dict is never
//                     pruned for the main chain over the life of the race).
//   obstacleHandle    0, or the IDRObstacle instance object id for that edge.
//   sectionId         the generator iteration that made this node (set by
//                     IDRPathGenerator::tick). "" for the start node and its
//                     synthetic prior node. The edge ending here belongs to
//                     that track section.
//   checkpoint        the IDRCheckpoint for the edge ending here, once it is
//                     sampled (set by generation_loop.cs). Deleted with the
//                     node, in IDRChain::prune.
//-----------------------------------------------------------------------------

function IDRControlNode(%id, %x, %y, %width, %arclen, %obstaclesAllowed)
{
	return new ScriptObject()
	{
		class = "IDRControlNode";
		nodeId = %id;
		x = %x;
		y = %y;
		width = %width;
		arclen = %arclen;
		obstaclesAllowed = %obstaclesAllowed;
		obstacleType = "";
		obstacleHandle = 0;
	};
}
