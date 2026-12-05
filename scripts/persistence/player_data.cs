//-----------------------------------------------------------------------------
// IDRSave: one save file for each player (see config/persistence.cs).
//
// CATEGORIES: each type of server has its own folder, so that the types do not
// share data. The file name identifies the player:
//   internet/<BL_ID>.txt       the BL_ID stays when the player changes the name
//   lan/<name>_<hash>.txt      all LAN clients have the same BL_ID, so the LAN
//                              name identifies the player. <name> has only the
//                              letters and digits of the name, for people.
//                              <hash> is from the full name. Upper and lower
//                              case are equal.
//   singleplayer/player.txt    there is only one player
//
// FILE: one "key TAB value" line for each field. "version" is the first line and
// "end" is the last line. The code keeps keys that it does not know. Thus, an
// older build does not delete the fields of a newer one. Fields:
//   version, name (last seen), currentPoints, allTimePoints, playtimeSeconds,
//   firstJoin, lastSeen, purchases, pointsSpent,
//   playerKills, botKills, deaths, vehiclesDestroyed, bestKillSpree (stat
//   counters, see commands.cs),
//   owned_<item datablock> (one for each bought item, see shop/catalog.cs),
//   loadout (see spawn_room/loadout.cs),
//   vehicleColor (only after a selection, see spawn_room/vehicle_color.cs)
//
// CACHE: one ScriptObject for each save file, in the IDR_SaveCache group. The
// code loads it when the player connects and keeps it until the server closes.
// Thus, a player who joins again needs no read. %client.idrSave is the object of
// a connected player. Read and change fields with IDRSave::get and
// IDRSave::set.
//
// WRITES: a change only sets the "dirty" field. The code writes the file when
// the player leaves, when the server closes, and every FlushIntervalMS for dirty
// objects. After an important change (for example, a purchase), call
// IDRSave::write at once.
//
// POINTS: "currentPoints" is the Slayer score of the player. Every score change
// goes through GameConnection::setScore. While the player is in the gamemode
// minigame, each change goes to "currentPoints", and each gain also goes to
// "allTimePoints". The base game and Slayer set the score to 0 at a reset, a
// join, a leave and the end of the minigame. The code ignores the changes during
// those calls and then sets the saved score again.
//
// PLAYTIME: only time in the gamemode minigame counts. The cache object has the
// time at which the current period started. The code adds the elapsed time only
// when it needs the value or writes the file. Thus, playtime costs no writes of
// its own.
//
// LIMITS: on a LAN server, a player who changes the LAN name starts a new file,
// and a player can use the file of another player with the same name. Only the
// first of two connected players with the same file gets save data. A player who
// connects with the LAN name of another player gets a warning in the chat, but
// can stay. The score of a client is a number of 6 digits at most (base game),
// so points above 999999 are not exact.
//
// TESTS: a stand-in player (new GameConnection) never connects and its
// getBLID() is -1. Thus, it gets no save data and writes nothing. To test with
// one, set $IDR::Save::TestMode and the field idrTestKey (the file name) of the
// stand-in, then call IDRSave::attach.
//-----------------------------------------------------------------------------

$IDR::Save::Version = 1;
// The characters of a LAN name that can be in a file name.
$IDR::Save::NameChars = "abcdefghijklmnopqrstuvwxyz0123456789";
// Above 0 while the base game or Slayer changes scores for a reason that is not
// a gain or a loss of points.
$IDR::Save::Hold = 0;
$IDR::Save::WriteCount = 0;

//-----------------------------------------------------------------------------
// Fields
//-----------------------------------------------------------------------------

function IDRSave::get(%data, %key)
{
	return %data.val[%key];
}

function IDRSave::set(%data, %key, %value)
{
	if (!%data.has[%key])
	{
		%data.has[%key] = true;
		%data.keyName[%data.keyCount + 0] = %key;
		%data.keyCount++;
	}
	%data.val[%key] = %value;
	%data.dirty = true;
}

