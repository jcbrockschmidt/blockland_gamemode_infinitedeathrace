//-----------------------------------------------------------------------------
// Infinite Deathrace config: player save data.
//
// main.cs loads this file.
//-----------------------------------------------------------------------------

//=============================================================================
// Player save data (scripts/persistence/player_data.cs)
//=============================================================================
// One file per player: <Folder><category>/<key>.txt. The category is
// "internet", "lan" or "singleplayer" (see player_data.cs).
$IDR::Save::Folder = "config/server/InfiniteDeathrace/players/";
// For tests with stand-in players. While TestMode is on, a player whose data the
// code loads from now on uses TestFolder. Data that is loaded already keeps its
// file.
$IDR::Save::TestFolder = "config/server/InfiniteDeathrace/players_test/";
$IDR::Save::TestMode = false;
// The time between two writes of changed data. A player who leaves, and a server
// that closes, also write. Thus, only a crash loses data, at most this much
// time of points and playtime. A new value applies after the next write.
$IDR::Save::FlushIntervalMS = 300000;
// The font of the chat warning for a player who has the LAN name of another
// player.
$IDR::Save::WarningFont = "<font:impact:30>";
