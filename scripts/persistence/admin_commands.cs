//-----------------------------------------------------------------------------
// IDRAdmin: admin commands for player data.
//
//   /setScore <amount>                  sets your own current points
//   /setScore <amount> <player name>    sets the current points of a player who
//                                       is in the game. A part of the name is
//                                       sufficient, if only one player matches
//                                       (see util/commands.cs).
//
// The command changes only the current points (the points that the shop uses).
// The all-time points do not change, because the player did not earn them.
//-----------------------------------------------------------------------------

// The score of a client is a number of 6 digits at most (base game).
$IDR::Admin::MaxScore = 999999;

// Sets the current points of %target and writes the save file at once.
function IDRAdmin::setScore(%target, %amount)
{
	%save = %target.idrSave;
	if (isObject(%save))
	{
		// First the save data, then the score: setScore then sees no change, so
		// it does not count a gain for the all-time points.
		IDRSave::set(%save, "currentPoints", %amount);
		IDRSave::write(%save, "setScore");
		IDRSave::sync(%target);
	}
	else
		%target.setScore(%amount);
}

function serverCmdSetScore(%client, %amount, %word0, %word1, %word2, %word3, %word4)
{
	if (!IDRCommand::requireAdmin(%client, "setScore"))
		return;
	if (!IDRMath::isWholeNumber(%amount) || %amount > $IDR::Admin::MaxScore)
	{
		// No "<" in this text: the chat reads it as the start of a format tag.
		messageClient(%client, '', "\c6Use: /setScore AMOUNT [PLAYER NAME]. AMOUNT is a whole number from 0 to" SPC $IDR::Admin::MaxScore @ ".");
		return;
	}
	%amount = %amount | 0;

	%name = IDRCommand::joinWords(%word0, %word1, %word2, %word3, %word4);
	%target = %client;
	if (%name !$= "")
		%target = IDRCommand::findTarget(%client, %name);
	if (!isObject(%target))
		return;

	IDRAdmin::setScore(%target, %amount);
	%note = "";
	if (!isObject(%target.idrSave))
		%note = " This player has no save data.";
	echo("Infinite Death Race: /setScore by" SPC %client.getPlayerName() @ ":" SPC %target.getPlayerName() SPC "=" SPC %amount);
	messageClient(%client, '', "\c6The score of\c3" SPC %target.getPlayerName() SPC "\c6is now\c3" SPC %amount @ "\c6." @ %note);
	if (%target != %client)
		messageClient(%target, '', "\c6An admin set your score to\c3" SPC %amount @ "\c6.");
}
