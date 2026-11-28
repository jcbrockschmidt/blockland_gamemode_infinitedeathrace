//-----------------------------------------------------------------------------
// IDRMath -- pure math helpers shared by the road/obstacle/brick pipeline.
// No state, no dependency on anything else in this add-on.
//-----------------------------------------------------------------------------

// Wrap to (-pi, pi] so heading differences take the short way around.
// TorqueScript's "%" operator is not reliably a floored floating-point
// modulo across engine builds, so this is done by hand instead of porting
// Python's "(angle + pi) % (2*pi) - pi" literally.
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

// Uniform random float in [%min, %max). getRandom() with no arguments
// returns a float in [0.0, 1.0) -- getRandom(%min,%max) returns a random
// INTEGER instead, which is why this helper exists rather than calling that
// directly for continuous ranges like chunk length/turn/width deltas.
function IDRMath::randRange(%min, %max)
{
	return %min + (getRandom() * (%max - %min));
}

// A point offset laterally (perpendicular to heading) from (x,y) -- positive
// offset is to the left of travel. Shared primitive behind both a sample's
// road edges (offset = +-width/2) and marching across its width to
// rasterize it onto the brick grid.
function IDRMath::pointAtOffset(%x, %y, %heading, %offset)
{
	%px = -mSin(%heading);
	%py = mCos(%heading);
	return (%x + %px * %offset) SPC (%y + %py * %offset);
}

//-----------------------------------------------------------------------------
// Centripetal Catmull-Rom spline (alpha = 0.5) -- gives smooth, flowing
// curves through a sequence of independently-chosen control points with no
// extra tangent bookkeeping. Centripetal (not uniform) parameterization is
// required to avoid cusps/self-intersections within a single segment when
// the four control points aren't evenly spaced/direction-consistent -- see
// prototype/road_gen.py's comment above CATMULL_ROM_ALPHA for why.
//-----------------------------------------------------------------------------

// Knot spacing for one segment's 4 control points. Returns "t0 t1 t2 t3".
// Alpha is fixed at 0.5 (centripetal, by definition of this technique), so
// dist^alpha is just sqrt(dist); this intentionally does not call a generic
// power function.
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

// Point at local parameter %t in [0,1] along the segment between p1 and p2,
// using p0/p3 as neighboring control points for tangent context. %t0..%t3
// come from centripetalKnots() for this same 4-point segment. Returns "x y".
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

function IDRMath::_lerp2(%ax, %ay, %bx, %by, %ta, %tb, %tt)
{
	if (%tb == %ta)
		%f = 0.0;
	else
		%f = (%tt - %ta) / (%tb - %ta);
	return (%ax + (%bx - %ax) * %f) SPC (%ay + (%by - %ay) * %f);
}
