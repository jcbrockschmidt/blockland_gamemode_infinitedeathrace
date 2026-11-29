//-----------------------------------------------------------------------------
// Behavior of the Bumps obstacle: small pyramids on top of the road.
//
// One bump is 4 "8x CornerA 1/4h" bricks ($IDR::Brick::BumpDatablock). Each of
// these bricks has a triangle floor (half of its square footprint) and its peak
// above one corner. The 4 bricks are the 4 quarters around the bump center, and
// each one has its peak at the center. Thus, together they make a pyramid. Its
// floor is a diamond: the points where |dx| + |dy| <= Q, where Q is the width of
// one quarter brick ($IDR::Grid::BumpQuarterSize, 4 units).
//
// The bump centers are random. They are not aligned with the grid. These rules
// apply to each bump:
//   - Support: each grid cell that the diamond floor touches must hold a
//     spawned "square" road brick of this obstacle. Thus, no point of a bump
//     floor hangs over a gap, the road edge, a wedge corner or a hole.
//   - Clearance: plant() compares bounding boxes. The bounding box of a bump is
//     a square of 2Q x 2Q. The boxes of two bumps must be at least
//     $IDR::Obstacle::Bumps::Spacing apart. No box can touch a cell with a gap
//     ramp.
//
// Bumps do not hold their road cells ($IDR::Obstacle::ModifiesBricks["Bumps"]
// = 0). Each cell spawns at its classification, as plain road does. When
// IDRObstacle::modifyBricks() calls this function, every cell of the obstacle
// is classified. Thus, every cell is spawned (or forgotten, if its plant
// failed). The bumps go on top of real bricks immediately.
//
// Each road brick under a bump records the bump (see
// IDRBrickSpawner::attachOnTop). When the code deletes one of these road bricks,
// it also deletes the full bump. Thus, a bump never floats.
//
// These are plain global functions. For the reason, see obstacle_base.cs. This
// file uses the grid only through its public interface (BrickGrid::shapeOf,
// BrickGrid::spawnedBrickAt).
//-----------------------------------------------------------------------------

// The constants (PerCell, TriesPerBump, Spacing, Quarters, the Bump* brick
// values, and the shared PositionStep and Epsilon) are in config/obstacles.cs
// and config/bricks.cs.

function IDRObstacleModifyBricks_Bumps(%obstacle, %cellSet)
{
	%count = %cellSet.getCount();
	if (%count == 0)
		return;

	%q = $IDR::Grid::BumpQuarterSize;
	%size = $IDR::Grid::BrickSize;

	%minGx = %cellSet.getObject(0).gx;
	%maxGx = %minGx;
	%minGy = %cellSet.getObject(0).gy;
	%maxGy = %minGy;
	for (%i = 1; %i < %count; %i++)
	{
		%c = %cellSet.getObject(%i);
		%minGx = getMin(%minGx, %c.gx);
		%maxGx = getMax(%maxGx, %c.gx);
		%minGy = getMin(%minGy, %c.gy);
		%maxGy = getMax(%maxGy, %c.gy);
	}
	// Bump centers stay at least Q inside the cells of the obstacle.
	%minX = %minGx * %size + %q;
	%maxX = (%maxGx + 1) * %size - %q;
	%minY = %minGy * %size + %q;
	%maxY = (%maxGy + 1) * %size - %q;
	if (%maxX < %minX || %maxY < %minY)
	{
		echo("Infinite Deathrace: bumps skipped, obstacle is too small (" @ %count SPC "cells)");
		return;
	}

	// The fraction of PerCell rounds up or down at random. Thus, also a small
	// obstacle can get a bump.
	%target = mFloor(%count * $IDR::Obstacle::Bumps::PerCell + getRandom());
	%tries = %target * $IDR::Obstacle::Bumps::TriesPerBump;

	%placed = 0;
	%rejectSupport = 0;
	%rejectClear = 0;
	%failed = 0;
	for (%t = 0; %t < %tries && %placed < %target; %t++)
	{
		%px = IDRMath::snap(%minX + getRandom() * (%maxX - %minX), $IDR::Obstacle::PositionStep);
		%py = IDRMath::snap(%minY + getRandom() * (%maxY - %minY), $IDR::Obstacle::PositionStep);

		if (!IDRBumps_isSupported(%obstacle, %px, %py))
		{
			%rejectSupport++;
			continue;
		}
		if (!IDRBumps_isClear(%px, %py))
		{
			%rejectClear++;
			continue;
		}
		if (IDRBumps_spawn(%px, %py))
			%placed++;
		else
			%failed++;
	}
	echo("Infinite Deathrace: bumps placed=" @ %placed SPC "target=" @ %target SPC "cells=" @ %count
		SPC "tries=" @ %t SPC "rejectSupport=" @ %rejectSupport SPC "rejectClear=" @ %rejectClear SPC "plantFailed=" @ %failed);
}

