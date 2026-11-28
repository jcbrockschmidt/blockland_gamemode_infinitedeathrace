//-----------------------------------------------------------------------------
// IDRControlNode: a sparse road waypoint. The code fits curves through
// consecutive control nodes (see chain.cs). A plain data object with no
// methods. It is a direct port of the ControlNode dataclass in
// prototype/road_gen.py.
//
// Fields:
//   nodeId            Unique control node id, unique across all chains.
//   x, y              World position.
//   width             Road width at this node.
//   arclen            Cumulative arc length of this chain at this node.
//   obstaclesAllowed  0/1. False for a node that is made while a fork diverges
//                     or converges. Only obstacle_generator.cs reads it. The
//                     path generator never acts on it.
//   obstacleType      "", or the obstacle type name that the roll selected for
//                     the edge that ends at this node (set by
//                     obstacle_generator.cs). The node holds this value
//                     directly. The Python prototype uses a separate "by edge
//                     id" table for each chain instead. Here, the lifetime of
//                     the value is tied to the prune of the node. This fixes a
//                     real, unlimited leak in the prototype: the prototype
//                     never prunes the by_edge_id dict of the main chain during
//                     the race.
//   obstacleHandle    0, or the object id of the IDRObstacle instance for that
//                     edge.
//   sectionId         The generator iteration that made this node (set by
//                     IDRPathGenerator::tick). "" for the start node and its
//                     synthetic prior node. The edge that ends here belongs to
//                     that track section.
//   checkpoint        The IDRCheckpoint for the edge that ends here, after the
//                     edge is sampled (set by generation_loop.cs).
//                     IDRChain::prune deletes it with the node.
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
