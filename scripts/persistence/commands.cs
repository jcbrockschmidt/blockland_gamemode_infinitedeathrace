//-----------------------------------------------------------------------------
// IDRStats and IDRDataReset: the stat counters, /stats and /resetPlayerData.
//
//   /stats [player name]            shows the stats of you, or of the named
//                                   player, also of a player who is not in the
//                                   game. Each player can use it.
//   /resetPlayerData <player name>  admins only. Deletes all save data of the
//                                   named player, after an "Are you sure?"
//                                   dialog.
//
// A part of the name is sufficient, but it must match only one player (see
// util/commands.cs). /resetPlayerData works only on players who are in the
// game.
//
// SAVED PLAYERS: /stats finds a player who is not in the game by the name in the
// save file, only in the folder of the type of this server (see player_data.cs).
// It looks in this order: a full name in the game, a full saved name, a part of a
// name in the game, a part of a saved name. It only reads: it writes no file and
// adds nothing to the save cache.
//
// COUNTERS: save fields (see player_data.cs). The code that handles each event
// calls IDRStats::count or IDRStats::recordSpree (scoring/combat.cs). A counter
// changes only the save data in memory, so it costs no file write.
//   playerKills        kills of players. A kill that the player gets because of
//                      earlier damage (water, crash) counts too.
//   botKills           kills of bots
//   deaths             all deaths in the gamemode minigame
//   vehiclesDestroyed  vehicles of other players and of bots
//   bestKillSpree      the most kills in one life, bots included. The number is
//                      from the "Bonus Kills" module of Slayer. While an admin
//                      turns that module off, it does not change.
// /stats also shows purchases (shop/purchase.cs), the owned items, the points,
// the playtime, firstJoin and lastSeen. For a player in the game, "Last seen" is
// "now".
//-----------------------------------------------------------------------------

//-----------------------------------------------------------------------------
// Counters
//-----------------------------------------------------------------------------

// Adds 1 to the counter %key of %client. A client with no save data counts
// nothing.
function IDRStats::count(%client, %key)
{
	%save = %client.idrSave;
	if (!isObject(%save))
		return;
	IDRSave::set(%save, %key, IDRSave::addInt(IDRSave::get(%save, %key), 1));
}

// Records the kill spree of the living player of %client, if it is the best one.
// Call after Slayer counted the kill.
function IDRStats::recordSpree(%client)
{
	%save = %client.idrSave;
	if (!isObject(%save) || !isObject(%client.player))
		return;
	%spree = %client.player.killSpree + 0;
	if (%spree > IDRSave::get(%save, "bestKillSpree"))
		IDRSave::set(%save, "bestKillSpree", %spree);
}

//-----------------------------------------------------------------------------
// The target of /stats among the saved players (see util/commands.cs for the
// players in the game)
//-----------------------------------------------------------------------------

// Returns the matches of %name among the saved players who are not in the game.
// "exact" and "part" are save data objects. New objects go into the group %temp
// (see IDRSave::listOffline).
function IDRStats::matchSaved(%name, %temp)
{
	%matches = IDRCommand::newMatches();
	%list = IDRSave::listOffline(%temp);
	%count = %list.getCount();
	for (%i = 0; %i < %count; %i++)
	{
		%data = %list.getObject(%i);
		IDRCommand::addMatch(%matches, %data, IDRSave::get(%data, "name"), %name);
	}
	%list.delete();
	return %matches;
}

//-----------------------------------------------------------------------------
// /stats
//-----------------------------------------------------------------------------

// Returns %seconds as hours and minutes.
function IDRStats::durationText(%seconds)
{
	%hours = mFloor(%seconds / 3600);
	%minutes = mFloor((%seconds - %hours * 3600) / 60);
	return %hours SPC "h" SPC %minutes SPC "min";
}

// Sends the header "Items owned (N):" and the bought items in the save data %data
// to %client, one in each chat line. N is the number of kinds of item in the list.
// Free items are not in the list, because each player has them. An item that the
// shop no longer sells is not in the list.
function IDRStats::sendItems(%client, %data)
{
	// First count the kinds, for the header. Then send them in the same order.
	%count = 0;
	for (%pass = 0; %pass < 2; %pass++)
	{
		%keyCount = IDRSave::keyCount(%data);
		for (%i = 0; %i < %keyCount; %i++)
		{
			%key = IDRSave::keyAt(%data, %i);
			if (getSubStr(%key, 0, 6) !$= "owned_")
				continue;
			%name = getSubStr(%key, 6, strlen(%key) - 6);
			if (!IDRShop::isListed(%name) || !isObject(%name))
				continue;
			%owned = getMin(IDRSave::get(%data, %key), $IDR::ShopRow::Max[%name]);
			if (%owned < 1)
				continue;
			if (%pass == 0)
			{
				%count++;
				continue;
			}
			%item = IDRShop::displayName(nameToID(%name));
			if (%owned > 1)
				%item = %item SPC "x" @ %owned;
			messageClient(%client, '', "\c3    " @ %item);
		}
		if (%pass == 0)
			messageClient(%client, '', "\c6Items owned (\c3" @ %count @ "\c6):");
	}
	if (%count == 0)
		messageClient(%client, '', "\c3    none");
}

