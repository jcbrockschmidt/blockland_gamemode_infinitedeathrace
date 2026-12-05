//-----------------------------------------------------------------------------
// Infinite Death Race config: points.
//
// main.cs loads this file.
//-----------------------------------------------------------------------------

//=============================================================================
// Points (scripts/scoring/): every setting that gives or removes points
//
// These values are the defaults of Slayer preferences. The "Infinite Death Race"
// game mode (scripts/hooks.cs) and scripts/scoring/prefs.cs give them to
// Slayer when the minigame starts. Thus, they also show in the Slayer menu.
// A change in the menu stays until the server stops. A change here is
// permanent. Do not add rows for these settings to slayer.mgame.csv, because a
// row there replaces the value here.
//
// "Credit": a player who damaged or rammed a target, or the vehicle in which the
// target was, in the last CreditSeconds seconds. If the target is in the air when
// that time ends, the credit stays until the target is on the ground. If a target
// dies, or a vehicle is destroyed, with no direct enemy cause (water, suicide,
// crash), the player with the latest hit gets the kill. Each other player with
// credit gets an assist.
//=============================================================================
$IDR::Points::KillPlayer = 50;
$IDR::Points::AssistPlayer = 25;
// A suicide, and a death with no player to give it to.
$IDR::Points::Suicide = 0;
$IDR::Points::Death = 0;
$IDR::Points::CreditSeconds = 10;

//-----------------------------------------------------------------------------
// Kill credit: ground test and rams (not Slayer preferences)
//-----------------------------------------------------------------------------
// Time between two ground tests of the targets that have credit.
$IDR::Credit::PollMS = 100;
// A target must stay on the ground for this time before a credit can end. Thus, a
// short bounce does not end it.
$IDR::Credit::SettleMS = 500;
// A credit never stays longer than this after CreditSeconds. It stops the credit
// of a target that stays on a thing that the ground test cannot find.
$IDR::Credit::MaxHoldSeconds = 60;
// A target is on the ground if a brick or a vehicle is not more than this
// distance below its lowest point.
$IDR::Credit::GroundTolerance = 1.0;
// A ram gives credit only if the rammer moved at this speed or faster toward the
// other vehicle (units each second).
$IDR::Credit::RamMinSpeed = 5;

//-----------------------------------------------------------------------------
// Bots
//-----------------------------------------------------------------------------
// Each bot type has three values: $IDR::Points::Bot::<Type>::Kill, ::Assist and
// ::Spree. With Spree = 1, a kill counts for the killing sprees (below) and can
// get their bonus points. With 0, a kill gives only the Kill points and does not
// change the spree. The type of a bot is its field .idrBotType. For a new type,
// set that field at its spawn, add the three values here, and add the type in
// scripts/scoring/prefs.cs.

// Driver bots spawn in a jeep (scripts/gameplay/bots.cs). They keep their type
// when they leave the jeep.
$IDR::Points::Bot::Driver::Kill = 20;
$IDR::Points::Bot::Driver::Assist = 10;
$IDR::Points::Bot::Driver::Spree = 1;

// Gunner bots spawn in the passenger seat of a bot jeep
// (scripts/gameplay/gunners.cs).
$IDR::Points::Bot::Gunner::Kill = 20;
$IDR::Points::Bot::Gunner::Assist = 10;
$IDR::Points::Bot::Gunner::Spree = 1;

// Walker bots spawn on foot (scripts/gameplay/walkers.cs).
$IDR::Points::Bot::Walker::Kill = 10;
$IDR::Points::Bot::Walker::Assist = 5;
$IDR::Points::Bot::Walker::Spree = 0;

//-----------------------------------------------------------------------------
// Vehicles, track and killing sprees
//-----------------------------------------------------------------------------
// Points to destroy a vehicle that had the full health of the reference
// vehicle. Other vehicles give points in proportion to the health that they had
// when they spawned (rounded). For example, a bot jeep that spawned with 20%
// health gives 4 points. There are no points for your own vehicle, and no
// vehicle assists.
$IDR::Points::Vehicle = 20;
$IDR::Points::VehicleReference = "NewJeepVehicle";

// A player gets TrackReward points for each SegmentsPerReward new track
// segments. Only segments past the furthest segment of that player count. 0 in
// one of the two values turns this off.
$IDR::Points::TrackReward = 5;
$IDR::Points::SegmentsPerReward = 5;

// When 2 or more players are online, the player in 1st place gets each gain of
// points multiplied by this value (rounded). 1 turns this off. The Slayer menu
// permits 1 to 5.
$IDR::Points::LeaderMultiplier = 1.5;

// Killing sprees (the "Bonus Kills" module of Slayer). From kill number
// SpreeStart in one life, each kill gives SpreeBonus more points. A second kill
// less than 1 second after the last one gives MultiKillBonus more points (the
// exact rule is in Slayer, server/modules/BK.cs). Bot kills count if their type
// has Spree = 1 (above).
$IDR::Points::SpreeStart = 3;
$IDR::Points::SpreeBonus = 15;
$IDR::Points::MultiKillBonus = 20;
