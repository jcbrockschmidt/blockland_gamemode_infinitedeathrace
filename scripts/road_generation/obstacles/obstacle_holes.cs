//-----------------------------------------------------------------------------
// Behavior of the Holes obstacle: small holes in the road surface, packed as
// closely as the spacing allows.
//
// A hole is 1x1, 1x2 (along X or Y) or 2x2 grid cells. Each cell of a hole is
// either removed, or (at random, $IDR::Obstacle::Holes::CornerWedgeChance) a
// wedge that fills one corner of the hole rectangle. Thus, a hole can have no
// wedges, some, or one in each cell. The wedge sits in the corner of the hole,
// and its cut side faces the inside of the hole. Its open half keeps the full
// edges to the other cells of the hole, so the wedge never cuts off part of the
// hole:
//   - 2x2: each cell has one hole corner (the outer corner).
//   - 1x2: each end cell has two hole corners. The code selects one at random.
//   - 1x1: all 4 corners are hole corners, so the rotation can be any of 4.
//
// Packing: random sequential packing until no more holes fit.
//   1. Shuffle all cells of the obstacle. At each cell in that order, try a hole
//      with its lowest corner at that cell. The size is random: 2x2
//      ($IDR::Obstacle::Holes::Chance2x2), 1x2 ($IDR::Obstacle::Holes::Chance1x2,
//      along X or along Y at random), else 1x1.
//   2. Shuffle again. At each cell, try a 1x1 hole.
// A try that breaks a rule below does nothing. A hole never makes an earlier
// rejected try possible. Thus, after step 2, no 1x1 hole fits anywhere: the
// packing is maximal for the spacing. The random order makes the pattern
// irregular.
//
// These rules apply to each hole:
//   - Support: each cell of the hole is a "square" road cell of this obstacle.
//   - Spread: no other hole of this obstacle, and no hole that already spawned
//     (see IDRHoles_isNearSpawnedHole), is nearer than
//     $IDR::Obstacle::Holes::Spacing cells (also diagonally). Thus, two holes
//     never touch, also when they are in two instances (for example, two
//     sections of one run, or a fork next to the road).
//   - Fixed neighbors: each road cell within Spacing cells of the hole has its
//     final shape (it is classified). A removed cell changes the classification
//     of a neighbor that is not yet classified.
//
// Holes hold their road cells ($IDR::Obstacle::ModifiesBricks["Holes"] = 1), the
// same as Gap (see obstacle_gap.cs). Thus, the code changes the cells before any
// of them spawns. No placed brick is deleted or replaced.
//
// After the cells spawn, each hole attaches a marker (an IDRHoleMarker) to the
// road bricks around it (see IDRObstacleAfterSpawn_Holes). The marker has the
// fields that IDRObstacle_isNear reads, so vehicle_spawn.cs keeps spawn points
// away from holes. The spread test of later instances also uses it.
//
// Do not write "%a ? 1 : -1" in this file. In Blockland, a ternary whose true
// branch is an integer literal changes a negative false value into 4294967295
// for arithmetic (measured live 2026-11-28). It made every 2x2 hole keep only
// one wedge in an earlier version.
//
// These are plain global functions. For the reason, see obstacle_base.cs. This
// file uses the grid only through its public interface (BrickGrid::isPresent,
// ownerOf, shapeOf, setShape, removeCell, spawnedBrickAt).
//-----------------------------------------------------------------------------

// The constants (Spacing, Chance2x2, Chance1x2, CornerWedgeChance) are in
// config/obstacles.cs.

