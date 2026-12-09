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

// Returns "x y heading width" of the road centerline at %arclen of the main
// chain, limited to the placed road. Between two nodes, the spline parameter is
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
	%p1 = %main.placedAt(%i);
	%p2 = %main.placedAt(%i + 1);
	%t = 0;
	if (%p2.arclen > %p1.arclen)
		%t = mClampF((%arclen - %p1.arclen) / (%p2.arclen - %p1.arclen), 0, 1);
	return IDRRoad::segmentPose(%i, %t) SPC (%p1.width + (%p2.width - %p1.width) * %t);
}

// Returns the ABSOLUTE index (IDRChain::placedAtIndex) of the first placed node of
// the main chain that is ahead of %arclen: the end of the segment that holds
// %arclen. Returns placedEndIndex() if no node is ahead.
function IDRRoad::nodeAfter(%arclen)
{
	%main = $IDR::Road::Main;
	%end = %main.placedEndIndex();
	for (%index = %main.placedFirstIndex(); %index < %end; %index++)
	{
		if (%main.placedAtIndex(%index).arclen > %arclen)
			break;
	}
	return %index;
}

// Returns "arclen lateral heading" of the point (%x, %y) relative to the
// centerline of the main chain (a positive lateral is to the left). Returns
// "none" if the point is more than $IDR::Road::OffRoadMargin outside the main
// road, or if the chain has less than two nodes.
function IDRRoad::project(%x, %y)
{
	%main = $IDR::Road::Main;
	%count = %main.placedCount();
	// The nearest chord between two nodes.
	%best = -1;
	for (%i = 0; %i < %count - 1; %i++)
	{
		%p1 = %main.placedAt(%i);
		%p2 = %main.placedAt(%i + 1);
		%cx = %p2.x - %p1.x;
		%cy = %p2.y - %p1.y;
		%len2 = %cx * %cx + %cy * %cy;
		if (%len2 <= 0)
			continue;
		%f = mClampF(((%x - %p1.x) * %cx + (%y - %p1.y) * %cy) / %len2, 0, 1);
		%ex = %p1.x + %cx * %f - %x;
		%ey = %p1.y + %cy * %f - %y;
		%dist2 = %ex * %ex + %ey * %ey;
		if (%best < 0 || %dist2 < %bestDist2)
		{
			%best = %i;
			%bestDist2 = %dist2;
			%t = %f;
		}
	}
	if (%best < 0)
		return "none";

	// Move along the curve toward the point.
	%p1 = %main.placedAt(%best);
	%p2 = %main.placedAt(%best + 1);
	%length = getMax(1, %p2.arclen - %p1.arclen);
	for (%n = 0; %n < 2; %n++)
	{
		%pose = IDRRoad::segmentPose(%best, %t);
		%heading = getWord(%pose, 2);
		%ahead = (%x - getWord(%pose, 0)) * mCos(%heading) + (%y - getWord(%pose, 1)) * mSin(%heading);
		%t = mClampF(%t + %ahead / %length, 0, 1);
	}
	%pose = IDRRoad::segmentPose(%best, %t);
	%heading = getWord(%pose, 2);
	%lateral = (%y - getWord(%pose, 1)) * mCos(%heading) - (%x - getWord(%pose, 0)) * mSin(%heading);
	%width = %p1.width + (%p2.width - %p1.width) * %t;
	if (mAbs(%lateral) > %width / 2.0 + $IDR::Road::OffRoadMargin)
		return "none";
	return (%p1.arclen + (%p2.arclen - %p1.arclen) * %t) SPC %lateral SPC %heading;
}
