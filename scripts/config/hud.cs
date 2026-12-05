//-----------------------------------------------------------------------------
// Infinite Death Race config: the HUD at the bottom of the screen
// (scripts/hud/*): score, ammo, player health and vehicle health.
//
// main.cs loads this file. All values apply at once.
//
// The HUD must fit in the bottomprint box of the base game (about 140 pixels
// high) and in one network string (255 characters). Larger fonts or longer bars
// can push the vehicle bar off the screen. If the text is too long, the HUD
// makes the bars shorter for that message.
//=============================================================================

// Characters of a health bar on EACH side of the health number.
$IDR::HUD::PlayerBarChars = 16;
$IDR::HUD::VehicleBarChars = 16;
// Font sizes of the bars (and of their numbers).
$IDR::HUD::PlayerBarFont = 32;
$IDR::HUD::VehicleBarFont = 26;
// A bar and its number turn from green to red at or below this part of the full
// health (0 to 1).
$IDR::HUD::LowHealthFraction = 0.2;
// The color of the lost part of a bar.
$IDR::HUD::DarkColor = "101010";

// The font size of score and ammo, and of the "+points" after the score.
$IDR::HUD::TextFont = 54;
$IDR::HUD::GainFont = 44;
// The "+points" stays for this time after the last gain. Gains in this time add
// up.
$IDR::HUD::GainMS = 2000;

// The HUD looks for changes at this interval.
$IDR::HUD::PollMS = 100;
// It sends a message that did not change again after this time, because other
// code can clear the bottomprint.
$IDR::HUD::ResendMS = 1000;
// A message stays for this time. Thus, the HUD goes away when the updates stop
// (for example, after a player leaves the minigame).
$IDR::HUD::HoldSeconds = 3;

//=============================================================================
// Hit marker (scripts/hud/hitmarker.cs): a sound for a player who damages
// another player, a bot or a vehicle.
//=============================================================================
// Only the attacker hears the sound.
$IDR::HitMarker::Sound = "hammerHitSound";
// The minimum time between two sounds for one player. Shotguns and automatic
// weapons can hit many times in a short time.
$IDR::HitMarker::MinMS = 80;
