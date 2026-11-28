//-----------------------------------------------------------------------------
// Behavior of the Spikes obstacle: single pointed bricks on top of the road.
//
// One spike is one brick. The code selects its datablock at random from
// $IDR::Brick::SpikeDatablocks and its rotation at random (angleID 0-3). Every
// one of these bricks has a square bounding box of W x W, where W is the width
// of the brick ($IDR::Grid::SpikeWidth, 4 units).
//
// The spike centers are random. They are not aligned with the grid. These rules
// apply to each spike:
//   - Support: each grid cell that the bounding box touches must hold a spawned
//     "square" road brick of this obstacle. Thus, no part of a spike hangs over
//     a gap, a ramp, the road edge, a wedge corner or a hole. The test uses the
//     full square also for a brick with a triangle floor.
//   - Spread: the bounding boxes of two spikes must be at least
//     $IDR::Obstacle::Spikes::Spacing apart.
//
// Spikes do not hold their road cells ($IDR::Obstacle::ModifiesBricks["Spikes"]
// = 0), the same as Bumps (see obstacle_bumps.cs). Thus, the spikes go on top
// of real bricks.
//
// Each road brick under a spike records the spike (see
// IDRBrickSpawner::attachOnTop). When the code deletes one of these road bricks,
// it also deletes the spike. Thus, a spike never floats.
//
// These are plain global functions. For the reason, see obstacle_base.cs. This
// file uses the grid only through its public interface (BrickGrid::shapeOf,
// BrickGrid::spawnedBrickAt).
//-----------------------------------------------------------------------------

// The constants (PerCell, TriesPerSpike, Spacing, and the Spike* brick values)
// are in config.cs.

function IDRObstacleModifyBricks_Spikes(%obstacle, %cellSet)
{
	%count = %cellSet.getCount();
	if (%count == 0)
		return;

	%half = $IDR::Grid::SpikeWidth / 2.0;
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
	// Spike centers stay at least half of a spike inside the cells of the
	// obstacle.
	%minX = %minGx * %size + %half;
	%maxX = (%maxGx + 1) * %size - %half;
	%minY = %minGy * %size + %half;
	%maxY = (%maxGy + 1) * %size - %half;
	if (%maxX < %minX || %maxY < %minY)
	{
		echo("Infinite Deathrace: spikes skipped, obstacle is too small (" @ %count SPC "cells)");
		return;
	}

	// The fraction of PerCell rounds up or down at random. Thus, also a small
	// obstacle can get a spike.
	%target = mFloor(%count * $IDR::Obstacle::Spikes::PerCell + getRandom());
	%tries = %target * $IDR::Obstacle::Spikes::TriesPerSpike;

	%placed = 0;
	%rejectSupport = 0;
	%rejectSpread = 0;
	%failed = 0;
	for (%t = 0; %t < %tries && %placed < %target; %t++)
	{
		%px = IDRMath::snap(%minX + getRandom() * (%maxX - %minX), $IDR::Obstacle::PositionStep);
		%py = IDRMath::snap(%minY + getRandom() * (%maxY - %minY), $IDR::Obstacle::PositionStep);

		if (!IDRSpikes_isSupported(%obstacle, %px, %py))
		{
			%rejectSupport++;
			continue;
		}
		if (!IDRSpikes_isSpread(%px, %py))
		{
			%rejectSpread++;
			continue;
		}
		if (IDRSpikes_spawn(%px, %py))
			%placed++;
		else
			%failed++;
	}
	echo("Infinite Deathrace: spikes placed=" @ %placed SPC "target=" @ %target SPC "cells=" @ %count
		SPC "tries=" @ %t SPC "rejectSupport=" @ %rejectSupport SPC "rejectSpread=" @ %rejectSpread SPC "plantFailed=" @ %failed);
}