// Returns the number of fields of %data. keyAt() returns their names, in file
// order.
function IDRSave::keyCount(%data)
{
	return %data.keyCount + 0;
}

function IDRSave::keyAt(%data, %i)
{
	return %data.keyName[%i];
}

function IDRSave::setDefault(%data, %key, %value)
{
	if (!%data.has[%key])
		IDRSave::set(%data, %key, %value);
}

// Returns the sum of two whole numbers with all its digits. TorqueScript writes
// a decimal result above 999999 as "1e+06". The result of a bit operation has no
// such limit, but it cannot be negative.
function IDRSave::addInt(%a, %b)
{
	%sum = %a + %b;
	if (%sum < 0)
		return %sum;
	return %sum | 0;
}

// Gives %data the default value of each field that it does not have. These are
// the values of a new player.
function IDRSave::setDefaults(%data)
{
	IDRSave::setDefault(%data, "version", $IDR::Save::Version);
	IDRSave::setDefault(%data, "name", "");
	IDRSave::setDefault(%data, "currentPoints", 0);
	IDRSave::setDefault(%data, "allTimePoints", 0);
	IDRSave::setDefault(%data, "playtimeSeconds", 0);
	IDRSave::setDefault(%data, "firstJoin", getDateTime());
	IDRSave::setDefault(%data, "lastSeen", getDateTime());
	IDRSave::setDefault(%data, "purchases", 0);
	IDRSave::setDefault(%data, "pointsSpent", 0);
	IDRSave::setDefault(%data, "playerKills", 0);
	IDRSave::setDefault(%data, "botKills", 0);
	IDRSave::setDefault(%data, "deaths", 0);
	IDRSave::setDefault(%data, "vehiclesDestroyed", 0);
	IDRSave::setDefault(%data, "bestKillSpree", 0);
	IDRSave::setDefault(%data, "loadout", $IDR::Loadout::NewPlayer);
}

//-----------------------------------------------------------------------------
// File names
//-----------------------------------------------------------------------------

// Returns the save category of this server: "internet", "lan" or
// "singleplayer". A dedicated server cannot be a single player server (the base
// game makes it a LAN server).
function IDRSave::category()
{
	if ($Server::ServerType $= "SinglePlayer" && !$Server::Dedicated)
		return "singleplayer";
	if ($Server::LAN)
		return "lan";
	return "internet";
}

// Returns the file name (no extension) for the LAN name %name, or "" if the name
// is empty. A name can have characters that a file name cannot have.
function IDRSave::lanKey(%name)
{
	%name = strlwr(%name);
	if (%name $= "")
		return "";
	%readable = "";
	%length = strlen(%name);
	for (%i = 0; %i < %length && strlen(%readable) < 20; %i++)
	{
		%char = getSubStr(%name, %i, 1);
		if (strpos($IDR::Save::NameChars, %char) >= 0)
			%readable = %readable @ %char;
	}
	return %readable @ "_" @ getSubStr(sha1(%name), 0, 10);
}

// Returns the folder of the save files of this server type, with a "/" at the
// end.
function IDRSave::folder()
{
	%folder = $IDR::Save::Folder;
	if ($IDR::Save::TestMode)
		%folder = $IDR::Save::TestFolder;
	return %folder @ IDRSave::category() @ "/";
}

// Returns the path (no extension) of the save file of %client, or "" if the
// client can have no save data.
function IDRSave::basePath(%client)
{
	%category = IDRSave::category();
	%key = "";
	// A real client has a BL_ID, also on a LAN or single player server.
	%blid = %client.getBLID();
	if (%blid !$= "" && %blid >= 0)
	{
		if (%category $= "singleplayer")
			%key = "player";
		else if (%category $= "lan")
			%key = IDRSave::lanKey(%client.getPlayerName());
		else
			%key = %blid;
	}
	if ($IDR::Save::TestMode && %client.idrTestKey !$= "")
		%key = %client.idrTestKey;
	if (%key $= "")
		return "";
	return IDRSave::folder() @ %key;
}

