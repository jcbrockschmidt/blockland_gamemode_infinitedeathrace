//-----------------------------------------------------------------------------
// IDRHitMarker: shows a player that their attack did damage, with a sound and a
// nametag. scoring/combat.cs calls it. See config/hud.cs.
//
// NAMETAG: a number at the point of the hit, with the health that is left of the
// player, bot (red) or vehicle (black). It is the shape name of an invisible
// static shape that is not mounted on the target. Thus, it stays at the point of
// the hit when the target moves, and also when the target is gone.
//
// Each attacker has one tag for each target. A new hit moves the tag to the new
// point and starts its time again. Thus, the pellets of a shotgun and automatic
// fire do not make many tags on top of each other.
//
// A hit that leaves no health shows KillText instead of the number.
//
// All clients get the same shape name, so other players near the tag can also see
// it.
//-----------------------------------------------------------------------------

// An empty model: nothing to see, and nothing that a shot can hit.
datablock StaticShapeData(IDRHitTagShape)
{
	shapeFile = "base/data/shapes/empty.dts";
};

// %client damaged the enemy %target at %position with %sourceObject. A ram with a
// vehicle gives no marker.
function IDRHitMarker::hit(%client, %sourceObject, %target, %position)
{
	if (!isObject(%client) || !isObject(%sourceObject) || !isObject(%target))
		return;
	%className = %sourceObject.getClassName();
	if (%className $= "WheeledVehicle" || %className $= "FlyingVehicle")
		return;
	IDRHitMarker::playSound(%client);
	IDRHitMarker::showTag(%client, %target, %position);
}

function IDRHitMarker::playSound(%client)
{
	if (getSimTime() - %client.idrHitMarkerTime < $IDR::HitMarker::MinMS)
		return;
	%client.idrHitMarkerTime = getSimTime();

	if (isObject($IDR::HitMarker::Sound))
		%client.play2D(nameToID($IDR::HitMarker::Sound));
}

// Returns the health that is left of %target (a body or a vehicle), as a whole
// number. A target with some health left never shows 0.
function IDRHitMarker::healthLeft(%target)
{
	if (%target.getType() & $TypeMasks::VehicleObjectType)
		%alive = %target.getDamageState() $= "Enabled";
	else
		%alive = %target.getState() !$= "Dead";
	if (!%alive)
		return 0;
	// The tolerance stops a rounding error from adding 1.
	return getMax(0, mCeil(%target.getDataBlock().maxDamage - %target.getDamageLevel() - 0.001));
}

// Shows the tag of %client for %target at %position, or at the middle of the
// target if the damage has no position.
function IDRHitMarker::showTag(%client, %target, %position)
{
	%viewer = %client.getControlObject();
	if (!isObject(%viewer))
		return;
	if (getWordCount(%position) < 3)
		%position = %target.getWorldBoxCenter();

	// The client hides a name that is behind a shape. The point of a hit is on or
	// in the target, so move the tag a little toward the attacker, and up.
	%eye = getWords(%viewer.getEyeTransform(), 0, 2);
	%toEye = vectorSub(%eye, %position);
	%distance = vectorLen(%toEye);
	if (%distance > 0)
		%position = vectorAdd(%position, vectorScale(vectorNormalize(%toEye), getMin($IDR::HitMarker::TagPull, %distance / 2)));
	%position = vectorAdd(%position, "0 0" SPC $IDR::HitMarker::TagLift);

	%tag = %target.idrHitTag[%client];
	// The ID of a deleted tag can belong to a new object.
	if (!isObject(%tag) || %tag.idrTarget !$= %target || %tag.idrClient !$= %client)
		%tag = 0;

	if (!%tag)
	{
		// As in IDRVehicle::create: no current quota object.
		%oldQuota = IDRQuota::suspend();
		%tag = new StaticShape()
		{
			dataBlock = IDRHitTagShape;
		};
		IDRQuota::restore(%oldQuota);
		if (!isObject(%tag))
			return;
		MissionCleanup.add(%tag);
		%tag.idrTarget = %target;
		%tag.idrClient = %client;
		%target.idrHitTag[%client] = %tag;
	}

	%tag.setTransform(%position SPC "0 0 1 0");
	%color = $IDR::HitMarker::TagColor;
	if (%target.getType() & $TypeMasks::VehicleObjectType)
		%color = $IDR::HitMarker::VehicleTagColor;
	%tag.setShapeNameColor(%color);
	%tag.setShapeNameDistance(%distance + $IDR::HitMarker::TagDistanceBuffer);
	%health = IDRHitMarker::healthLeft(%target);
	%tag.setShapeName(%health == 0 ? $IDR::HitMarker::KillText : %health, 8564862);

	cancel(%tag.idrExpire);
	%tag.idrExpire = %tag.schedule($IDR::HitMarker::TagMS, "delete");
}