// Returns the L1 (|dx| + |dy|) distance from the point (%px, %py) to grid cell
// (%gx, %gy). The result is 0 if the point is in the cell.
function IDRBumps_cellDistL1(%px, %py, %gx, %gy)
{
	%size = $IDR::Grid::BrickSize;
	%x0 = %gx * %size;
	%y0 = %gy * %size;
	%dx = getMax(0, getMax(%x0 - %px, %px - (%x0 + %size)));
	%dy = getMax(0, getMax(%y0 - %py, %py - (%y0 + %size)));
	return %dx + %dy;
}

// True if every cell that the diamond floor of a bump at (%px, %py) touches is a
// spawned, square road brick of %obstacle.
function IDRBumps_isSupported(%obstacle, %px, %py)
{
	%q = $IDR::Grid::BumpQuarterSize;
	%eps = $IDR::Obstacle::Epsilon;
	%size = $IDR::Grid::BrickSize;
	%gx0 = mFloor((%px - %q - %eps) / %size);
	%gx1 = mFloor((%px + %q + %eps) / %size);
	%gy0 = mFloor((%py - %q - %eps) / %size);
	%gy1 = mFloor((%py + %q + %eps) / %size);

	for (%gx = %gx0; %gx <= %gx1; %gx++)
	{
		for (%gy = %gy0; %gy <= %gy1; %gy++)
		{
			if (IDRBumps_cellDistL1(%px, %py, %gx, %gy) >= %q + %eps)
				continue;  // the diamond floor does not touch this cell
			%brick = BrickGrid::spawnedBrickAt(%gx, %gy);
			if (!isObject(%brick) || %brick.obstacleHandle != %obstacle)
				return false;
			if (BrickGrid::shapeOf(%gx, %gy) !$= "square")
				return false;
		}
	}
	return true;
}

// True if the bounding box of a bump at (%px, %py) keeps the minimum spacing to
// every other bump and does not touch a ramp cell.
//
// Each bump is attached to the cell under its center (that cell always supports
// it). Thus, this function finds every bump that is near enough to matter in
// the cells around (%px, %py).
function IDRBumps_isClear(%px, %py)
{
	%q = $IDR::Grid::BumpQuarterSize;
	%eps = $IDR::Obstacle::Epsilon;
	%size = $IDR::Grid::BrickSize;
	%minDist = 2.0 * %q + $IDR::Obstacle::Bumps::Spacing;  // between two centers, on X or on Y

	// Cells under the bounding box of this bump: no ramp there.
	%gx0 = mFloor((%px - %q - %eps) / %size);
	%gx1 = mFloor((%px + %q + %eps) / %size);
	%gy0 = mFloor((%py - %q - %eps) / %size);
	%gy1 = mFloor((%py + %q + %eps) / %size);
	for (%gx = %gx0; %gx <= %gx1; %gx++)
		for (%gy = %gy0; %gy <= %gy1; %gy++)
			if (BrickGrid::shapeOf(%gx, %gy) $= "ramp")
				return false;

	// Cells that can hold the center of a bump that is too near.
	%reach = %minDist + %eps;
	%gx0 = mFloor((%px - %reach) / %size);
	%gx1 = mFloor((%px + %reach) / %size);
	%gy0 = mFloor((%py - %reach) / %size);
	%gy1 = mFloor((%py + %reach) / %size);
	for (%gx = %gx0; %gx <= %gx1; %gx++)
	{
		for (%gy = %gy0; %gy <= %gy1; %gy++)
		{
			%brick = BrickGrid::spawnedBrickAt(%gx, %gy);
			if (!isObject(%brick))
				continue;
			for (%i = 0; %i < %brick.onTopCount; %i++)
			{
				%bump = %brick.onTop[%i];
				if (!isObject(%bump) || %bump.class !$= "IDRBump")
					continue;
				if (mAbs(%bump.cx - %px) < %reach && mAbs(%bump.cy - %py) < %reach)
					return false;
			}
		}
	}
	return true;
}