// Sends the save data %data of the player %name to %client. %lastSeen is the text
// after "Last seen:".
function IDRStats::send(%client, %data, %name, %lastSeen)
{
	messageClient(%client, '', $IDR::Stats::TitleStyle @ "\c6Stats of\c3" SPC %name @ "\c6:");
	messageClient(%client, '', "\c6Playtime:\c3" SPC IDRStats::durationText(IDRSave::playtime(%data)));
	// Only the date of each "date time" value.
	messageClient(%client, '', "\c6First join:\c3" SPC getWord(IDRSave::get(%data, "firstJoin"), 0) SPC "\c6 Last seen:\c3" SPC %lastSeen);
	messageClient(%client, '', "\c6Points:\c3" SPC IDRSave::get(%data, "currentPoints") SPC "\c6 All-time:\c3" SPC IDRSave::get(%data, "allTimePoints"));
	messageClient(%client, '', "\c6Player kills:\c3" SPC IDRSave::get(%data, "playerKills") SPC "\c6 Bot kills:\c3" SPC IDRSave::get(%data, "botKills") SPC "\c6 Deaths:\c3" SPC IDRSave::get(%data, "deaths"));
	messageClient(%client, '', "\c6Vehicles destroyed:\c3" SPC IDRSave::get(%data, "vehiclesDestroyed") SPC "\c6 Best kill spree:\c3" SPC IDRSave::get(%data, "bestKillSpree"));
	IDRStats::sendItems(%client, %data);
}

// Sends the stats of %target, a player in the game, to %client.
function IDRStats::showOnline(%client, %target)
{
	if (!isObject(%target.idrSave))
	{
		messageClient(%client, '', "\c3" @ %target.getPlayerName() SPC "\c0has no save data.");
		return;
	}
	echo("Infinite Death Race: /stats by" SPC %client.getPlayerName() SPC "for" SPC %target.getPlayerName());
	IDRStats::send(%client, %target.idrSave, %target.getPlayerName(), "now");
}

// Sends the stats in the save data %data of a player who is not in the game to
// %client.
function IDRStats::showSaved(%client, %data)
{
	%name = IDRSave::get(%data, "name");
	echo("Infinite Death Race: /stats by" SPC %client.getPlayerName() SPC "for" SPC %name SPC "(not in the game)");
	IDRStats::send(%client, %data, %name, getWord(IDRSave::get(%data, "lastSeen"), 0));
}

// Finds the player %name for /stats, in the game or saved, and sends the stats to
// %client. If no player or more than one player matches, tells %client.
function IDRStats::showByName(%client, %name)
{
	%online = IDRCommand::matchOnline(%name);
	// The temporary save data objects of this call.
	%temp = new SimGroup();
	%saved = 0;
	// A full name in the game needs no search in the files.
	if (%online.exactCount != 1)
		%saved = IDRStats::matchSaved(%name, %temp);

	if (%online.exactCount == 1)
		IDRStats::showOnline(%client, %online.exact);
	else if (%online.exactCount == 0 && %saved.exactCount == 1)
		IDRStats::showSaved(%client, %saved.exact);
	else if (%online.partCount == 1)
		IDRStats::showOnline(%client, %online.part);
	else if (%online.partCount > 1)
		IDRCommand::tellNoMatch(%client, %online, %name);
	else if (%saved.partCount == 1)
		IDRStats::showSaved(%client, %saved.part);
	else
		IDRCommand::tellNoMatch(%client, %saved, %name);

	%online.delete();
	if (isObject(%saved))
		%saved.delete();
	%temp.delete();
}

function serverCmdStats(%client, %word0, %word1, %word2, %word3, %word4)
{
	%now = getSimTime();
	if (%client.idrStatsTime !$= "" && %now - %client.idrStatsTime < $IDR::Stats::CooldownMS)
	{
		%wait = mCeil(($IDR::Stats::CooldownMS - (%now - %client.idrStatsTime)) / 1000);
		messageClient(%client, '', "\c6Wait\c3" SPC %wait SPC "\c6s before you use /stats again.");
		return;
	}
	%client.idrStatsTime = %now;

	%name = IDRCommand::joinWords(%word0, %word1, %word2, %word3, %word4);
	if (%name $= "")
		IDRStats::showOnline(%client, %client);
	else
		IDRStats::showByName(%client, %name);
}

