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
	%twoPi = 2.0 * $pi;
	%shifted = %angle + $pi;
	%wrapped = %shifted - %twoPi * mFloor(%shifted / %twoPi);
	return %wrapped - $pi;
}

// Plain two-value min/max -- used instead of an assumed-present engine
// builtin (getMin/getMax aren't confirmed in any reference material for
// this Blockland version), implemented with the ternary operator, which
// real add-on scripts do confirm works (e.g. `%x $= "a" ? 1 : 2`).
function IDRMath::min(%a, %b)
{
	return %a < %b ? %a : %b;
}

function IDRMath::max(%a, %b)
{
	return %a > %b ? %a : %b;
}

function IDRMath::smoothstep(%t)
{
	return %t * %t * (3.0 - 2.0 * %t);
}

function IDRMath::hypot(%dx, %dy)
{
	return mSqrt(%dx * %dx + %dy * %dy);
}

// atan2(y, x) -- deliberately NOT built on the engine's native mAtan(), whose
// exact argument order/convention isn't documented anywhere in this project's
// reference material and couldn't be confirmed from real add-on usage. This
// formulation only needs the unambiguous single-argument mACos() (confirmed
// via real usage: mRadToDeg(mACos(vectorDot(...))) in Blockland Archive/
// Add-ons/Pre-v9/Bots/AddOn_SpaceBots.cs) plus mSqrt, so it can't be wrong
// about argument order. Returns radians in (-pi, pi].
function IDRMath::atan2(%y, %x)
{
	%len = mSqrt(%x * %x + %y * %y);
	if (%len < 0.000001)
		return 0.0;
	%cosA = mClampF(%x / %len, -1.0, 1.0);
	%angle = mACos(%cosA);
	if (%y < 0.0)
		%angle = -%angle;
	return %angle;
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
// Alpha is fixed at 0.5 (centripetal, by definition of this technique -- see
// $IDR::CatmullRomAlpha in config.cs), so dist^alpha is just sqrt(dist);
// this intentionally does not call a generic power function.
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
	%dist = IDRMath::hypot(%bx - %ax, %by - %ay);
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