// True if every cell that the bounding box of a spike at (%px, %py) touches is a
// spawned, square road brick of %obstacle.
function IDRSpikes_isSupported(%obstacle, %px, %py)
{
	// The box with the tolerance added: a cell that the spike possibly touches
	// must also give support.
	%reach = $IDR::Grid::SpikeWidth / 2.0 + $IDR::Obstacle::Epsilon;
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

// True if the bounding box of a spike at (%px, %py) keeps the minimum spacing to
// every other spike.
//
// Each spike is attached to the cell under its center (that cell always supports
// it). Thus, this function finds every spike that is near enough to matter in
// the cells around (%px, %py).
function IDRSpikes_isSpread(%px, %py)
{
	// Minimum distance between two centers, on X or on Y.
	%reach = $IDR::Grid::SpikeWidth + $IDR::Obstacle::Spikes::Spacing - $IDR::Obstacle::Epsilon;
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
			if (!isObject(%brick))
				continue;
			for (%i = 0; %i < %brick.onTopCount; %i++)
			{
				%spike = %brick.onTop[%i];
				if (!isObject(%spike) || !%spike.isSpike)
					continue;
				if (mAbs(%spike.cx - %px) < %reach && mAbs(%spike.cy - %py) < %reach)
					return false;
			}
		}
	}
	return true;
}

// True if the bounding box of a spike is nearer than %radius to the point
// (%x, %y). vehicle_spawn.cs uses this to keep spawn points clear.
//
// A spike is attached to every cell under it. Thus, the cells within %radius of
// the point hold every spike that is near enough.
function IDRSpikes_isNear(%x, %y, %radius)
{
	%half = $IDR::Grid::SpikeWidth / 2.0;
	%size = $IDR::Grid::BrickSize;
	%gx0 = mFloor((%x - %radius) / %size);
	%gx1 = mFloor((%x + %radius) / %size);
	%gy0 = mFloor((%y - %radius) / %size);
	%gy1 = mFloor((%y + %radius) / %size);
	for (%gx = %gx0; %gx <= %gx1; %gx++)
	{
		for (%gy = %gy0; %gy <= %gy1; %gy++)
		{
			%brick = BrickGrid::spawnedBrickAt(%gx, %gy);
			if (!isObject(%brick))
				continue;
			for (%i = 0; %i < %brick.onTopCount; %i++)
			{
				%spike = %brick.onTop[%i];
				if (!isObject(%spike) || !%spike.isSpike)
					continue;
				%dx = getMax(0, mAbs(%spike.cx - %x) - %half);
				%dy = getMax(0, mAbs(%spike.cy - %y) - %half);
				if (%dx * %dx + %dy * %dy < %radius * %radius)
					return true;
			}
		}
	}
	return false;
}

// Plants one spike with its center at (%px, %py), and attaches it to every road
// brick under it. Returns the spike brick, or 0 if the plant failed.
function IDRSpikes_spawn(%px, %py)
{
	%dataBlock = getField($IDR::Brick::SpikeDatablocks, getRandom(0, getFieldCount($IDR::Brick::SpikeDatablocks) - 1));
	// The spike sits on the road surface (2 * BaseZ). The datablocks have
	// different heights. One brickSizeZ plate is 0.2 units tall.
	%spikeId = nameToID(%dataBlock);
	%z = $IDR::Grid::BaseZ * 2.0 + %spikeId.brickSizeZ * 0.2 / 2.0;
	%position = %px SPC %py SPC %z;
	%spike = IDRBrickSpawner::plantBrick(%dataBlock, %position, getRandom(0, 3),
		$IDR::Brick::SpikeColorID, $IDR::Brick::SpikePrintName);
	if (!isObject(%spike))
		return 0;
	// The support test is only correct for the real position. If the engine moved
	// the brick, remove it.
	if (vectorDist(%spike.getPosition(), %position) > $IDR::Obstacle::Epsilon)
	{
		error("IDRSpikes_spawn: engine moved a spike from" SPC %position SPC "to" SPC %spike.getPosition());
		%spike.delete();
		return 0;
	}
	%spike.isSpike = 1;
	%spike.cx = %px;
	%spike.cy = %py;

	// Attach the spike to each road brick under it. The same cells as in
	// IDRSpikes_isSupported.
	%reach = $IDR::Grid::SpikeWidth / 2.0 + $IDR::Obstacle::Epsilon;
	%size = $IDR::Grid::BrickSize;
	%gx0 = mFloor((%px - %reach) / %size);
	%gx1 = mFloor((%px + %reach) / %size);
	%gy0 = mFloor((%py - %reach) / %size);
	%gy1 = mFloor((%py + %reach) / %size);
	for (%gx = %gx0; %gx <= %gx1; %gx++)
		for (%gy = %gy0; %gy <= %gy1; %gy++)
			IDRBrickSpawner::attachOnTop(BrickGrid::spawnedBrickAt(%gx, %gy), %spike);

	return %spike;
}
