//-----------------------------------------------------------------------------
// IDRHitMarker: tells a player with a sound that their attack did damage.
// scoring/combat.cs calls it. See config/hud.cs.
//-----------------------------------------------------------------------------

// %client damaged an enemy with %sourceObject. A ram with a vehicle gives no
// marker.
function IDRHitMarker::hit(%client, %sourceObject)
{
	if (!isObject(%client) || !isObject(%sourceObject))
		return;
	%className = %sourceObject.getClassName();
	if (%className $= "WheeledVehicle" || %className $= "FlyingVehicle")
		return;
	if (getSimTime() - %client.idrHitMarkerTime < $IDR::HitMarker::MinMS)
		return;
	%client.idrHitMarkerTime = getSimTime();

	if (isObject($IDR::HitMarker::Sound))
		%client.play2D(nameToID($IDR::HitMarker::Sound));
}
