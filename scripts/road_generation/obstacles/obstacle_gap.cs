//-----------------------------------------------------------------------------
// Gap obstacle behavior -- a missing stretch of road, with a ramp on the
// near side. Direct port of prototype/obstacles/gap.py's Gap. The only
// obstacle type with real grid-mutating behavior -- Holes/Bumps/Pillars are
// pure data (see config.cs's Obstacle Types section) and never match a
// dispatch function, so IDRObstacle::modifyBricks() no-ops for them.
//
// Plain global functions, not class-namespaced methods -- see
// obstacle_base.cs's comment on why dispatch here is by isFunction()+call()
// on a type-named function rather than a class/superClass chain.
//
// Only ever touches the grid through its narrow public interface:
// BrickGrid::isPresent/shapeOf/removeCell/setRamp -- never reaches into its
// internal state.
//-----------------------------------------------------------------------------

// Cut an actual gap into this obstacle's bricks, with a ramp on the south
// (near) side.
//
// First look for a column (fixed grid-x) with RunLength consecutive full
// (non-wedge) bricks running north-south -- a straight-enough stretch to cut
// a clean gap into. If no such column exists anywhere in this obstacle, it's
// too curved/irregular and is left alone entirely -- no gap, no ramp.
//
// Otherwise, the middle brick of that run gives a grid-y coordinate; every
// brick on that row gets deleted, cutting a gap the full width of the road
// at that point -- not limited to this obstacle's own bricks: flood-fills
// east/west from each of them, deleting whatever brick (pending or already
// spawned) it finds, so no sliver of road is left hanging over the gap.
// Then every full brick immediately south of (adjacent to) that now-deleted
// row becomes a ramp.
function IDRObstacleModifyBricks_Gap(%obstacle, %cellSet)
{
	%middleGy = IDRGapObstacle_findGapRow(%cellSet);
	if (%middleGy == $IDR::NoRow)
		return;

	%toDelete = new SimSet();  // scratch: {gx;gy;} markers this call owns and deletes below
	%frontier = new SimSet();  // scratch: stack of the same markers still to expand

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
	%frontier.delete();  // already emptied by the loop above -- nothing left to delete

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

// Return the grid-y of the middle brick of the first (lowest grid-x, then
// lowest grid-y) run of RunLength consecutive, full, north-south-adjacent
// bricks found within %cellSet -- or $IDR::NoRow if no such run exists.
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
		%minGx = IDRMath::min(%minGx, %c.gx);
		%maxGx = IDRMath::max(%maxGx, %c.gx);
		%minGy = IDRMath::min(%minGy, %c.gy);
		%maxGy = IDRMath::max(%maxGy, %c.gy);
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
