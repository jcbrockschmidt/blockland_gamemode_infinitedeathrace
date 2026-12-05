//-----------------------------------------------------------------------------
// IDRVehicleColor: the color of the vehicle of a player.
//
// The spawn room has color panels, with the design of the garages of the
// Speed-Kart game mode: one 1x1F brick for each opaque paint color, with the
// event onActivate -> Self -> ChooseVehicleColor. A click on a brick selects the
// paint color of that brick. The next vehicle of the player has that color (see
// IDRVehicleSpawn::spawnAt). A player with no selection gets a random color. A
// transparent color cannot be selected.
//
// The event takes the color from the brick, not from a parameter. Thus, the
// color stays correct when the save loader maps the brick colors to a different
// colorset.
//
// The selection is a colorset index, in the save field "vehicleColor" (see
// persistence/player_data.cs). A player with no save data keeps it in
// %client.idrVehicleColor until they leave.
//-----------------------------------------------------------------------------

// The last argument: the engine adds the client that caused the event.
registerOutputEvent("fxDTSBrick", "ChooseVehicleColor", "", 1);

// Returns true if the color %color ("r g b a") can be a vehicle color. Unused
// colorset slots have alpha 0, so the function also rejects them.
function IDRVehicleColor::isOpaque(%color)
{
	return getWord(%color, 3) >= 1;
}

// Selects the paint color %colorID for the vehicles of %client.
function IDRVehicleColor::set(%client, %colorID)
{
	%client.idrVehicleColor = %colorID;
	if (isObject(%client.idrSave))
		IDRSave::set(%client.idrSave, "vehicleColor", %colorID);
}

// Returns the selected color of %client as "r g b a", or "" if the player has no
// selection, or if the color at the saved index is not opaque.
function IDRVehicleColor::get(%client)
{
	if (isObject(%client.idrSave))
		%colorID = IDRSave::get(%client.idrSave, "vehicleColor");
	else
		%colorID = %client.idrVehicleColor;
	if (%colorID $= "")
		return "";
	%color = getColorIDTable(%colorID);
	if (!IDRVehicleColor::isOpaque(%color))
		return "";
	return %color;
}

// Returns the color %color ("r g b a", each 0 to 1) as "rrggbb", for a
// "<color:...>" tag.
function IDRVehicleColor::hex(%color)
{
	%digits = "0123456789abcdef";
	%hex = "";
	for (%i = 0; %i < 3; %i++)
	{
		%byte = mFloor(mClampF(getWord(%color, %i), 0, 1) * 255 + 0.5);
		%hex = %hex @ getSubStr(%digits, mFloor(%byte / 16), 1) @ getSubStr(%digits, %byte % 16, 1);
	}
	return %hex;
}

function fxDTSBrick::ChooseVehicleColor(%brick, %client)
{
	if (!isObject(%client))
		return;
	%colorID = %brick.getColorID();
	// A builder can put the event on a transparent brick.
	if (!IDRVehicleColor::isOpaque(getColorIDTable(%colorID)))
		return;
	IDRVehicleColor::set(%client, %colorID);
	%hex = IDRVehicleColor::hex(getColorIDTable(%colorID));
	commandToClient(%client, 'centerPrint', $IDR::VehicleColor::MessageFont @ "<color:" @ %hex @ ">" @ $IDR::VehicleColor::Message, $IDR::VehicleColor::MessageSeconds);
	echo("Infinite Death Race:" SPC %client.getPlayerName() SPC "selected vehicle color" SPC %colorID);
}
