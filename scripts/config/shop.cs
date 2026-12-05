//-----------------------------------------------------------------------------
// Infinite Death Race config: the item shop (scripts/shop/*).
//
// main.cs loads this file. The nametag and item position values apply at the
// next /reloadSpawn. ItemFile applies at the next server start. The other values
// apply at once.
//-----------------------------------------------------------------------------

//=============================================================================
// Item list (scripts/shop/catalog.cs)
//=============================================================================
// One row for each item for sale: item_datablock,price,max_purchases. The first
// line is a header. A price of 0 makes the item free, and a free gun has
// unlimited ammo (scripts/shop/free_ammo.cs). For a grenade,
// max_purchases is also the largest number that a player can carry.
$IDR::Shop::ItemFile = "Add-Ons/Gamemode_Infinite_Death_Race/scripts/config/shop_items.csv";

//=============================================================================
// Names and prices (all shop texts)
//=============================================================================
// The text before each price.
$IDR::Shop::PriceSign = "$";
// The shop removes these tags from the start of an item name. TAB separates
// them.
$IDR::Shop::NameTags = "RPX: " TAB "B&E: " TAB "[G] ";

//=============================================================================
// Nametags above the shop items (scripts/shop/display.cs)
//=============================================================================
// A nametag shows the price ("Free" for a price of 0). All players see the same
// nametag.
$IDR::Shop::NameDistance = 40;                  // world units
$IDR::Shop::NameColor = "1 1 1 1";
$IDR::Shop::FreeColor = "0 1 0 1";
// For an item that has no row in the item file.
$IDR::Shop::NoPriceText = "NEEDS PRICE";
$IDR::Shop::NoPriceColor = "1 0 0 1";

//=============================================================================
// Position of the items (scripts/shop/display.cs)
//=============================================================================
// Each shop item turns on the client (the engine sets the speed). Its height is
// the height that the brick gives it, plus this value. It applies at the next
// /reloadSpawn.
$IDR::Shop::ItemLift = 0.2;                     // world units

//=============================================================================
// Aim and information centerprint (scripts/shop/display.cs)
//=============================================================================
// A player aims at a shop item if the view passes within AimRadius of the item
// (above the middle of its brick), or hits the brick under it. Look and click
// use the same rule.
$IDR::Shop::AimDistance = 10;                   // world units from the eye
$IDR::Shop::AimRadius = 1.2;
$IDR::Shop::LookCheckMS = 200;                  // time between two aim checks
// The centerprint shows the item name and, below it, the state of this player.
// Each style is the text before the line: a font tag (<font:name:size>) and a
// color. The name is underlined and green if the player owns the item or the item
// is free. If the player owns only some of the item, the name is light blue
// (see display.cs).
$IDR::Shop::TitleStyle = "<font:Arial Bold:30><color:ffffff>";
$IDR::Shop::DetailStyle = "<font:Arial:24>";
$IDR::Shop::OwnedHex = "00ff00";                // the name, fully owned or free
$IDR::Shop::PartOwnedHex = "80c8ff";            // the name, partly owned
$IDR::Shop::OwnedColor = "<color:" @ $IDR::Shop::OwnedHex @ ">";  // "Owned" and "Free"
$IDR::Shop::PriceColor = "<color:ffff00>";
$IDR::Shop::CannotPayColor = "<color:ff0000>";  // a price above the points
$IDR::Shop::NoPriceTextColor = "<color:ff0000>";

//=============================================================================
// Buy and pickup (scripts/shop/purchase.cs, pickup.cs)
//=============================================================================
// A buy dialog is valid for this time.
$IDR::Shop::ConfirmTimeoutMS = 30000;
// A message (for example, "Not enough points") replaces the information
// centerprint for this time.
$IDR::Shop::MessageSec = 3;
// The "Not enough points" message lasts this time, in seconds.
$IDR::Shop::NotEnoughMessageSec = 2.5;
$IDR::Shop::MessageStyle = "<font:Arial:24><color:ffffff>";
// A message with two lines (for example, "Not enough points" and "Need $5 more").
// The sizes are those of the item name and the price (TitleStyle, DetailStyle).
$IDR::Shop::MessageTitleStyle = "<font:Arial:30><color:ffffff>";
$IDR::Shop::MessageDetailStyle = "<font:Arial:24><color:ffffff>";
// The amount in the second line.
$IDR::Shop::MessageAmountStyle = "<font:Arial Bold:24><color:ffff00>";
// The item name and the price in the "Bought" message.
$IDR::Shop::HighlightStyle = "<font:Arial Bold:24><color:ffff00>";
// After a player gets a shop item (a walk or a click), the item is transparent
// for this time, as an item of the base game after a pickup. No player can pick
// it up then. The base game makes the item solid again.
$IDR::Shop::PickupCooldownMS = 500;
$IDR::Shop::BuySound = "Beep_Checkout_Sound";
$IDR::Shop::GiveSound = "itemPickup";
