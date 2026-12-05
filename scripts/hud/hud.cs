//-----------------------------------------------------------------------------
// IDRHud: the HUD at the bottom of the screen of each member of the gamemode
// minigame. format.cs builds the text. All values are in config/hud.cs.
//
// A poll finds changes of health, vehicle, ammo, reload and score, so no hook is
// necessary for each of them. It sends a message only when the text changes, or
// when the last message is old.
//
// The package at the end of this file keeps other bottomprints away from the
// HUD:
//   - The ammo displays of Weapon_AEBase and Weapon_Grenades do not show for
//     members. The HUD shows the ammo.
//   - An empty bottomprint (Weapon_AEBase sends one when a gun goes away and at a
//     death) only updates the HUD.
//   - Another bottomprint with a time (for example, the reset countdown of
//     Slayer) shows, and the HUD waits for that time.
// It also records each gain of points, for the "+points" after the score. Only
// incScore counts as a gain. setScore (purchases, /setScore, loading the saved
// score) does not.
//
// State on the client:
//   idrHudText, idrHudTime   the last message and when it went out
//   idrHudHoldUntil          the HUD sends nothing before this time
//   idrGain, idrGainUntil    the points of the "+points", and when they go away
//
// This add-on must activate its package after the weapon add-ons, shop/* and
// persistence/* (see server.cs).
//-----------------------------------------------------------------------------

function IDRHud::update(%client)
{
	if (!isObject(%client) || !IDRMinigame::isMember(%client))
		return;
	%now = getSimTime();
	if (%now < %client.idrHudHoldUntil)
		return;
	%text = IDRHud::compose(%client);
	if (%text $= %client.idrHudText && %now - %client.idrHudTime < $IDR::HUD::ResendMS)
		return;
	%client.idrHudText = %text;
	%client.idrHudTime = %now;
	// Not %client.bottomPrint, which the package below watches.
	commandToClient(%client, 'bottomPrint', %text, $IDR::HUD::HoldSeconds, true);
}

function IDRHud::addGain(%client, %points)
{
	%now = getSimTime();
	if (%now >= %client.idrGainUntil)
		%client.idrGain = 0;
	%client.idrGain += %points;
	%client.idrGainUntil = %now + $IDR::HUD::GainMS;
}

// A plain function, because schedule() calls it by its name.
function IDRHud_tick()
{
	cancel($IDR::HUD::Schedule);
	%count = ClientGroup.getCount();
	for (%i = 0; %i < %count; %i++)
		IDRHud::update(ClientGroup.getObject(%i));
	$IDR::HUD::Schedule = schedule($IDR::HUD::PollMS, 0, "IDRHud_tick");
}

package IDRHud
{
	// The ammo display of Weapon_AEBase.
	function Player::baadDisplayAmmo(%player, %image)
	{
		if (!isObject(%player.client) || !IDRMinigame::isMember(%player.client))
			return Parent::baadDisplayAmmo(%player, %image);
		IDRHud::update(%player.client);
	}

	// The ammo display of Weapon_Grenades. The parent starts a loop that sends
	// it again and again.
	function Player::WeaponAmmoPrint(%player, %client, %slot, %tool)
	{
		if (!IDRMinigame::isMember(%client))
			return Parent::WeaponAmmoPrint(%player, %client, %slot, %tool);
		cancel(%player.weaponAmmoPrintSched);
		IDRHud::update(%client);
	}

	function GameConnection::bottomPrint(%client, %text, %time, %hideBar)
	{
		if (IDRMinigame::isMember(%client))
		{
			if (%text $= "")
			{
				IDRHud::update(%client);
				return;
			}
			if (%time > 0)
			{
				%client.idrHudHoldUntil = getSimTime() + %time * 1000;
				%client.idrHudText = "";
			}
		}
		return Parent::bottomPrint(%client, %text, %time, %hideBar);
	}

	function GameConnection::incScore(%client, %points)
	{
		// The real gain can be more than %points (see scoring/leader_bonus.cs).
		%before = %client.score;
		Parent::incScore(%client, %points);
		%gain = %client.score - %before;
		if (%gain > 0 && IDRMinigame::isMember(%client))
		{
			IDRHud::addGain(%client, %gain);
			IDRHud::update(%client);
		}
	}
};
activatePackage(IDRHud);

// A global schedule stays after a server stop and start in the same game
// process, and this file runs again at every server start.
cancel($IDR::HUD::Schedule);
$IDR::HUD::Schedule = schedule($IDR::HUD::PollMS, 0, "IDRHud_tick");