function IDRObstacleModifyBricks_Holes(%obstacle, %cellSet)
{
	%count = %cellSet.getCount();
	if (%count == 0)
		return;
	%startMs = getRealTime();
	%spacing = getMax(1, $IDR::Obstacle::Holes::Spacing);

	// removeCell() takes cells out of %cellSet. Thus, copy the coordinates first.
	for (%i = 0; %i < %count; %i++)
	{
		%c = %cellSet.getObject(%i);
		%cellX[%i] = %c.gx;
		%cellY[%i] = %c.gy;
	}

	%tries = 0;
	%holeCount["1x1"] = 0;
	%holeCount["1x2"] = 0;
	%holeCount["2x2"] = 0;
	%wedgeCount = 0;
	%removedCount = 0;
	%obstacle.holeCount = 0;
	for (%pass = 1; %pass <= 2; %pass++)
	{
		// Fisher-Yates shuffle of the cell order.
		for (%i = %count - 1; %i > 0; %i--)
		{
			%j = getRandom(0, %i);
			%tx = %cellX[%i];
			%ty = %cellY[%i];
			%cellX[%i] = %cellX[%j];
			%cellY[%i] = %cellY[%j];
			%cellX[%j] = %tx;
			%cellY[%j] = %ty;
		}

		for (%i = 0; %i < %count; %i++)
		{
			%gx = %cellX[%i];
			%gy = %cellY[%i];
			// The width (X) and height (Y) of the hole, in cells.
			%w = 1;
			%h = 1;
			if (%pass == 1)
			{
				%roll = getRandom();
				if (%roll < $IDR::Obstacle::Holes::Chance2x2)
				{
					%w = 2;
					%h = 2;
				}
				else if (%roll < $IDR::Obstacle::Holes::Chance2x2 + $IDR::Obstacle::Holes::Chance1x2)
				{
					if (getRandom(0, 1))
						%w = 2;
					else
						%h = 2;
				}
			}
			%tries++;

			// Support, and spread inside this obstacle. %blocked marks each cell
			// within Spacing of a hole of this obstacle (see below).
			%ok = true;
			for (%x = %gx; %x < %gx + %w && %ok; %x++)
				for (%y = %gy; %y < %gy + %h && %ok; %y++)
					if (%blocked[%x, %y] || BrickGrid::ownerOf(%x, %y) != %obstacle || BrickGrid::shapeOf(%x, %y) !$= "square")
						%ok = false;
			if (!%ok)
				continue;
			if (!IDRHoles_neighborsAreFixed(%gx, %gy, %w, %h, %spacing))
				continue;
			if (IDRHoles_isNearSpawnedHole(%gx, %gy, %w, %h, %spacing))
				continue;

			for (%x = %gx - %spacing; %x < %gx + %w + %spacing; %x++)
				for (%y = %gy - %spacing; %y < %gy + %h + %spacing; %y++)
					%blocked[%x, %y] = 1;

			%wedges = IDRHoles_fill(%gx, %gy, %w, %h);
			%kind = "1x1";
			if (%w * %h == 2)
				%kind = "1x2";
			else if (%w * %h == 4)
				%kind = "2x2";
			%wedgeCount += %wedges;
			%removedCount += %w * %h - %wedges;

			%obstacle.hole[%obstacle.holeCount] = %gx SPC %gy SPC %w SPC %h;
			%obstacle.holeCount++;
			%holeCount[%kind]++;
		}
	}
	echo("Infinite Death Race: holes placed=" @ %obstacle.holeCount SPC "cells=" @ %count
		SPC "1x1=" @ %holeCount["1x1"] SPC "1x2=" @ %holeCount["1x2"] SPC "2x2=" @ %holeCount["2x2"] SPC "wedges=" @ %wedgeCount SPC "removed=" @ %removedCount
		SPC "tries=" @ %tries SPC "ms=" @ (getRealTime() - %startMs));
}

// True if each road cell within %spacing cells of a %w x %h hole at cell
// (%gx, %gy) is classified (has its final shape). An absent cell is the road
// edge and needs nothing.
function IDRHoles_neighborsAreFixed(%gx, %gy, %w, %h, %spacing)
{
	for (%x = %gx - %spacing; %x < %gx + %w + %spacing; %x++)
		for (%y = %gy - %spacing; %y < %gy + %h + %spacing; %y++)
			if (BrickGrid::isPresent(%x, %y) && BrickGrid::shapeOf(%x, %y) $= "")
				return false;
	return true;
}

// True if a hole that already spawned (an IDRHoleMarker) has fewer than %spacing
// cells between it and a %w x %h hole at cell (%gx, %gy).
//
// The removed cells of such a hole are absent, the same as the road edge. Only
// its marker shows it. The marker is on the spawned road bricks directly around
// the hole. Thus, the search area is one cell larger than the spacing.
function IDRHoles_isNearSpawnedHole(%gx, %gy, %w, %h, %spacing)
{
	for (%x = %gx - %spacing - 1; %x <= %gx + %w + %spacing; %x++)
	{
		for (%y = %gy - %spacing - 1; %y <= %gy + %h + %spacing; %y++)
		{
			%brick = BrickGrid::spawnedBrickAt(%x, %y);
			if (!isObject(%brick))
				continue;
			for (%i = 0; %i < %brick.onTopCount; %i++)
			{
				%marker = %brick.onTop[%i];
				if (!isObject(%marker) || %marker.class !$= "IDRHoleMarker")
					continue;
				// The number of cells between the two holes, on X and on Y.
				%gapX = getMax(%marker.gx - (%gx + %w), %gx - (%marker.gx + %marker.w));
				%gapY = getMax(%marker.gy - (%gy + %h), %gy - (%marker.gy + %marker.h));
				if (getMax(%gapX, %gapY) < %spacing)
					return true;
			}
		}
	}
	return false;
}

