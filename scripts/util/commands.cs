//-----------------------------------------------------------------------------
// IDRCommand: helpers for chat commands (serverCmd* functions).
//
// TARGET BY NAME: a part of the name is sufficient, but it must match only one
// player. A full name wins over a part of a longer name. The findClientByName()
// function of the base game is not sufficient, because it always selects one of
// the matches.
//
// A "matches" object (newMatches) collects the players whose name fits. Fields:
// exact and exactCount (full name), part and partCount (the name has the text in
// it, full names included), names (some of those names, for a message). The
// caller deletes it.
//-----------------------------------------------------------------------------

// Returns the words of a command argument list as one text. A name with spaces
// arrives as some words.
function IDRCommand::joinWords(%w0, %w1, %w2, %w3, %w4)
{
	return trim(%w0 SPC %w1 SPC %w2 SPC %w3 SPC %w4);
}

// Returns true if %client is an admin. Else tells %client that only an admin can
// use /%command, and returns false.
function IDRCommand::requireAdmin(%client, %command)
{
	if (%client.isAdmin)
		return true;
	echo("Infinite Death Race: /" @ %command SPC "refused for" SPC %client.getPlayerName() SPC "(not an admin).");
	messageClient(%client, '', "\c0Only an admin can use /" @ %command @ ".");
	return false;
}

// Returns a new, empty matches object.
function IDRCommand::newMatches()
{
	return new ScriptObject() { exactCount = 0; partCount = 0; };
}

// Adds %who, whose name is %otherName, to %matches if the name fits %name.
function IDRCommand::addMatch(%matches, %who, %otherName, %name)
{
	if (%otherName $= %name)
	{
		%matches.exact = %who;
		%matches.exactCount++;
	}
	if (striPos(%otherName, %name) < 0)
		return;
	%matches.part = %who;
	%matches.partCount++;
	// Only some names, because a chat line has a length limit.
	if (%matches.partCount <= 4)
		%matches.names = %matches.names @ (%matches.partCount > 1 ? ", " : "") @ %otherName;
}

// Returns the matches of %name among the players in the game. "exact" and "part"
// are clients.
function IDRCommand::matchOnline(%name)
{
	%matches = IDRCommand::newMatches();
	%count = ClientGroup.getCount();
	for (%i = 0; %i < %count; %i++)
	{
		%other = ClientGroup.getObject(%i);
		IDRCommand::addMatch(%matches, %other, %other.getPlayerName(), %name);
	}
	return %matches;
}

// Tells %client why %matches does not select one player.
function IDRCommand::tellNoMatch(%client, %matches, %name)
{
	if (%matches.partCount == 0)
	{
		messageClient(%client, '', "\c0No player has the name \"" @ %name @ "\".");
		return;
	}
	%names = %matches.names;
	if (%matches.partCount > 4)
		%names = %names @ ", ...";
	messageClient(%client, '', "\c0" @ %matches.partCount SPC "players match \"" @ %name @ "\": " @ %names @ ". Type more of the name.");
}

// Returns the player in the game whose name is %name, or has %name in it. If no
// player or more than one player matches, tells %client and returns 0.
function IDRCommand::findTarget(%client, %name)
{
	%matches = IDRCommand::matchOnline(%name);
	%target = 0;
	if (%matches.exactCount == 1)
		%target = %matches.exact;
	else if (%matches.partCount == 1)
		%target = %matches.part;
	else
		IDRCommand::tellNoMatch(%client, %matches, %name);
	%matches.delete();
	return %target;
}
