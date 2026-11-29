//-----------------------------------------------------------------------------
// IDRShop (display): the shop items on the bricks of the spawn room.
//
// SHOP ITEM: the item of a brick in the spawn room (from the BLS file or from
// the wrench). The brick sets its item with fxDTSBrick::setItem, also during a
// load. The package at the end of this file records each such item in the
// IDRShop_Items set. The field %item.idrShop is true for a shop item.
//
// NAMETAG: the price. All clients get the same shape name (the server cannot
// show a different one to each player, tested 2026-11-28). Thus, the state of
// one player ("Owned") is in a centerprint that shows while the player aims at
// the item.
//
// SPIN: the "rotate" field of the Item object. The server sends it to each
// client, and the standard game client turns the item. Thus, the movement is
// smooth and needs no network traffic. The engine sets the speed, and the item
// turns around the origin of its model (the middle of its brick here), not
// around its visual center. A server-side spin was tested and was choppy (user
// decision, 2026-11-28).
//
// The stock engine source shows that the server sends "rotate" only with the
// first update of an item (not tested in Blockland). Thus, after a live load of
// this file, use /reloadSpawn.
//-----------------------------------------------------------------------------

// Globals and global schedules stay after a server stop and start in the same
// game process, and this file runs again at every server start.
cancel($IDR::Shop::LookSchedule);

//-----------------------------------------------------------------------------
// Shop items
//-----------------------------------------------------------------------------

// All bricks of the spawn room are at or above this height, and the track is far
// below it. A brick that an admin plants in the room also counts.
function IDRShop::isRoomBrick(%brick)
{
	return getWord(%brick.getPosition(), 2) >= $IDR::SpawnRoom::HeightOffset - $IDR::SpawnRoom::KillDepth;
}

// Moves %item to its shop pose. Call only when the item is in the pose that the
// brick gave it. The base game puts the center of the item box at the brick.
// This function puts the origin of the model there, because the item turns
// around its origin, and it lifts the item.
function IDRShop::place(%item)
{
	%position = %item.getPosition();
	%center = %item.getWorldBoxCenter();
	%x = mFloatLength(getWord(%center, 0), 3);
	%y = mFloatLength(getWord(%center, 1), 3);
	%z = mFloatLength(getWord(%position, 2) + $IDR::Shop::ItemLift, 3);
	%item.setTransform(%x SPC %y SPC %z SPC "0 0 1 0");
	// The point at which players aim. It does not move when the item turns.
	%item.idrAim = %x SPC %y SPC (getWord(%center, 2) + $IDR::Shop::ItemLift);
}

function IDRShop::setNameTag(%item)
{
	%name = %item.getDatablock().getName();
	%color = $IDR::Shop::NameColor;
	if (!IDRShop::isListed(%name))
	{
		%text = $IDR::Shop::NoPriceText;
		%color = $IDR::Shop::NoPriceColor;
	}
	else if ($IDR::ShopRow::Price[%name] == 0)
	{
		%text = "Free";
		%color = $IDR::Shop::FreeColor;
	}
	else
		%text = IDRShop::priceText($IDR::ShopRow::Price[%name]);

	%item.setShapeName(%text, 8564862);
	%item.setShapeNameColor(%color);
	%item.setShapeNameDistance($IDR::Shop::NameDistance);
}

// Makes the item of %brick a shop item, if the brick is in the spawn room and
// has an item.
function IDRShop::register(%brick)
{
	if (!isObject(%brick) || !isObject(%brick.item) || !IDRShop::isRoomBrick(%brick))
		return;
	if (!isObject(IDRShop_Items))
	{
		new SimSet(IDRShop_Items);
		RootGroup.add(IDRShop_Items);
	}
	%item = %brick.item;
	if (!%item.idrShop)
	{
		%item.idrShop = true;
		%item.rotate = true;
		IDRShop::place(%item);
	}
	IDRShop_Items.add(%item);
	IDRShop::setNameTag(%item);
}

// Registers all items of the spawn room bricks again. Returns the number of shop
// items.
function IDRShop::registerAll()
{
	%count = IDRSpawnRoom::brickCount();
	for (%i = 0; %i < %count; %i++)
		IDRShop::register($IDR::SpawnRoom::BrickSet.getObject(%i));
	if (!isObject(IDRShop_Items))
		return 0;
	return IDRShop_Items.getCount();
}

//-----------------------------------------------------------------------------
// Aim and information centerprint
//-----------------------------------------------------------------------------

// Returns the shop item at which %player aims, or 0. An item in the view comes
// before the brick behind it. A brick hides the items behind it.
function IDRShop::aim(%player)
{
	if (!isObject(IDRShop_Items))
		return 0;
	%eye = %player.getEyePoint();
	%direction = %player.getEyeVector();
	%reach = $IDR::Shop::AimDistance;
	%end = vectorAdd(%eye, vectorScale(%direction, %reach));
	%brickItem = 0;
	%ray = containerRayCast(%eye, %end, $TypeMasks::FxBrickObjectType, %player);
	%brick = firstWord(%ray);
	if (isObject(%brick))
	{
		%reach = vectorDist(%eye, getWords(%ray, 1, 3));
		if (isObject(%brick.item) && %brick.item.idrShop)
			%brickItem = %brick.item;
	}

	%best = 0;
	%bestAlong = %reach;
	%count = IDRShop_Items.getCount();
	for (%i = 0; %i < %count; %i++)
	{
		%item = IDRShop_Items.getObject(%i);
		%center = %item.idrAim;
		// The distance along the view to the point nearest to the item.
		%along = vectorDot(vectorSub(%center, %eye), %direction);
		if (%along < 0 || %along > %bestAlong)
			continue;
		%nearest = vectorAdd(%eye, vectorScale(%direction, %along));
		if (vectorDist(%center, %nearest) > $IDR::Shop::AimRadius)
			continue;
		%best = %item;
		%bestAlong = %along;
	}
	if (isObject(%best))
		return %best;
	return %brickItem;
}