//-----------------------------------------------------------------------------
// Files
//-----------------------------------------------------------------------------

// Returns true if the file can be read and has its last line.
function IDRSave::isCompleteFile(%path)
{
	%file = new FileObject();
	%complete = false;
	if (%file.openForRead(%path))
	{
		while (!%file.isEOF())
		{
			if (getField(%file.readLine(), 0) $= "end")
				%complete = true;
		}
		%file.close();
	}
	%file.delete();
	return %complete;
}

// Adds the fields of the file to %data. Returns false if the file cannot be
// read, or if its first line is not the version.
function IDRSave::readFile(%data, %path)
{
	%file = new FileObject();
	%ok = false;
	if (%file.openForRead(%path))
	{
		%line = %file.readLine();
		if (getField(%line, 0) $= "version")
		{
			%ok = true;
			IDRSave::set(%data, "version", getField(%line, 1));
			while (!%file.isEOF())
			{
				%line = %file.readLine();
				%key = getField(%line, 0);
				if (%key $= "" || %key $= "end")
					continue;
				%value = "";
				if (getFieldCount(%line) > 1)
					%value = getFields(%line, 1, getFieldCount(%line) - 1);
				IDRSave::set(%data, %key, %value);
			}
		}
		%file.close();
	}
	%file.delete();
	return %ok;
}

// Returns the cache object of the save file %base (a path with no extension).
// Loads the file if the cache does not have it. A player with no file gets the
// default values. Returns 0 if a file exists but cannot be read. The code must
// not replace such a file.
function IDRSave::load(%base)
{
	if (!isObject(IDR_SaveCache))
	{
		new SimGroup(IDR_SaveCache);
		RootGroup.add(IDR_SaveCache);
	}
	%data = IDR_SaveCache.byPath[%base];
	if (isObject(%data))
		return %data;

	%path = %base @ ".txt";
	%tmp = %base @ ".tmp";
	// A complete .tmp file exists only if the server stopped during a write. It
	// has the newest data.
	%source = IDRSave::isCompleteFile(%tmp) ? %tmp : %path;

	%data = new ScriptObject();
	%data.path = %path;
	%data.tmpPath = %tmp;
	%data.keyCount = 0;
	if (IDRSave::readFile(%data, %source))
	{
		%data.dirty = (%source $= %tmp);
		echo("Infinite Death Race: loaded save data from" SPC %source);
	}
	else if (isFile(%path))
	{
		error("Infinite Death Race: cannot read the save file" SPC %path @ ". The player gets no save data, and the file stays as it is.");
		%data.delete();
		return 0;
	}
	else
		echo("Infinite Death Race: no save file" SPC %path @ ", new player");

	IDRSave::setDefaults(%data);

	IDR_SaveCache.add(%data);
	IDR_SaveCache.byPath[%base] = %data;
	return %data;
}

// Returns a new SimSet with the save data of each player of this server type who
// is not in the game. The set does not own the objects: delete only the set.
// Objects from the save cache have the newest data. The other files are read
// into new objects in the group %temp, which the caller deletes. This function
// writes no file and adds nothing to the save cache.
function IDRSave::listOffline(%temp)
{
	%list = new SimSet();
	%folder = IDRSave::folder();
	if (isObject(IDR_SaveCache))
	{
		%count = IDR_SaveCache.getCount();
		for (%i = 0; %i < %count; %i++)
		{
			%data = IDR_SaveCache.getObject(%i);
			if (!isObject(%data.owner) && striPos(%data.path, %folder) == 0)
				%list.add(%data);
		}
	}

	%pattern = %folder @ "*.txt";
	for (%path = findFirstFile(%pattern); %path !$= ""; %path = findNextFile(%pattern))
	{
		%base = getSubStr(%path, 0, strlen(%path) - 4);
		if (isObject(IDR_SaveCache) && isObject(IDR_SaveCache.byPath[%base]))
			continue;
		%data = new ScriptObject() { keyCount = 0; };
		%temp.add(%data);
		if (!IDRSave::readFile(%data, %path))
			continue;
		IDRSave::setDefaults(%data);
		%list.add(%data);
	}
	return %list;
}

