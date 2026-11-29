//-----------------------------------------------------------------------------
// Behavior of the Ramp obstacle: one large jump ramp on top of the road.
//
// The obstacle covers one section and plants one brick
// ($IDR::Brick::ObstacleRampDatablock). It has the print and the color of a gap
// ramp.
//
// The ramp is on the centerline of the road, as near to the middle of the section
// as possible. It climbs in the direction of travel. A brick can only turn in 90
// degree steps, so it climbs toward the grid axis that is nearest to the
// direction of the road at its center (at most 45 degrees away).
//
// One support rule applies:
//   - Each grid cell that the bounding box of the ramp touches must hold a spawned
//     "square" road brick of this obstacle. Thus, no part of the ramp hangs over
//     a gap, the road edge, a wedge corner or a hole.
// If the middle does not obey this rule, the code tries the other centerline
// samples, from the nearest to the farthest. If none obeys it, the section gets
// no ramp.
//
// The ramp does not hold its road cells ($IDR::Obstacle::ModifiesBricks["Ramp"]
// = 0), the same as Bumps (see obstacle_bumps.cs). Thus, it goes on top of real
// bricks.
//
// Each road brick under the ramp records it (see IDRBrickSpawner::attachOnTop).
// When the code deletes one of these road bricks, it also deletes the ramp. Thus,
// the ramp never floats.
//
// These are plain global functions. For the reason, see obstacle_base.cs. This
// file uses the grid only through its public interface (BrickGrid::shapeOf,
// BrickGrid::spawnedBrickAt).
//-----------------------------------------------------------------------------

// The constants (the ObstacleRamp and Ramp brick values) are in config/bricks.cs.

function IDRObstacleModifyBricks_Ramp(%obstacle, %cellSet)
{
	%count = %obstacle.sampleCount + 0;
	if (%count == 0)
		return;

	%minArclen = getWord(%obstacle.sample[0], 0);
	%maxArclen = %minArclen;
	for (%i = 1; %i < %count; %i++)
	{
		%arclen = getWord(%obstacle.sample[%i], 0);
		%minArclen = getMin(%minArclen, %arclen);
		%maxArclen = getMax(%maxArclen, %arclen);
	}
	%middle = (%minArclen + %maxArclen) / 2.0;

	for (%t = 1; %t <= %count; %t++)
	{
		// The untried sample that is nearest to the middle of the section.
		%best = -1;
		for (%i = 0; %i < %count; %i++)
		{
			if (%tried[%i])
				continue;
			%dist = mAbs(getWord(%obstacle.sample[%i], 0) - %middle);
			if (%best < 0 || %dist < %bestDist)
			{
				%best = %i;
				%bestDist = %dist;
			}
		}
		%tried[%best] = 1;

		%sample = %obstacle.sample[%best];
		%px = IDRMath::snap(getWord(%sample, 1), $IDR::Obstacle::PositionStep);
		%py = IDRMath::snap(getWord(%sample, 2), $IDR::Obstacle::PositionStep);
		if (!IDRRamp_isSupported(%obstacle, %px, %py))
			continue;
		%heading = getWord(%sample, 3);
		%ramp = IDRRamp_spawn(%px, %py, IDRRamp_angleID(%heading));
		if (isObject(%ramp))
		{
			echo("Infinite Deathrace: ramp placed at" SPC %px SPC %py SPC "heading=" @ %heading SPC "angleID=" @ %ramp.getAngleID() SPC "fromMiddle=" @ %bestDist SPC "try=" @ %t);
			return;
		}
	}
	echo("Infinite Deathrace: ramp skipped, no supported position (samples=" @ %count @ ")");
}

// The angleID of a ramp that climbs toward the grid axis nearest to %heading
// (radians from +X).
function IDRRamp_angleID(%heading)
{
	%dx = mCos(%heading);
	%dy = mSin(%heading);
	if (mAbs(%dx) > mAbs(%dy))
		%axis = (%dx > 0) ? "+X" : "-X";
	else
		%axis = (%dy > 0) ? "+Y" : "-Y";
	return $IDR::Brick::RampClimbAngleID[%axis];
}

// True if every cell that the bounding box of a ramp at (%px, %py) touches is a
// spawned, square road brick of %obstacle.
function IDRRamp_isSupported(%obstacle, %px, %py)
{
	// The box with the tolerance added: a cell that the ramp possibly touches
	// must also give support.
	%reach = $IDR::Grid::ObstacleRampWidth / 2.0 + $IDR::Obstacle::Epsilon;
	%size = $IDR::Grid::BrickSize;
	%gx0 = mFloor((%px - %reach) / %size);
	%gx1 = mFloor((%px + %reach) / %size);
	%gy0 = mFloor((%py - %reach) / %size);
	%gy1 = mFloor((%py + %reach) / %size);

	for (%gx = %gx0; %gx <= %gx1; %gx++)
	{
		for (%gy = %gy0; %gy <= %gy1; %gy++)
		{
			%brick = BrickGrid::spawnedBrickAt(%gx, %gy);
			if (!isObject(%brick) || %brick.obstacleHandle != %obstacle)
				return false;
			if (BrickGrid::shapeOf(%gx, %gy) !$= "square")
				return false;
		}
	}
	return true;
}

// Plants the ramp with its center at (%px, %py) and rotation %angleID, and
// attaches it to every road brick under it. Returns the ramp brick, or 0 if the
// plant failed.
function IDRRamp_spawn(%px, %py, %angleID)
{
	%position = %px SPC %py SPC $IDR::Grid::ObstacleRampZ;
	%ramp = IDRBrickSpawner::plantBrick($IDR::Brick::ObstacleRampDatablock, %position,
		%angleID, $IDR::Brick::RampColorID, $IDR::Brick::RampPrintName);
	if (!isObject(%ramp))
		return 0;
	// The support test is only correct for the real position. If the engine moved
	// the brick, remove it.
	if (vectorDist(%ramp.getPosition(), %position) > $IDR::Obstacle::Epsilon)
	{
		error("IDRRamp_spawn: engine moved a ramp from" SPC %position SPC "to" SPC %ramp.getPosition());
		%ramp.delete();
		return 0;
	}
	// Keeps spawn points clear (see IDRObstacle_isNear).
	%ramp.footprintHalf = $IDR::Grid::ObstacleRampWidth / 2.0;
	%ramp.cx = %px;
	%ramp.cy = %py;

	// Attach the ramp to each road brick under it. The same cells as in
	// IDRRamp_isSupported.
	%reach = $IDR::Grid::ObstacleRampWidth / 2.0 + $IDR::Obstacle::Epsilon;
	%size = $IDR::Grid::BrickSize;
	%gx0 = mFloor((%px - %reach) / %size);
	%gx1 = mFloor((%px + %reach) / %size);
	%gy0 = mFloor((%py - %reach) / %size);
	%gy1 = mFloor((%py + %reach) / %size);
	for (%gx = %gx0; %gx <= %gx1; %gx++)
		for (%gy = %gy0; %gy <= %gy1; %gy++)
			IDRBrickSpawner::attachOnTop(BrickGrid::spawnedBrickAt(%gx, %gy), %ramp);

	return %ramp;
}