// Returns %price for the centerprint of %client: in the price color, or in the
// "cannot pay" color if the player does not have enough points.
function IDRShop::coloredPrice(%client, %price)
{
	%color = $IDR::Shop::PriceColor;
	if (IDRShop::points(%client) < %price)
		%color = $IDR::Shop::CannotPayColor;
	return %color @ IDRShop::priceText(%price);
}

// Returns %text in the color %hex (a hex color) with a line below it. The format
// of the game has no underline tag, but it underlines a link. The link has the
// color of the name. It does nothing in the game, because the player has no mouse
// pointer there.
function IDRShop::underline(%text, %hex)
{
	return "<linkcolor:" @ %hex @ "><linkcolorhl:" @ %hex @ "><a:idrshop><color:" @ %hex @ ">" @ %text @ "</a>";
}

// Returns the centerprint of %item for %client: the name, and below it the state
// of this player. The name of an item that the player owns, or that is free, is
// in the owned color and has a line below it.
function IDRShop::infoText(%client, %item)
{
	%data = %item.getDatablock();
	%name = %data.getName();
	%title = IDRShop::displayName(%data);
	if (!IDRShop::isListed(%name))
		%detail = $IDR::Shop::NoPriceTextColor @ $IDR::Shop::NoPriceText;
	else
	{
		%price = $IDR::ShopRow::Price[%name];
		%max = $IDR::ShopRow::Max[%name];
		%owned = IDRShop::ownedCount(%client, %name);
		// A free item has an owned count of %max. The name and the state have one color.
			%hex = %owned >= %max ? $IDR::Shop::OwnedHex : $IDR::Shop::PartOwnedHex;
		if (%owned > 0)
			%title = IDRShop::underline(%title, %hex);
		if (%price == 0)
			%detail = $IDR::Shop::OwnedColor @ "Free";
		else if (%owned >= %max)
		{
			%detail = "<color:" @ %hex @ ">" @ "Own";
			if (%max > 1)
				%detail = %detail SPC %owned @ "/" @ %max;
		}
		else if (%owned > 0)
			%detail = "<color:" @ %hex @ ">Own" SPC %owned @ "/" @ %max @ " <color:ffffff>- " @ IDRShop::coloredPrice(%client, %price);
		else
			%detail = IDRShop::coloredPrice(%client, %price);
	}
	return $IDR::Shop::TitleStyle @ %title @ "\n" @ $IDR::Shop::DetailStyle @ %detail;
}

// Shows, updates or removes the information centerprint of %client.
function IDRShop::updateLook(%client)
{
	%player = %client.player;
	if (!isObject(%player) || !%player.inSpawnRoom || %player.getState() $= "Dead" || IDRStartWait::isWaiting(%client))
	{
		// No clear: another centerprint (the Start Racing countdown) can be on
		// the screen now. Ours ends by itself.
		%client.idrShopLook = "";
		return;
	}
	%item = IDRShop::aim(%player);
	// A shop message is on the screen. It stays until its time ends, or until the
	// player aims at another weapon.
	if (getSimTime() < %client.idrShopHoldUntil)
	{
		if (!isObject(%item) || %item.getDatablock().getName() $= %client.idrShopHoldName)
			return;
		%client.idrShopHoldUntil = 0;
	}

	if (!isObject(%item))
	{
		if (%client.idrShopLook !$= "")
			commandToClient(%client, 'clearCenterPrint');
		%client.idrShopLook = "";
		return;
	}
	%text = IDRShop::infoText(%client, %item);
	// Send a change at once. Send the same text again before it ends.
	if (%text $= %client.idrShopLook && getSimTime() - %client.idrShopLookTime < 1000)
		return;
	%client.idrShopLook = %text;
	%client.idrShopLookTime = getSimTime();
	commandToClient(%client, 'centerPrint', %text, 2);
}

// A plain name (no namespace), so that schedule() can call it.
function IDRShop_lookTick()
{
	cancel($IDR::Shop::LookSchedule);
	%count = ClientGroup.getCount();
	for (%i = 0; %i < %count; %i++)
		IDRShop::updateLook(ClientGroup.getObject(%i));
	$IDR::Shop::LookSchedule = schedule($IDR::Shop::LookCheckMS, 0, "IDRShop_lookTick");
}

//-----------------------------------------------------------------------------
// Brick hooks: find the shop items
//-----------------------------------------------------------------------------

package IDRShopDisplay
{
	// The load and the wrench set the item of a brick with this method. It
	// deletes the old item and makes a new one.
	function fxDTSBrick::setItem(%brick, %data, %client)
	{
		Parent::setItem(%brick, %data, %client);
		IDRShop::register(%brick);
	}

	// Also runs during setItemDirection. The base function puts the item at the
	// brick again, so move it to the shop pose after that.
	function fxDTSBrick::setItemPosition(%brick, %side)
	{
		Parent::setItemPosition(%brick, %side);
		%item = %brick.item;
		// The base function does nothing for a side that does not exist.
		if (isObject(%item) && %item.idrShop && %side >= 0 && %side <= 5)
			IDRShop::place(%item);
	}
};
activatePackage(IDRShopDisplay);

// For a load of this file while a spawn room exists.
IDRShop::registerAll();
IDRShop_lookTick();
