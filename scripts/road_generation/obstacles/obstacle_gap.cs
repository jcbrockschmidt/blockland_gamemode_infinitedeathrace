//-----------------------------------------------------------------------------
// Behavior of the Gap obstacle: a missing part of the road, with a ramp on the
// near side. A direct port of the Gap class in prototype/obstacles/gap.py. It
// is the only obstacle type that really changes the grid. Bumps and Spikes only
// add bricks on top of it (see obstacle_bumps.cs). Holes and Pillars are only data
// (see the Obstacle types section in config.cs) and never match a dispatch
// function. Thus, IDRObstacle::modifyBricks() does nothing for them.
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
//   1. Find a column (fixed grid x) with Length + 2 consecutive full (not
//      wedge) bricks in a north-south line (Length is
//      $IDR::Obstacle::Gap::Length). Such a part is sufficiently straight for a
//      clean gap. If the obstacle has no such column, it is too curved or
//      irregular. In that case, change nothing: no gap and no ramp.
//   2. The bricks between the two ends of that run give Length grid rows.
//      Delete every brick on those rows, to cut a gap across the full road
//      width at that point. This is not limited to the bricks of this obstacle.
//      From each of them, a flood fill goes east and west and deletes each
//      brick that it finds (pending or spawned). Thus, no narrow piece of road
//      stays over the gap.
//   3. Change every full brick immediately south of (adjacent to) the deleted
//      rows into a ramp. The spawner puts the ramp brick on top of the road
//      brick of that cell.
function IDRObstacleModifyBricks_Gap(%obstacle, %cellSet)
{
	%length = getMax(1, $IDR::Obstacle::Gap::Length);
	%firstGy = IDRGapObstacle_findFirstGapRow(%cellSet, %length + 2);
	if (%firstGy == $IDR::NoRow)
	{
		echo("Infinite Deathrace: gap skipped, no straight run of" SPC (%length + 2) SPC "cells");
		return;
	}
	%rampGy = %firstGy + %length;  // south neighbor of the deleted rows

	%toDelete = new SimSet();  // temporary: {gx;gy;} markers that this call owns and deletes below
	%frontier = new SimSet();  // temporary: stack of the same markers that are not yet expanded

	for (%i = 0; %i < %cellSet.getCount(); %i++)
	{
		%c = %cellSet.getObject(%i);
		if (%c.gy < %firstGy || %c.gy >= %rampGy)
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

	%removed = %toDelete.getCount();
	for (%i = 0; %i < %removed; %i++)
	{
		%m = %toDelete.getObject(%i);
		BrickGrid::removeCell(%m.gx, %m.gy);
	}
	%toDelete.deleteAll();
	%toDelete.delete();
	%frontier.delete();  // the loop above already emptied it: nothing remains to delete

	%ramps = 0;
	for (%i = 0; %i < %cellSet.getCount(); %i++)
	{
		%c = %cellSet.getObject(%i);
		if (%c.gy != %rampGy)
			continue;
		if (BrickGrid::shapeOf(%c.gx, %c.gy) $= "square")
		{
			BrickGrid::setRamp(%c.gx, %c.gy);
			%ramps++;
		}
	}
	echo("Infinite Deathrace: gap cut at rows" SPC %firstGy SPC "to" SPC (%rampGy - 1) SPC "removed=" @ %removed SPC "ramps=" @ %ramps);
}

// Finds the first run (lowest grid x, then lowest grid y) of %runLen
// consecutive full bricks in %cellSet that are adjacent north to south.
// Returns the grid y of its second brick, which is the first row of the gap.
// Returns $IDR::NoRow if there is no such run.
function IDRGapObstacle_findFirstGapRow(%cellSet, %runLen)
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
				return %gy + 1;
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
