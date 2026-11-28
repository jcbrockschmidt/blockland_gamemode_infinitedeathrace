//-----------------------------------------------------------------------------
// Behavior of the Gap obstacle: a missing part of the road, with a ramp on the
// near side. A direct port of the Gap class in prototype/obstacles/gap.py. It
// is the only obstacle type that really changes the grid. Holes, Bumps, and
// Pillars are only data (see the Obstacle types section in config.cs) and never
// match a dispatch function. Thus, IDRObstacle::modifyBricks() does nothing for
// them.
//
// These are plain global functions, not methods in a class namespace. For why
// dispatch uses isFunction() and call() on a function whose name contains the
// type, and not a class/superClass chain, see obstacle_base.cs.
//
// This file uses the grid only through its narrow public interface:
// BrickGrid::isPresent/shapeOf/removeCell/setRamp. It never accesses the
// internal state of the grid.
//-----------------------------------------------------------------------------

// Cuts a real gap into the bricks of this obstacle, with a ramp on the south
// (near) side:
//
//   1. Find a column (fixed grid x) with RunLength consecutive full (not wedge)
//      bricks in a north-south line. Such a part is sufficiently straight for a
//      clean gap. If the obstacle has no such column, it is too curved or
//      irregular. In that case, change nothing: no gap and no ramp.
//   2. The middle brick of that run gives a grid y coordinate. Delete every
//      brick on that row, to cut a gap across the full road width at that
//      point. This is not limited to the bricks of this obstacle. From each of
//      them, a flood fill goes east and west and deletes each brick that it
//      finds (pending or spawned). Thus, no narrow piece of road stays over the
//      gap.
//   3. Change every full brick immediately south of (adjacent to) the deleted
//      row into a ramp.
function IDRObstacleModifyBricks_Gap(%obstacle, %cellSet)
{
	%middleGy = IDRGapObstacle_findGapRow(%cellSet);
	if (%middleGy == $IDR::NoRow)
		return;

	%toDelete = new SimSet();  // temporary: {gx;gy;} markers that this call owns and deletes below
	%frontier = new SimSet();  // temporary: stack of the same markers that are not yet expanded

	for (%i = 0; %i < %cellSet.getCount(); %i++)
	{
		%c = %cellSet.getObject(%i);
		if (%c.gy != %middleGy)
			continue;
		if (IDRGapObstacle_markerInSet(%toDelete, %c.gx, %c.gy))
			continue;
		%frontier.add(IDRGapObstacle_addMarker(%toDelete, %c.gx, %c.gy));
	}

	while (%frontier.getCount() > 0)
	{
		%m = %frontier.getObject(%frontier.getCount() - 1);
		%frontier.remove(%m);
		%gx = %m.gx;
		%gy = %m.gy;

		%westGx = %gx - 1;
		%eastGx = %gx + 1;

		if (!IDRGapObstacle_markerInSet(%toDelete, %westGx, %gy) && BrickGrid::isPresent(%westGx, %gy))
			%frontier.add(IDRGapObstacle_addMarker(%toDelete, %westGx, %gy));
		if (!IDRGapObstacle_markerInSet(%toDelete, %eastGx, %gy) && BrickGrid::isPresent(%eastGx, %gy))
			%frontier.add(IDRGapObstacle_addMarker(%toDelete, %eastGx, %gy));
	}

	for (%i = 0; %i < %toDelete.getCount(); %i++)
	{
		%m = %toDelete.getObject(%i);
		BrickGrid::removeCell(%m.gx, %m.gy);
	}
	%toDelete.deleteAll();
	%toDelete.delete();
	%frontier.delete();  // the loop above already emptied it: nothing remains to delete

	%rampGy = %middleGy + 1;  // south neighbor of the deleted row
	for (%i = 0; %i < %cellSet.getCount(); %i++)
	{
		%c = %cellSet.getObject(%i);
		if (%c.gy != %rampGy)
			continue;
		if (BrickGrid::shapeOf(%c.gx, %c.gy) $= "square")
			BrickGrid::setRamp(%c.gx, %c.gy);
	}
}

// Finds the first run (lowest grid x, then lowest grid y) of RunLength
// consecutive full bricks in %cellSet that are adjacent north to south.
// Returns the grid y of its middle brick. Returns $IDR::NoRow if there is no
// such run.
function IDRGapObstacle_findGapRow(%cellSet)
{
	%count = %cellSet.getCount();
	if (%count == 0)
		return $IDR::NoRow;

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

	%runLen = $IDR::Obstacle::Gap::RunLength;
	for (%gx = %minGx; %gx <= %maxGx; %gx++)
	{
		for (%gy = %minGy; %gy <= %maxGy; %gy++)
		{
			%allSquare = true;
			for (%k = 0; %k < %runLen; %k++)
			{
				%cell = IDRGapObstacle_cellInSet(%cellSet, %gx, %gy + %k);
				if (!isObject(%cell) || BrickGrid::shapeOf(%gx, %gy + %k) !$= "square")
				{
					%allSquare = false;
					break;
				}
			}
			if (%allSquare)
				return %gy + mFloor(%runLen / 2);
		}
	}
	return $IDR::NoRow;
}

function IDRGapObstacle_cellInSet(%cellSet, %gx, %gy)
{
	for (%i = 0; %i < %cellSet.getCount(); %i++)
	{
		%c = %cellSet.getObject(%i);
		if (%c.gx == %gx && %c.gy == %gy)
			return %c;
	}
	return 0;
}

function IDRGapObstacle_markerInSet(%set, %gx, %gy)
{
	for (%i = 0; %i < %set.getCount(); %i++)
	{
		%m = %set.getObject(%i);
		if (%m.gx == %gx && %m.gy == %gy)
			return true;
	}
	return false;
}

function IDRGapObstacle_addMarker(%set, %gx, %gy)
{
	%marker = new ScriptObject() { class = "IDRGapCellMarker"; gx = %gx; gy = %gy; };
	%set.add(%marker);
	return %marker;
}