// Writes the file of %data now. It writes a .tmp file first and then copies it
// over the real file. Returns true if the real file is complete.
function IDRSave::write(%data, %reason)
{
	if (isObject(%data.owner))
	{
		IDRSave::set(%data, "name", %data.owner.getPlayerName());
		IDRSave::set(%data, "lastSeen", getDateTime());
	}

	%file = new FileObject();
	if (!%file.openForWrite(%data.tmpPath))
	{
		error("Infinite Death Race: cannot write" SPC %data.tmpPath);
		%file.delete();
		return false;
	}
	for (%i = 0; %i < %data.keyCount; %i++)
	{
		%key = %data.keyName[%i];
		%file.writeLine(%key TAB %data.val[%key]);
	}
	%file.writeLine("end" TAB 1);
	%file.close();
	%file.delete();

	if (isFile(%data.path))
		fileDelete(%data.path);
	fileCopy(%data.tmpPath, %data.path);
	if (!IDRSave::isCompleteFile(%data.path))
	{
		error("Infinite Death Race: the copy to" SPC %data.path SPC "failed. The data is in" SPC %data.tmpPath);
		return false;
	}
	fileDelete(%data.tmpPath);

	%data.dirty = false;
	$IDR::Save::WriteCount++;
	echo("Infinite Death Race: saved" SPC %data.path SPC "(" @ %reason @ ") points=" @ %data.val["currentPoints"] SPC "allTime=" @ %data.val["allTimePoints"] SPC "playtime=" @ %data.val["playtimeSeconds"] SPC "writes=" @ $IDR::Save::WriteCount);
	return true;
}

// Deletes all data of %data: removes the file, gives %data only the values of a
// new player (unknown keys go too), and writes the new file at once. Returns true
// if that write succeeds. If it fails, %data stays dirty, so a later write tries
// again.
function IDRSave::reset(%data)
{
	// First the old files, so that old data cannot come back from a failed write.
	// A complete .tmp file would win over the real file at the next load.
	fileDelete(%data.tmpPath);
	fileDelete(%data.path);

	for (%i = 0; %i < %data.keyCount; %i++)
	{
		%key = %data.keyName[%i];
		%data.val[%key] = "";
		%data.has[%key] = "";
		%data.keyName[%i] = "";
	}
	%data.keyCount = 0;
	%data.sessionStart = "";
	%data.carryMS = "";
	IDRSave::setDefaults(%data);
	return IDRSave::write(%data, "reset");
}

//-----------------------------------------------------------------------------
// Connected players
//-----------------------------------------------------------------------------

// Gives %client its save data. Call this once, before the client joins the
// minigame.
function IDRSave::attach(%client)
{
	if (isObject(%client.idrSave))
		return;
	%base = IDRSave::basePath(%client);
	if (%base $= "")
	{
		warn("Infinite Death Race:" SPC %client.getPlayerName() SPC "has no BL_ID or no name, so no save data.");
		return;
	}
	%data = IDRSave::load(%base);
	if (!isObject(%data))
		return;
	if (isObject(%data.owner) && %data.owner != %client)
	{
		warn("Infinite Death Race:" SPC %client.getPlayerName() SPC "has the same save file as" SPC %data.owner.getPlayerName() SPC "(" @ %base @ "), so no save data.");
		return;
	}
	%data.owner = %client;
	%data.sessionStart = "";
	%client.idrSave = %data;
	IDRSave::set(%data, "name", %client.getPlayerName());
	IDRSave::set(%data, "lastSeen", getDateTime());
}

