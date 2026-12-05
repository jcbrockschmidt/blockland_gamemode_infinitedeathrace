//-----------------------------------------------------------------------------
// IDRObstacle: the base "class" for track obstacle types. A direct port of the
// Obstacle class in prototype/obstacles/base.py.
//
// An obstacle occupies a contiguous run of control node edges on one chain. The
// number of edges is selected once for each instance, from [minSections,
// maxSections]. obstacle_generator.cs puts instances on edges. This file only
// defines what an obstacle type *is*.
//
// Dispatch note: every instance uses the SAME class="IDRObstacle". There is
// intentionally no "class"/"superClass" namespace inheritance for each type.
// Nothing in the reference material of this project confirms that mechanism.
// Every real use of the ScriptObject "class" field that the research found (for
// example, Node/NodeGroup in Blockland Archive/temp/zamb) is one flat class
// without inheritance. Thus, this port does not depend on inheritance either.
//
// Instead, modifyBricks() below looks for a plain global function whose name
// contains the type. It checks with isFunction() and then uses call(). This is
// a confirmed, documented TorqueScript idiom. See the note in
// TORQUESCRIPT_GUIDE.md about dynamic dispatch with an isFunction() guard. For
// a real example, see Blockland Archive/Add-ons/Pre-v9/Bots/AddOn_SpaceBots.cs:
// call("SBotBehaviour" @ %string, %this, %obj, %i). Every type in config/obstacles.cs
// defines such a function (see obstacle_gap.cs, obstacle_bumps.cs,
// obstacle_spikes.cs, obstacle_ramp.cs and obstacle_holes.cs). afterSpawn()
// below uses the same dispatch.
//
// brick_grid.cs OWNS AND CONTROLS the data in edgesSeenCount and memberCells
// below. This file only reserves the storage. See BrickGrid::placeAndTagSample
// and runPendingObstacleManipulations. This mirrors the prototype exactly:
// Obstacle in obstacles/base.py also never tracks whether it saw all of its
// edges. _ObstacleStaging, which BrickLayer uses, does that.
//-----------------------------------------------------------------------------

// Constructor. It is a PLAIN function, not IDRObstacle::create. Do not call an
// IDRObstacle::* function before the first IDRObstacle object exists. Such a
// call makes the engine cache the method table of the namespace before it
// links the table to ScriptObject. Then %obstacle.delete() later fails with
// "Unknown command delete" (measured 2026-11-27, see util/pending_work.cs).
function IDRObstacle(%typeName, %sections)
{
	%obstacle = new ScriptObject()
	{
		class = "IDRObstacle";
		typeName = %typeName;
		sections = %sections;
		minSections = $IDR::Obstacle::MinSections[%typeName];
		maxSections = $IDR::Obstacle::MaxSections[%typeName];
		chance = $IDR::Obstacle::Chance[%typeName];
		colorID = $IDR::Obstacle::ColorID[%typeName];
		modifiesBricks = $IDR::Obstacle::ModifiesBricks[%typeName];

		edgesSeenCount = 0;
	};
	%obstacle.memberCells = new SimSet();
	return %obstacle;
}

// The code calls this once for each obstacle instance. At that time, every
// brick of the instance is placed *and* has a classified shape. If the type has
// ModifiesBricks = 1, no brick of the instance is a spawned, real brick yet.
// This lets an obstacle type change the grid (delete cells, change the shape of
// a cell, ...) before anyone sees it (Gap). If the type has ModifiesBricks = 0,
// every brick of the instance is already spawned. The type can then add bricks
// on top of the road (Bumps, Spikes, Ramp), with the helpers at the end of this
// file. %cells is a SimSet of {gx;gy;} coordinate markers (see BrickGrid::tagObstacleCell in
// brick_grid.cs). Change the grid only through its narrow public interface
// (BrickGrid::removeCell/setRamp/shapeOf/isPresent). Never access its internal
// state.
//
// Default (no related IDRObstacleModifyBricks_<TypeName> function): does
// nothing. Most obstacle types do not need this.
function IDRObstacle::modifyBricks(%this, %cells)
{
	%fnName = "IDRObstacleModifyBricks_" @ %this.typeName;
	if (isFunction(%fnName))
		call(%fnName, %this, %cells);
}

// The code calls this once for each obstacle instance, directly after
// modifyBricks() and the spawn of every member cell that was still pending. It
// lets a type that holds its cells (ModifiesBricks = 1) attach data to the
// spawned road bricks (Holes). %cells is the same set as in modifyBricks().
//
// Default (no related IDRObstacleAfterSpawn_<TypeName> function): does nothing.
function IDRObstacle::afterSpawn(%this, %cells)
{
	%fnName = "IDRObstacleAfterSpawn_" @ %this.typeName;
	if (isFunction(%fnName))
		call(%fnName, %this, %cells);
}

// Records one sample of the road centerline in this obstacle: its arclen,
// position, and direction of travel (radians from +X).
// BrickGrid::placeAndTagSample calls this once for each sample of the edges of
// the obstacle. The samples are NOT in road order (see
// BrickGrid::flushPendingSamples). Each one is in .sample[i] as
// "arclen x y heading".
function IDRObstacle::addCenterSample(%this, %arclen, %x, %y, %heading)
{
	%this.sample[%this.sampleCount + 0] = %arclen SPC %x SPC %y SPC %heading;
	%this.sampleCount++;
}

