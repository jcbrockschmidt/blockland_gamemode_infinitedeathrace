//-----------------------------------------------------------------------------
// IDRRoad: read-only queries of the main road ($IDR::Road::Main), for the code
// that puts players, bots and cameras on it.
//
// An index here is RELATIVE to the oldest placed node of the main chain
// (IDRChain::placedAt): index 0 is the oldest node. The bots keep ABSOLUTE
// indices (IDRChain::placedAtIndex). Relative = absolute - placedFirstIndex().
//
// The curve between two nodes is the same centripetal Catmull-Rom spline as in
// IDRChain::sampleSegment. If an outer neighbor node is missing, the end point
// of the segment replaces it, as in IDRChain::trySample and finalizeSampling.
//-----------------------------------------------------------------------------

// Returns true when the road has bricks that can hold a player.
function IDRRoad::isTrackReady()
{
	if (!isObject($IDR::Road::Main) || $IDR::Road::Main.placedCount() == 0)
		return false;
	return isObject($IDR::Grid::BrickSet) && $IDR::Grid::BrickSet.getCount() > 0;
}

// Returns "x y heading" of the road centerline at spline parameter %t (0 to 1) of
// the segment [node %i1, node %i1 + 1] of the main chain. Both nodes must exist.
// The heading is in radians from +X (the same convention as the headings of the
// path generator). It is the direction from %t to a point TangentStep farther.
// At the end of the segment, it is the direction of the last step.
function IDRRoad::segmentPose(%i1, %t)
{
	%main = $IDR::Road::Main;
	%count = %main.placedCount();
	%ta = getMin(%t, 1.0 - $IDR::Spawn::TangentStep);
	%tb = %ta + $IDR::Spawn::TangentStep;
	%p1 = %main.placedAt(%i1);
	%p2 = %main.placedAt(%i1 + 1);
	%p0 = (%i1 > 0) ? %main.placedAt(%i1 - 1) : %p1;
	%p3 = (%i1 + 2 < %count) ? %main.placedAt(%i1 + 2) : %p2;

	%knots = IDRMath::centripetalKnots(%p0.x, %p0.y, %p1.x, %p1.y, %p2.x, %p2.y, %p3.x, %p3.y);
	%t0 = getWord(%knots, 0);
	%t1 = getWord(%knots, 1);
	%t2 = getWord(%knots, 2);
	%t3 = getWord(%knots, 3);
	// Relative to p1, for precision (see IDRMath::centripetalEvalRel).
	%pa = IDRMath::centripetalEvalRel(%p0.x, %p0.y, %p1.x, %p1.y, %p2.x, %p2.y, %p3.x, %p3.y, %t0, %t1, %t2, %t3, %ta);
	%pb = IDRMath::centripetalEvalRel(%p0.x, %p0.y, %p1.x, %p1.y, %p2.x, %p2.y, %p3.x, %p3.y, %t0, %t1, %t2, %t3, %tb);
	%dx = getWord(%pb, 0) - getWord(%pa, 0);
	%dy = getWord(%pb, 1) - getWord(%pa, 1);
	if (%dx == 0 && %dy == 0)
		%heading = mAtan(%p2.y - %p1.y, %p2.x - %p1.x);  // degenerate case: use the chord instead
	else
		%heading = mAtan(%dy, %dx);

	%point = %pa;
	if (%ta != %t)
		%point = IDRMath::centripetalEvalRel(%p0.x, %p0.y, %p1.x, %p1.y, %p2.x, %p2.y, %p3.x, %p3.y, %t0, %t1, %t2, %t3, %t);
	return (%p1.x + getWord(%point, 0)) SPC (%p1.y + getWord(%point, 1)) SPC %heading;
}

// Returns the direction of travel at placed node %index of the main chain, in
// radians from +X.
//
// The result is the tangent of the real road curve at the node. It is not the
// chord to the next node. Nodes are 30-70 units apart, so on a curve the chord
// can be far from the tangent. The node is the start (t = 0) of the segment
// [node, node+1]. For the newest node, it is the end (t = 1) of [node-1, node].
function IDRRoad::headingAt(%index)
{
	%count = $IDR::Road::Main.placedCount();
	if (%count < 2)
		return $IDR::NorthHeading;
	if (%index + 1 < %count)
		return getWord(IDRRoad::segmentPose(%index, 0.0), 2);
	return getWord(IDRRoad::segmentPose(%index - 1, 1.0), 2);
}

// Returns "x y heading" of the road centerline at %arclen of the main chain,
// limited to the placed road. Between two nodes, the spline parameter is
// proportional to the arclen. Returns "" if the chain has less than two nodes.
function IDRRoad::pose(%arclen)
{
	%main = $IDR::Road::Main;
	if (!isObject(%main) || %main.placedCount() < 2)
		return "";
	%count = %main.placedCount();
	for (%i = 0; %i < %count - 2; %i++)
	{
		if (%main.placedAt(%i + 1).arclen > %arclen)
			break;
	}
	%a = %main.placedAt(%i).arclen;
	%b = %main.placedAt(%i + 1).arclen;
	%t = 0;
	if (%b > %a)
		%t = mClampF((%arclen - %a) / (%b - %a), 0, 1);
	return IDRRoad::segmentPose(%i, %t);
}

// Returns the index of the placed node of the main chain whose arclen is nearest
// to %arclen. The chain must have a placed node.
function IDRRoad::nearestNode(%arclen)
{
	%main = $IDR::Road::Main;
	%count = %main.placedCount();
	%best = 0;
	%bestDist = -1;
	for (%i = 0; %i < %count; %i++)
	{
		%dist = mAbs(%main.placedAt(%i).arclen - %arclen);
		if (%bestDist < 0 || %dist < %bestDist)
		{
			%best = %i;
			%bestDist = %dist;
		}
	}
	return %best;
}