// Returns true if this is a LAN server, and a different player who is in the
// game has the LAN name of %client. Upper and lower case are equal, as for the
// save file.
function IDRSave::hasSameLanName(%client)
{
	if (IDRSave::category() !$= "lan")
		return false;
	%name = %client.getPlayerName();
	%count = ClientGroup.getCount();
	for (%i = 0; %i < %count; %i++)
	{
		%other = ClientGroup.getObject(%i);
		if (%other != %client && %other.idrEntered && %other.getPlayerName() $= %name)
			return true;
	}
	return false;
}

// Tells %client in the chat to change the LAN name. The code does not remove the
// player.
function IDRSave::warnSameLanName(%client)
{
	%font = $IDR::Save::WarningFont;
	messageClient(%client, '', %font @ "\c0WARNING: Another player has your LAN name!");
	messageClient(%client, '', %font @ "\c3Disconnect, change your LAN name, and join again.");
	messageClient(%client, '', %font @ "\c3If you stay, your points are not saved and you can have other problems.");
	warn("Infinite Death Race: two players have the LAN name" SPC %client.getPlayerName() @ ". The new player got a warning.");
}

// Writes the data of %client and removes it from the client. The cache keeps it.
function IDRSave::detach(%client, %reason)
{
	%data = %client.idrSave;
	if (!isObject(%data))
		return;
	IDRSave::updatePlaytime(%client);
	IDRSave::write(%data, %reason);
	%data.owner = "";
	%data.sessionStart = "";
	%client.idrSave = "";
}

// Returns the playtime of %data in seconds, with the time of the current period.
// It does not change %data.
function IDRSave::playtime(%data)
{
	%seconds = IDRSave::get(%data, "playtimeSeconds");
	if (%data.sessionStart $= "")
		return %seconds;
	return IDRSave::addInt(%seconds, mFloor((getSimTime() - %data.sessionStart + %data.carryMS) / 1000));
}

// Adds the time since the last call to the playtime, if the player was in the
// minigame then. Starts a new period if the player is in the minigame now.
function IDRSave::updatePlaytime(%client)
{
	%data = %client.idrSave;
	if (!isObject(%data))
		return;
	%now = getSimTime();
	if (%data.sessionStart !$= "")
	{
		// Keep the milliseconds that do not make a full second for later.
		%total = %now - %data.sessionStart + %data.carryMS;
		%seconds = mFloor(%total / 1000);
		%data.carryMS = %total - %seconds * 1000;
		if (%seconds > 0)
			IDRSave::set(%data, "playtimeSeconds", IDRSave::addInt(IDRSave::get(%data, "playtimeSeconds"), %seconds));
	}
	if (IDRMinigame::isMember(%client))
		%data.sessionStart = %now;
	else
		%data.sessionStart = "";
}

// Call after the minigame of %client can have changed, or after the game set
// scores to 0. Updates the playtime and shows the saved score again. A player in
// a different minigame keeps the score of that minigame.
function IDRSave::sync(%client)
{
	%data = %client.idrSave;
	if (!isObject(%data))
		return;
	IDRSave::updatePlaytime(%client);
	if (!isObject(%client.miniGame) || IDRMinigame::isMember(%client))
		%client.setScore(IDRSave::get(%data, "currentPoints"));
}

function IDRSave::syncAll()
{
	%count = ClientGroup.getCount();
	for (%i = 0; %i < %count; %i++)
		IDRSave::sync(ClientGroup.getObject(%i));
}

// Records a change of the score of %client to %score.
function IDRSave::onScore(%client, %score)
{
	%data = %client.idrSave;
	if (!isObject(%data) || $IDR::Save::Hold > 0 || !IDRMinigame::isMember(%client))
		return;
	%change = %score - IDRSave::get(%data, "currentPoints");
	if (%change == 0)
		return;
	IDRSave::set(%data, "currentPoints", %score);
	if (%change > 0)
		IDRSave::set(%data, "allTimePoints", IDRSave::addInt(IDRSave::get(%data, "allTimePoints"), %change));
}