// Makes the cells of a %w x %h hole with its lowest cell at (%gx, %gy). Each
// cell becomes a wedge in a corner of the hole (CornerWedgeChance), or the code
// removes it. Returns the number of wedges.
//
// A wedge fills the corner (%sx, %sy) of its cell (each -1 or 1) and cuts the
// diagonally opposite corner. The corner names are the same as in config/bricks.cs
// (WedgeAngleID): tl = -X-Y, tr = +X-Y, br = +X+Y, bl = -X+Y. No ternary: see the
// file comment.
function IDRHoles_fill(%gx, %gy, %w, %h)
{
	%wedges = 0;
	for (%ox = 0; %ox < %w; %ox++)
	{
		for (%oy = 0; %oy < %h; %oy++)
		{
			%x = %gx + %ox;
			%y = %gy + %oy;
			if (getRandom() >= $IDR::Obstacle::Holes::CornerWedgeChance)
			{
				BrickGrid::removeCell(%x, %y);
				continue;
			}

			// The X and Y sides of this cell that are on the edge of the hole.
			// A corner of the cell is a corner of the hole only if both of its
			// sides are. Each cell has at least one such corner, because no hole
			// is wider than 2 cells.
			%xSides = "";
			if (%ox == 0)
				%xSides = %xSides SPC "-1";
			if (%ox == %w - 1)
				%xSides = %xSides SPC "1";
			%ySides = "";
			if (%oy == 0)
				%ySides = %ySides SPC "-1";
			if (%oy == %h - 1)
				%ySides = %ySides SPC "1";
			%xSides = trim(%xSides);
			%ySides = trim(%ySides);
			%sx = getWord(%xSides, getRandom(0, getWordCount(%xSides) - 1));
			%sy = getWord(%ySides, getRandom(0, getWordCount(%ySides) - 1));

			if (%sx < 0 && %sy < 0)
				%cut = "br";
			else if (%sx < 0)
				%cut = "tr";
			else if (%sy < 0)
				%cut = "bl";
			else
				%cut = "tl";
			BrickGrid::setShape(%x, %y, "corner_cut_" @ %cut);
			%wedges++;
		}
	}
	return %wedges;
}

// The cells of the obstacle are spawned now. Attach a marker for each hole to
// the road bricks in and around the hole. Thus, IDRObstacle_isNear finds the
// hole from every point near it (the removed cells hold no brick).
function IDRObstacleAfterSpawn_Holes(%obstacle, %cellSet)
{
	%size = $IDR::Grid::BrickSize;
	for (%i = 0; %i < %obstacle.holeCount; %i++)
	{
		%hole = %obstacle.hole[%i];
		%gx = getWord(%hole, 0);
		%gy = getWord(%hole, 1);
		%w = getWord(%hole, 2);
		%h = getWord(%hole, 3);

		// gx/gy/w/h: the hole in grid cells (IDRHoles_isNearSpawnedHole). The
		// footprint fields: the hole in world units (IDRObstacle_isNear).
		%marker = new ScriptObject()
		{
			class = "IDRHoleMarker";
			gx = %gx;
			gy = %gy;
			w = %w;
			h = %h;
			footprintHalfX = %w * %size / 2.0;
			footprintHalfY = %h * %size / 2.0;
			footprintHalf = getMax(%w, %h) * %size / 2.0;
			cx = (%gx + %w / 2.0) * %size;
			cy = (%gy + %h / 2.0) * %size;
		};
		%attached = 0;
		for (%x = %gx - 1; %x <= %gx + %w; %x++)
		{
			for (%y = %gy - 1; %y <= %gy + %h; %y++)
			{
				%brick = BrickGrid::spawnedBrickAt(%x, %y);
				if (!isObject(%brick))
					continue;
				IDRBrickSpawner::attachOnTop(%brick, %marker);
				%attached++;
			}
		}
		// The first deletion of one of these road bricks deletes the marker
		// (IDRBrickSpawner::deleteRoadBrick). With no brick, nothing would.
		if (%attached == 0)
			%marker.delete();
	}
}