//-----------------------------------------------------------------------------
// /resetPlayerData
//
// The command keeps the target on the admin client until the admin answers the
// dialog:
//   %client.idrResetTarget   the target client
//   %client.idrResetPath     the save file of the target. The BL_ID is not
//                            sufficient, because all LAN clients have the same.
//   %client.idrResetTime     sim time of the dialog
// The confirmation checks all conditions again, and removes these fields first.
// Thus, one dialog gives at most one reset. A "No" sends nothing that this code
// uses, so nothing changes.
//-----------------------------------------------------------------------------

function serverCmdResetPlayerData(%client, %word0, %word1, %word2, %word3, %word4)
{
	if (!IDRCommand::requireAdmin(%client, "resetPlayerData"))
		return;
	// An earlier dialog must not stay valid.
	%client.idrResetTarget = "";
	%client.idrResetPath = "";

	%name = IDRCommand::joinWords(%word0, %word1, %word2, %word3, %word4);
	if (%name $= "")
	{
		// No "<" in this text: the chat reads it as the start of a format tag.
		messageClient(%client, '', "\c6Use: /resetPlayerData PLAYER NAME");
		return;
	}
	%target = IDRCommand::findTarget(%client, %name);
	if (!isObject(%target))
		return;
	if (!isObject(%target.idrSave))
	{
		messageClient(%client, '', "\c3" @ %target.getPlayerName() SPC "\c0has no save data. Nothing changed.");
		return;
	}

	%client.idrResetTarget = %target;
	%client.idrResetPath = %target.idrSave.path;
	%client.idrResetTime = getSimTime();
	%text = "Are you sure? This deletes ALL data of" SPC %target.getPlayerName() SPC "(BL_ID" SPC %target.getBLID() @ "): points, items and stats. This is permanent.";
	commandToClient(%client, 'MessageBoxYesNo', "Reset player data", %text, 'IDRResetPlayerConfirm');
}

// The admin clicked Yes. Any client can send this command at any time, so check
// everything.
function serverCmdIDRResetPlayerConfirm(%client)
{
	%path = %client.idrResetPath;
	if (%path $= "")
		return;
	%target = %client.idrResetTarget;
	%time = %client.idrResetTime;
	%client.idrResetTarget = "";
	%client.idrResetPath = "";
	%client.idrResetTime = "";

	if (!%client.isAdmin)
		%reason = "Only an admin can use /resetPlayerData.";
	else if (getSimTime() - %time > $IDR::DataReset::ConfirmTimeoutMS)
		%reason = "The dialog is too old. Use /resetPlayerData again.";
	else if (!isObject(%target) || !isObject(%target.idrSave) || %target.idrSave.path !$= %path)
		%reason = "That player left the game. Nothing changed.";

	if (%reason !$= "")
	{
		echo("Infinite Death Race: /resetPlayerData refused for" SPC %client.getPlayerName() @ ":" SPC %reason);
		messageClient(%client, '', "\c0" @ %reason);
		return;
	}
	IDRDataReset::apply(%client, %target);
}

// Deletes the data of %target, who has save data, and puts the player back in the
// spawn room. Call only after all checks.
function IDRDataReset::apply(%admin, %target)
{
	// A buy dialog from before the reset must not do anything.
	%target.idrShopData = "";
	// Before the new body, so that the wait gives control and the view back.
	IDRStartWait::cancel(%target);

	%path = %target.idrSave.path;
	%written = IDRSave::reset(%target.idrSave);
	// Shows the new score, 0.
	IDRSave::sync(%target);
	// A new body has no items, and the loadout is empty now. The old body does not
	// die, so the new stats get no death.
	%target.spawnPlayer();

	echo("Infinite Death Race: /resetPlayerData by" SPC %admin.getPlayerName() SPC "(BL_ID" SPC %admin.getBLID() @ "): reset the data of" SPC %target.getPlayerName() SPC "(BL_ID" SPC %target.getBLID() @ "), file" SPC %path SPC "written=" @ %written);
	%note = "";
	if (!%written)
		%note = " The new file is not written yet. See the server console.";
	messageClient(%admin, '', "\c6All data of\c3" SPC %target.getPlayerName() SPC "\c6is deleted." @ %note);
	if (%target != %admin)
		messageClient(%target, '', "\c6An admin deleted all your data: points, items and stats.");
}