// True if the rectangle footprint of an object on the road (a spike, an obstacle
// ramp or a hole) is nearer than %radius to the point (%x, %y). vehicle_spawn.cs
// uses this to keep spawn points clear. Such an object has the fields
// .footprintHalf (half of the width of its square footprint) and .cx/.cy (its
// center). An object that is not square (a 1x2 hole) also has .footprintHalfX
// and .footprintHalfY. Then .footprintHalf is the larger of the two.
//
// The object is attached to every cell under it. Thus, the cells within %radius
// of the point hold every object that is near enough.
function IDRObstacle_isNear(%x, %y, %radius)
{
	%range = IDRObstacle_cellRange(%x, %y, %radius);
	for (%gx = getWord(%range, 0); %gx <= getWord(%range, 1); %gx++)
	{
		for (%gy = getWord(%range, 2); %gy <= getWord(%range, 3); %gy++)
		{
			%brick = BrickGrid::spawnedBrickAt(%gx, %gy);
			if (!isObject(%brick))
				continue;
			for (%i = 0; %i < %brick.onTopCount; %i++)
			{
				%object = %brick.onTop[%i];
				if (!isObject(%object) || !%object.footprintHalf)
					continue;
				%halfX = %object.footprintHalf;
				%halfY = %object.footprintHalf;
				if (%object.footprintHalfX !$= "")
				{
					%halfX = %object.footprintHalfX;
					%halfY = %object.footprintHalfY;
				}
				%dx = getMax(0, mAbs(%object.cx - %x) - %halfX);
				%dy = getMax(0, mAbs(%object.cy - %y) - %halfY);
				if (%dx * %dx + %dy * %dy < %radius * %radius)
					return true;
			}
		}
	}
	return false;
}

//-----------------------------------------------------------------------------
// Shared helpers of the obstacle types that put bricks on top of the road
// (Bumps, Spikes, Ramp)
//-----------------------------------------------------------------------------

// Returns the grid cells that a square of half width %reach around (%x, %y)
// touches, as "gx0 gx1 gy0 gy1" (inclusive).
function IDRObstacle_cellRange(%x, %y, %reach)
{
	%size = $IDR::Grid::BrickSize;
	return mFloor((%x - %reach) / %size) SPC mFloor((%x + %reach) / %size)
		SPC mFloor((%y - %reach) / %size) SPC mFloor((%y + %reach) / %size);
}

// True if every cell that a square of half width %reach around (%px, %py)
// touches is a spawned, square road brick of %obstacle.
function IDRObstacle_isSquareSupported(%obstacle, %px, %py, %reach)
{
	%range = IDRObstacle_cellRange(%px, %py, %reach);
	for (%gx = getWord(%range, 0); %gx <= getWord(%range, 1); %gx++)
	{
		for (%gy = getWord(%range, 2); %gy <= getWord(%range, 3); %gy++)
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

// True if an object on top of the road with .onTopKind %kind has its center
// nearer than %reach to (%px, %py), on X and on Y. Such an object must be
// attached to the cell under its center.
function IDRObstacle_hasKindNear(%px, %py, %reach, %kind)
{
	%range = IDRObstacle_cellRange(%px, %py, %reach);
	for (%gx = getWord(%range, 0); %gx <= getWord(%range, 1); %gx++)
	{
		for (%gy = getWord(%range, 2); %gy <= getWord(%range, 3); %gy++)
		{
			%brick = BrickGrid::spawnedBrickAt(%gx, %gy);
			if (!isObject(%brick))
				continue;
			for (%i = 0; %i < %brick.onTopCount; %i++)
			{
				%object = %brick.onTop[%i];
				if (!isObject(%object) || %object.onTopKind !$= %kind)
					continue;
				if (mAbs(%object.cx - %px) < %reach && mAbs(%object.cy - %py) < %reach)
					return true;
			}
		}
	}
	return false;
}

// Plants one brick on top of the road (see IDRBrickSpawner::plantBrick). Returns
// the brick, or 0 if the plant failed. The support tests are only correct for
// the real position. Thus, if the engine moved the brick, this deletes it and
// returns 0. %label names the obstacle type in the error.
function IDRObstacle_plantExact(%dataBlock, %position, %angleID, %colorID, %printName, %label)
{
	%brick = IDRBrickSpawner::plantBrick(%dataBlock, %position, %angleID, %colorID, %printName);
	if (!isObject(%brick))
		return 0;
	if (vectorDist(%brick.getPosition(), %position) > $IDR::Obstacle::Epsilon)
	{
		error("Infinite Death Race: the engine moved a" SPC %label SPC "brick from" SPC %position SPC "to" SPC %brick.getPosition());
		%brick.delete();
		return 0;
	}
	return %brick;
}

// Plants one square brick of width %width with its center at (%px, %py, %z),
// and attaches it to every road brick under it (the same cells as in
// IDRObstacle_isSquareSupported with a reach of %width / 2 + Epsilon). It also
// sets the footprint fields that IDRObstacle_isNear reads. Returns the brick, or
// 0.
function IDRObstacle_placeSquare(%dataBlock, %px, %py, %z, %angleID, %colorID, %printName, %width, %label)
{
	%brick = IDRObstacle_plantExact(%dataBlock, %px SPC %py SPC %z, %angleID, %colorID, %printName, %label);
	if (!isObject(%brick))
		return 0;
	%brick.footprintHalf = %width / 2.0;
	%brick.cx = %px;
	%brick.cy = %py;

	%range = IDRObstacle_cellRange(%px, %py, %width / 2.0 + $IDR::Obstacle::Epsilon);
	for (%gx = getWord(%range, 0); %gx <= getWord(%range, 1); %gx++)
		for (%gy = getWord(%range, 2); %gy <= getWord(%range, 3); %gy++)
			IDRBrickSpawner::attachOnTop(BrickGrid::spawnedBrickAt(%gx, %gy), %brick);
	return %brick;
}

function IDRObstacle::onRemove(%this)
{
	// This set only records membership. brick_grid.cs owns the coordinate
	// marker objects, and this set never deletes them.
	if (isObject(%this.memberCells))
		%this.memberCells.delete();
}