//-----------------------------------------------------------------------------
// Timed and final writes
//-----------------------------------------------------------------------------

// Writes every cache object that has changes.
function IDRSave::flushAll(%reason)
{
	if (!isObject(IDR_SaveCache))
		return;
	%count = IDR_SaveCache.getCount();
	for (%i = 0; %i < %count; %i++)
	{
		%data = IDR_SaveCache.getObject(%i);
		if (isObject(%data.owner))
			IDRSave::updatePlaytime(%data.owner);
		if (%data.dirty)
			IDRSave::write(%data, %reason);
	}
}

// A plain function, because schedule() calls it by its name.
function IDRSave_flushTick()
{
	cancel($IDR::Save::FlushSchedule);
	IDRSave::flushAll("interval");
	$IDR::Save::FlushSchedule = schedule($IDR::Save::FlushIntervalMS, 0, "IDRSave_flushTick");
}

// The server closes, or the game quits. Writes all changes, then stops: later
// score changes (Slayer ends its minigames) must not change the saved data. The
// next server reads the files again.
function IDRSave::shutdown(%reason)
{
	if (!isObject(IDR_SaveCache))
		return;
	echo("Infinite Death Race: writing all save data (" @ %reason @ ")");
	cancel($IDR::Save::FlushSchedule);
	IDRSave::flushAll(%reason);
	%count = ClientGroup.getCount();
	for (%i = 0; %i < %count; %i++)
		ClientGroup.getObject(%i).idrSave = "";
	IDR_SaveCache.delete();
}

package IDRSavePackage
{
	function GameConnection::onClientEnterGame(%client)
	{
		// Before the parent, because the parent puts the client in the minigame.
		IDRSave::attach(%client);
		Parent::onClientEnterGame(%client);
		IDRSave::sync(%client);
		// After the parent, so that the join messages are above the warning.
		if (IDRSave::hasSameLanName(%client))
			IDRSave::warnSameLanName(%client);
		%client.idrEntered = true;
	}

	function GameConnection::onClientLeaveGame(%client)
	{
		IDRSave::detach(%client, "leave");
		Parent::onClientLeaveGame(%client);
	}

	function GameConnection::setScore(%client, %score)
	{
		IDRSave::onScore(%client, %score);
		Parent::setScore(%client, %score);
	}

	function Slayer_MiniGameSO::addMember(%this, %client)
	{
		$IDR::Save::Hold++;
		Parent::addMember(%this, %client);
		$IDR::Save::Hold--;
		if (isObject(%client))
			IDRSave::sync(%client);
	}

	function Slayer_MiniGameSO::removeMember(%this, %client)
	{
		$IDR::Save::Hold++;
		Parent::removeMember(%this, %client);
		$IDR::Save::Hold--;
		if (isObject(%client))
			IDRSave::sync(%client);
	}

	function Slayer_MiniGameSO::reset(%this, %client)
	{
		$IDR::Save::Hold++;
		%result = Parent::reset(%this, %client);
		$IDR::Save::Hold--;
		IDRSave::syncAll();
		return %result;
	}

	// The parent deletes the minigame.
	function Slayer_MiniGameSO::endGame(%this)
	{
		$IDR::Save::Hold++;
		%result = Parent::endGame(%this);
		$IDR::Save::Hold--;
		IDRSave::syncAll();
		return %result;
	}

	function destroyServer()
	{
		IDRSave::shutdown("server close");
		Parent::destroyServer();
	}

	function doQuitGame()
	{
		IDRSave::shutdown("quit");
		Parent::doQuitGame();
	}

	function onExit()
	{
		IDRSave::shutdown("exit");
		Parent::onExit();
	}
};
activatePackage(IDRSavePackage);

// This starts the timed writes again at every server start. The old schedule of
// an earlier server can still exist.
cancel($IDR::Save::FlushSchedule);
$IDR::Save::FlushSchedule = schedule($IDR::Save::FlushIntervalMS, 0, "IDRSave_flushTick");
