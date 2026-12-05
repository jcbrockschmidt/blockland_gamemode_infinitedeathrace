//-----------------------------------------------------------------------------
// Infinite Death Race config: the HUD at the bottom of the screen
// (scripts/hud/*): score, placement, ammo, player health and vehicle health.
//
// main.cs loads this file. All values apply at once.
//
// The HUD must fit in the bottomprint box of the base game (about 140 pixels
// high) and in one network string (255 characters). Larger fonts or longer bars
// can push the vehicle bar off the screen. If the text is too long, the HUD
// makes the bars shorter for that message.
//=============================================================================

// Characters of a health bar on EACH side of the health number.
$IDR::HUD::PlayerBarChars = 9;
$IDR::HUD::VehicleBarChars = 9;
// Font sizes of the bars (and of their numbers).
$IDR::HUD::PlayerBarFont = 32;
$IDR::HUD::VehicleBarFont = 26;
// A bar and its number turn from green to red at or below this part of the full
// health (0 to 1).
$IDR::HUD::LowHealthFraction = 0.2;
// The color of the lost part of a bar.
$IDR::HUD::DarkColor = "101010";

// The font size of score, "+points" and ammo.
$IDR::HUD::TextFont = 54;
// The "+points" stays for this time after the last gain. Gains in this time add
// up.
$IDR::HUD::GainMS = 2000;

// The placement of a racer (scripts/gameplay/placement.cs), in the center of the
// first line: its font size, and its color for 1st place and for all others.
// The colors are color codes of the game, not "<color:...>" tags, because a code
// needs fewer characters: "\c3" is yellow, "\c4" is cyan.
$IDR::HUD::PlaceFont = 62;
$IDR::HUD::FirstPlaceColor = "\c3";
$IDR::HUD::PlaceColor = "\c4";
// The color of the multiplier of the 1st place bonus ("x1.5"), which is after the
// placement (scripts/scoring/leader_bonus.cs). "\c5" is purple.
$IDR::HUD::BonusColor = "\c5";
// The center of the first line, in pixels from its left end. The box of the
// bottomprint is 594 pixels wide (measured in the game at 1600 x 900).
$IDR::HUD::LineCenter = 297;
// A pixel is approximately this many units of IDRHud::impactWidth.
$IDR::HUD::UnitsPerPixel = 1.22;
// The server calculates the placements at this interval.
$IDR::Placement::PollMS = 500;

// The HUD looks for changes at this interval.
$IDR::HUD::PollMS = 100;
// It sends a message that did not change again after this time, because other
// code can clear the bottomprint.
$IDR::HUD::ResendMS = 1000;
// A message stays for this time. Thus, the HUD goes away when the updates stop
// (for example, after a player leaves the minigame).
$IDR::HUD::HoldSeconds = 3;

//=============================================================================
// Hit marker (scripts/hud/hitmarker.cs): a sound and a nametag for a player who
// damages another player, a bot or a vehicle.
//=============================================================================
// Only the attacker hears the sound.
$IDR::HitMarker::Sound = "hammerHitSound";
// The minimum time between two sounds for one player. Shotguns and automatic
// weapons can hit many times in a short time.
$IDR::HitMarker::MinMS = 80;

// The nametag at the point of the hit, with the health that is left. It stays for
// this time after the latest hit.
$IDR::HitMarker::TagMS = 1000;
// The text of the tag instead of the number 0: the hit killed the player or the
// bot, or destroyed the vehicle.
$IDR::HitMarker::KillText = "X";
// The color for a player or a bot, and for a vehicle.
$IDR::HitMarker::TagColor = "1 0 0 1";
$IDR::HitMarker::VehicleTagColor = "0 0 0 1";
// The tag shows up to the distance of the attacker at the hit, plus this value,
// so the attacker still sees it while they move away.
$IDR::HitMarker::TagDistanceBuffer = 50;
// The tag moves this far from the point of the hit toward the attacker, and this
// far up, so that the target does not hide it.
$IDR::HitMarker::TagPull = 1;
$IDR::HitMarker::TagLift = 0.5;
