//-----------------------------------------------------------------------------
// IDRMath: pure math helpers that the road, obstacle, and brick pipeline share,
// and a number check for typed values. It has no state and depends on nothing
// else in this add-on.
//-----------------------------------------------------------------------------

// Wraps an angle to (-pi, pi], so that heading differences take the short way
// around. The "%" operator of TorqueScript is not reliably a floored
// floating-point modulo in all engine builds. Thus, this code does the
// calculation manually and does not copy the Python expression
// "(angle + pi) % (2*pi) - pi" literally.
function IDRMath::wrapAngle(%angle)
{
	%shifted = %angle + $pi;
	%wrapped = %shifted - $m2pi * mFloor(%shifted / $m2pi);
	return %wrapped - $pi;
}

function IDRMath::smoothstep(%t)
{
	return %t * %t * (3.0 - 2.0 * %t);
}

// Returns a uniform random float in [%min, %max). getRandom() with no arguments
// returns a float in [0.0, 1.0). getRandom(%min,%max) returns a random INTEGER
// instead. For this reason, use this helper for continuous ranges, such as the
// chunk length and the turn and width changes.
function IDRMath::randRange(%min, %max)
{
	return %min + (getRandom() * (%max - %min));
}

// Returns true if %text is a whole number of 0 or more (digits only).
function IDRMath::isWholeNumber(%text)
{
	return %text !$= "" && stripChars(%text, "0123456789") $= "";
}

// Returns the multiple of %step that is nearest to %v.
function IDRMath::snap(%v, %step)
{
	return mFloor(%v / %step + 0.5) * %step;
}

// Returns the offset of step %k (0, 1, 2 ...) of a search outward from a center
// index: 0, +1, -1, +2, -2 ...
function IDRMath::outwardStep(%k)
{
	%step = mCeil(%k / 2);
	if (%k % 2 == 0)
		%step = -%step;
	return %step;
}

// Returns a point at a lateral offset (perpendicular to the heading) from
// (x,y). A positive offset is to the left of travel. Two tasks share this
// function. One finds the road edges of a sample (offset = +-width/2). The
// other steps across the sample width to rasterize it onto the brick grid.
function IDRMath::pointAtOffset(%x, %y, %heading, %offset)
{
	%px = -mSin(%heading);
	%py = mCos(%heading);
	return (%x + %px * %offset) SPC (%y + %py * %offset);
}

//-----------------------------------------------------------------------------
// Centripetal Catmull-Rom spline (alpha = 0.5). It gives smooth, continuous
// curves through a sequence of independently selected control points, with no
// extra tangent data. Centripetal (not uniform) parameterization is necessary.
// It prevents cusps and self-intersections in one segment when the four control
// points do not have equal spacing or a consistent direction. For the reason,
// see the comment above CATMULL_ROM_ALPHA in prototype/road_gen.py.
//-----------------------------------------------------------------------------

// Returns the knot values for the 4 control points of one segment, as
// "t0 t1 t2 t3". Alpha is always 0.5 (centripetal, by the definition of this
// technique). Thus, dist^alpha is only sqrt(dist), and the code intentionally
// does not call a general power function.
function IDRMath::centripetalKnots(%p0x, %p0y, %p1x, %p1y, %p2x, %p2y, %p3x, %p3y)
{
	%t0 = 0.0;
	%t1 = IDRMath::_knotStep(%t0, %p0x, %p0y, %p1x, %p1y);
	%t2 = IDRMath::_knotStep(%t1, %p1x, %p1y, %p2x, %p2y);
	%t3 = IDRMath::_knotStep(%t2, %p2x, %p2y, %p3x, %p3y);
	return %t0 SPC %t1 SPC %t2 SPC %t3;
}

function IDRMath::_knotStep(%prevT, %ax, %ay, %bx, %by)
{
	%dist = vectorDist(%ax SPC %ay, %bx SPC %by);
	if (%dist < 0.000001)
		%dist = 0.000001;
	return %prevT + mSqrt(%dist);
}

// Returns the point "x y" at local parameter %t in [0,1] on the segment between
// p1 and p2. p0 and p3 are the neighbor control points that give the tangent
// context. %t0..%t3 come from centripetalKnots() for the same 4-point segment.
function IDRMath::centripetalEval(%p0x, %p0y, %p1x, %p1y, %p2x, %p2y, %p3x, %p3y, %t0, %t1, %t2, %t3, %t)
{
	%tt = %t1 + %t * (%t2 - %t1);

	%a1 = IDRMath::_lerp2(%p0x, %p0y, %p1x, %p1y, %t0, %t1, %tt);
	%a2 = IDRMath::_lerp2(%p1x, %p1y, %p2x, %p2y, %t1, %t2, %tt);
	%a3 = IDRMath::_lerp2(%p2x, %p2y, %p3x, %p3y, %t2, %t3, %tt);

	%b1 = IDRMath::_lerp2(getWord(%a1, 0), getWord(%a1, 1), getWord(%a2, 0), getWord(%a2, 1), %t0, %t2, %tt);
	%b2 = IDRMath::_lerp2(getWord(%a2, 0), getWord(%a2, 1), getWord(%a3, 0), getWord(%a3, 1), %t1, %t3, %tt);

	return IDRMath::_lerp2(getWord(%b1, 0), getWord(%b1, 1), getWord(%b2, 0), getWord(%b2, 1), %t1, %t2, %tt);
}

// The same as centripetalEval, but the result is relative to p1: the caller
// adds p1 to get the world point. Use this to get a heading from two near
// points. TorqueScript keeps 6 significant digits for each value that it
// passes or returns. Far from the origin, a world coordinate keeps only 2
// decimals (more than 1000) or 1 decimal (more than 10000). Two world points
// about 0.05 units apart then gave heading errors of 5 to 54 degrees
// (measured 2026-11-29). This made holes in the road, and bites at its edges.
// Values relative to p1 stay small, so they keep their precision.
function IDRMath::centripetalEvalRel(%p0x, %p0y, %p1x, %p1y, %p2x, %p2y, %p3x, %p3y, %t0, %t1, %t2, %t3, %t)
{
	return IDRMath::centripetalEval(%p0x - %p1x, %p0y - %p1y, 0, 0, %p2x - %p1x, %p2y - %p1y,
		%p3x - %p1x, %p3y - %p1y, %t0, %t1, %t2, %t3, %t);
}

function IDRMath::_lerp2(%ax, %ay, %bx, %by, %ta, %tb, %tt)
{
	if (%tb == %ta)
		%f = 0.0;
	else
		%f = (%tt - %ta) / (%tb - %ta);
	return (%ax + (%bx - %ax) * %f) SPC (%ay + (%by - %ay) * %f);
}
