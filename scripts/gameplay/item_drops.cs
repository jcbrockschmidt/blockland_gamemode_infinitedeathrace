//-----------------------------------------------------------------------------
// IDRItemDrops: what a drop does. It replaces serverCmdDropTool for the drop of
// one inventory slot.
//
// IN THE SPAWN ROOM (%player.inSpawnRoom): the item leaves the slot. No item
// object is made, so items cannot pile up in the room.
//
// ON THE TRACK: the code looks along the eye vector, up to
// $IDR::Drop::GiveDistance. If the first thing that the ray hits is a player
// (not a brick or a bot) who is a racer, is alive, and has a free slot, the item
// goes to that player. The target must not carry the item already. Otherwise a
// gun becomes a static gun pickup on the track (see gun_pickup.cs). If it cannot
// (a grenade, or no brick under the player), the base drop makes a world item. An
// item of $IDR::Gun::NoDrop (a melee weapon) is not dropped on the track, and a
// player cannot drop it (but can give it to another player).
//
// A player who waits for Start Racing cannot drop. An item that cannot be
// dropped (canDrop) is not dropped, as in the base game.
//-----------------------------------------------------------------------------

// Returns the player that %player looks at, within $IDR::Drop::GiveDistance, or 0.
// Only a player counts: a brick or a static shape in front of it stops the ray.
function IDRItemDrops::aimTarget(%player)
{
	%eye = %player.getEyePoint();
	%end = vectorAdd(%eye, vectorScale(%player.getEyeVector(), $IDR::Drop::GiveDistance));
	%mask = $TypeMasks::PlayerObjectType | $TypeMasks::FxBrickAlwaysObjectType | $TypeMasks::StaticShapeObjectType | $TypeMasks::StaticObjectType;
	%hit = firstWord(containerRayCast(%eye, %end, %mask, %player));
	if (!isObject(%hit) || %hit.getClassName() !$= "Player")
		return 0;
	return %hit;
}

// Gives the item of slot %position of %player to %target. Returns true if it did.
// Returns false (and changes nothing) if the target cannot take it now.
function IDRItemDrops::give(%player, %position, %target)
{
	%client = %player.client;
	%targetClient = %target.client;
	if (!isObject(%targetClient) || !IDRMinigame::isMember(%client) || !IDRMinigame::isMember(%targetClient))
		return false;
	if (%target.getState() $= "Dead" || IDRStartWait::isWaiting(%targetClient))
		return false;

	%data = %player.tool[%position];
	// A player who has the item already gets a normal drop.
	if (IDRInventory::findSlot(%target, %data) >= 0)
		return false;
	%slot = IDRInventory::freeSlot(%target);
	if (%slot < 0)
		return false;

	// Copy the state of the item before the dropper loses the slot. First put the
	// held image away, as the weapon code can change the ammo at that time.
	IDRInventory::unmountHeld(%player, %position);
	if (IDRInventory::usesCharges(%data))
		%target.weaponCharges[%slot] = IDRInventory::charges(%player, %position);
	else
		IDRInventory::copyAmmo(%player, %position, %target, %slot, %data);

	IDRInventory::removeTool(%player, %position);
	IDRInventory::putTool(%target, %slot, %data);

	%name = IDRShop::displayName(%data);
	messageClient(%client, '', "\c2You gave" SPC %name SPC "to" SPC %targetClient.getPlayerName() @ ".");
	messageClient(%targetClient, '', "\c2" @ %client.getPlayerName() SPC "gave you" SPC %name @ ".");
	echo("Infinite Death Race:" SPC %client.getPlayerName() SPC "gave" SPC %data.getName() SPC "to" SPC %targetClient.getPlayerName());
	return true;
}

package IDRItemDrops
{
	function serverCmdDropTool(%client, %position)
	{
		if (IDRStartWait::isWaiting(%client))
			return;
		%player = %client.player;
		%data = 0;
		if (isObject(%player))
			%data = %player.tool[%position];
		// No item, or an item that cannot be dropped: the base game decides (it
		// does nothing for these).
		if (!isObject(%data) || %data.canDrop != 1)
		{
			Parent::serverCmdDropTool(%client, %position);
			return;
		}

		if (%player.inSpawnRoom)
		{
			IDRInventory::removeTool(%player, %position);
			return;
		}

		// A melee weapon stays with the player.
		if (IDRGunPickups::isNoDrop(%data))
			return;

		%target = IDRItemDrops::aimTarget(%player);
		if (isObject(%target) && IDRItemDrops::give(%player, %position, %target))
			return;
		// No target: the item becomes a static pickup on the track.
		if (IDRGunPickups::dropOnTrack(%player, %position))
			return;
		Parent::serverCmdDropTool(%client, %position);
	}
};
activatePackage(IDRItemDrops);