// Plants the 4 bricks of one bump with its center at (%px, %py), and attaches
// the bump to every road brick under its floor. Returns the IDRBump, or 0 if a
// plant failed (then no brick of this bump stays).
function IDRBumps_spawn(%px, %py)
{
	%half = $IDR::Grid::BumpQuarterSize / 2.0;  // from the bump center to the center of a quarter
	%z = $IDR::Grid::BumpZ;
	%bump = IDRBump(%px, %py);

	for (%i = 0; %i < 4; %i++)
	{
		// One quarter: its key in BumpAngleID, then the X and Y sign of its
		// offset from the bump center.
		%quarter = getField($IDR::Obstacle::Bumps::Quarters, %i);
		%key = getWord(%quarter, 0);
		%sx = getWord(%quarter, 1);
		%sy = getWord(%quarter, 2);
		%position = (%px + %sx * %half) SPC (%py + %sy * %half) SPC %z;
		%brick = IDRBrickSpawner::plantBrick($IDR::Brick::BumpDatablock, %position,
			$IDR::Brick::BumpAngleID[%key], $IDR::Brick::BumpColorID, $IDR::Brick::BumpPrintName);
		if (!isObject(%brick))
		{
			%bump.delete();  // also deletes the quarters that this loop already planted
			return 0;
		}
		%bump.quarter[%i] = %brick;
		// The support test is only correct for the real position. If the engine
		// moved the brick, remove the full bump.
		if (vectorDist(%brick.getPosition(), %position) > $IDR::Obstacle::Epsilon)
		{
			error("IDRBumps_spawn: engine moved a bump brick from" SPC %position SPC "to" SPC %brick.getPosition());
			%bump.delete();
			return 0;
		}
	}

	// Attach the bump to each road brick under its floor. The same cells as in
	// IDRBumps_isSupported. The cell under the center always comes first, so that
	// IDRBumps_isClear can find the bump there.
	%q = $IDR::Grid::BumpQuarterSize;
	%eps = $IDR::Obstacle::Epsilon;
	%size = $IDR::Grid::BrickSize;
	%centerGx = mFloor(%px / %size);
	%centerGy = mFloor(%py / %size);
	IDRBrickSpawner::attachOnTop(BrickGrid::spawnedBrickAt(%centerGx, %centerGy), %bump);
	%gx0 = mFloor((%px - %q - %eps) / %size);
	%gx1 = mFloor((%px + %q + %eps) / %size);
	%gy0 = mFloor((%py - %q - %eps) / %size);
	%gy1 = mFloor((%py + %q + %eps) / %size);
	for (%gx = %gx0; %gx <= %gx1; %gx++)
	{
		for (%gy = %gy0; %gy <= %gy1; %gy++)
		{
			if (%gx == %centerGx && %gy == %centerGy)
				continue;  // attached above
			if (IDRBumps_cellDistL1(%px, %py, %gx, %gy) < %q + %eps)
				IDRBrickSpawner::attachOnTop(BrickGrid::spawnedBrickAt(%gx, %gy), %bump);
		}
	}

	return %bump;
}

// Constructor of one bump: a record of its 4 quarter bricks. It is a PLAIN
// function, not IDRBump::create. For the reason, see obstacle_base.cs.
function IDRBump(%px, %py)
{
	return new ScriptObject()
	{
		class = "IDRBump";
		cx = %px;
		cy = %py;
	};
}

function IDRBump::onRemove(%this)
{
	for (%i = 0; %i < 4; %i++)
		if (isObject(%this.quarter[%i]))
			%this.quarter[%i].delete();
}
