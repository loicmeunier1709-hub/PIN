using System;
using System.Collections.Generic;
using System.Linq;
using AeroMessages.GSS.Generic;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.dbitems;
using Serilog;

namespace GameServer.Systems.Vendors;

public readonly record struct VendorOffer(ulong ProductGuid, ulong PriceGuid, uint VendorId, uint ItemSdbId, uint CurrencySdbId, uint Amount);

public static class VendorCatalog
{
    public const uint CreditsSdbId = 30101;

    private const byte GearLevel = 45;
    private const byte EpicQuality = 4;
    private const uint EpicPrice = 300;
    private const byte WeaponType = 1;
    private const byte AbilityType = 4;
    private const byte ModuleType = 21;
    private const byte Mk9TierId = 116;
    private const uint ModulePrice = 300;
    private const uint AuxWeaponModuleType = 138;
    private const byte FrameModuleType = 10;
    private const ushort AccordFactionId = 1;
    private const ushort OmnidyneFactionId = 10;
    private const ushort KisutonFactionId = 11;
    private const ushort AstrekFactionId = 12;
    private const ushort GearTitleId = 17;
    private const ushort ModuleTitleId = 421;
    private const ushort MiscTitleId = 420;
    private const byte ApprovedState = 1;
    private const int MaxProducts = 255;
    private const int ProductGuidShift = 16;
    private const ulong PriceGuidBit = 0x8000;

    private static readonly ILogger Logger = Log.ForContext(typeof(VendorCatalog));

    private static readonly ushort[] BiotechCerts = [738, 739, 740];
    private static readonly ushort[] EngineerCerts = [735, 736, 737];
    private static readonly ushort[] ReconCerts = [744, 745, 746];
    private static readonly ushort[] AssaultCerts = [732, 733, 734];
    private static readonly ushort[] DreadnaughtCerts = [741, 742, 743];

    private static readonly HashSet<uint> MiscItems = [142506, 142568, 142429, 142472, 144038, 144039, 144040, 144041, 144042, 144053];

    private static readonly HashSet<uint> GearPieceModuleTypes = [139, 140, 141, 142, 143, 145];

    private static readonly Dictionary<uint, (string Title, ushort TitleId, Func<RootItem, bool> Sells, uint Price)> Vendors = new()
    {
        { 87, ("Biotech Weapons", GearTitleId, ClassGear(BiotechCerts, WeaponType), EpicPrice) },
        { 93, ("Biotech Abilities", GearTitleId, ClassGear(BiotechCerts, AbilityType), EpicPrice) },
        { 88, ("Engineer Weapons", GearTitleId, ClassGear(EngineerCerts, WeaponType), EpicPrice) },
        { 92, ("Engineer Abilities", GearTitleId, ClassGear(EngineerCerts, AbilityType), EpicPrice) },
        { 89, ("Recon Weapons", GearTitleId, ClassGear(ReconCerts, WeaponType), EpicPrice) },
        { 94, ("Recon Abilities", GearTitleId, ClassGear(ReconCerts, AbilityType), EpicPrice) },
        { 90, ("Assault Weapons", GearTitleId, ClassGear(AssaultCerts, WeaponType), EpicPrice) },
        { 96, ("Assault Abilities", GearTitleId, ClassGear(AssaultCerts, AbilityType), EpicPrice) },
        { 91, ("Dreadnaught Weapons", GearTitleId, ClassGear(DreadnaughtCerts, WeaponType), EpicPrice) },
        { 95, ("Dreadnaught Abilities", GearTitleId, ClassGear(DreadnaughtCerts, AbilityType), EpicPrice) },
        { 98, ("Secondary & Auxiliary Weapons", GearTitleId, SecondaryOrAuxWeapon, EpicPrice) },
        { 97, ("Misc Weapons", MiscTitleId, item => MiscItems.Contains(item.SdbId), EpicPrice) },
        { 85, ("Mk9 Modules", ModuleTitleId, PlayerModule(Mk9TierId), ModulePrice) },
        { 110, ("Accord Gear", GearTitleId, FactionGear(AccordFactionId), EpicPrice) },
        { 111, ("Omnidyne-M Gear", GearTitleId, FactionGear(OmnidyneFactionId), EpicPrice) },
        { 112, ("Kisuton Gear", GearTitleId, FactionGear(KisutonFactionId), EpicPrice) },
        { 113, ("Astrek Gear", GearTitleId, FactionGear(AstrekFactionId), EpicPrice) },
    };

    // ARES Supply Officers of Coral Forest, Sertao and Devil's Tusk: a fixed list of items, priced in Crystite like the 1.7 vendors (the
    // "Friendly" reputation price, "Trusted" for the perks, from the Steam guide "Vendors (Update 1.7)"; reputation isn't
    // in yet). The random gear cases aren't in. Vendor ids are the monsters' own (dbcharacter::Monster.vendor_id).
    public const uint CrystiteSdbId = 10;

    private static readonly Dictionary<uint, (string Title, ushort TitleId, (uint Item, uint Currency, uint Price)[] Items)> FixedVendors = new()
    {
        {
            60, ("Supply Officer Cross", GearTitleId,
            [
                (87768, CrystiteSdbId, 160),        // Assault Rifle, level 9
                (87945, CrystiteSdbId, 160),        // Sub-Machine Gun, level 9
                (87827, CrystiteSdbId, 160),        // Shotgun, level 9
                (87886, CrystiteSdbId, 160),        // Grenade Launcher, level 9
                (88005, CrystiteSdbId, 160),        // Burst Rifle, level 9
                (32755, CrystiteSdbId, 120),        // 1-Use Glider Pad Calldown
                (88845, CrystiteSdbId, 300),        // Adrenaline Rush, level 10
                (90533, CrystiteSdbId, 300),        // Charge, level 10
                (131241, CrystiteSdbId, 300),       // Overclock, level 10
                (88134, CrystiteSdbId, 300),        // Afterburner, level 10
                (90322, CrystiteSdbId, 300),        // Teleport Beacon, level 10
                (124528, CrystiteSdbId, 455),       // Perk Unlock: Faraday Shackles
                (30298, CrystiteSdbId, 80),         // Ammo Pack
                (56811, CrystiteSdbId, 40),         // Scan Hammer
            ])
        },
        {
            61, ("Supply Officer Booker", GearTitleId,
            [
                (123293, CrystiteSdbId, 160),       // Healing Generator, level 12
                (91318, CrystiteSdbId, 160),        // Heavy Armor, level 12
                (91423, CrystiteSdbId, 160),        // Heavy Turret, level 12
                (88067, CrystiteSdbId, 160),        // Meteor Strike, level 12
                (88524, CrystiteSdbId, 520),        // Shockwave, level 15
                (89157, CrystiteSdbId, 520),        // Heroism, level 15
                (91038, CrystiteSdbId, 520),        // Absorption Bomb, level 15
                (91592, CrystiteSdbId, 520),        // Anti-Personnel Turret, level 15
                (91803, CrystiteSdbId, 520),        // Artillery Strike, level 15
                (124146, CrystiteSdbId, 805),       // Perk Unlock: Energeticist
                (30298, CrystiteSdbId, 80),         // Ammo Pack
                (56811, CrystiteSdbId, 40),         // Scan Hammer
            ])
        },
        {
            62, ("Supply Officer Hooker", GearTitleId,
            [
                (56822, CrystiteSdbId, 400),        // Stock Personal Thumper
                (30636, CrystiteSdbId, 1200),       // Stock Squad Thumper
                (87774, CrystiteSdbId, 320),        // Assault Rifle, level 15
                (87951, CrystiteSdbId, 320),        // Sub-Machine Gun, level 15
                (87833, CrystiteSdbId, 320),        // Shotgun, level 15
                (87892, CrystiteSdbId, 320),        // Grenade Launcher, level 15
                (88011, CrystiteSdbId, 320),        // Burst Rifle, level 15
                (86775, CrystiteSdbId, 320),        // Plasma Cannon, level 15
                (87061, CrystiteSdbId, 320),        // Smart Blaster, level 15
                (87419, CrystiteSdbId, 320),        // Arc Thrower, level 15
                (86884, CrystiteSdbId, 320),        // Heavy Machine Gun, level 15
                (87002, CrystiteSdbId, 320),        // Marksman Rifle, level 15
                (88361, CrystiteSdbId, 580),        // Overcharge, level 16
                (90948, CrystiteSdbId, 580),        // Poison Ball, level 16
                (91013, CrystiteSdbId, 580),        // Turret Mode, level 16
                (91547, CrystiteSdbId, 580),        // Supply Station, level 16
                (90061, CrystiteSdbId, 580),        // Remote Explosive, level 16
                (124508, CrystiteSdbId, 805),       // Perk Unlock: Machinist
                (30298, CrystiteSdbId, 80),         // Ammo Pack
                (56811, CrystiteSdbId, 40),         // Scan Hammer
            ])
        },
        {
            63, ("Supply Officer Cook", GearTitleId,
            [
                (87776, CrystiteSdbId, 380),        // Assault Rifle, level 17
                (87953, CrystiteSdbId, 380),        // Sub-Machine Gun, level 17
                (87835, CrystiteSdbId, 380),        // Shotgun, level 17
                (87894, CrystiteSdbId, 380),        // Grenade Launcher, level 17
                (88013, CrystiteSdbId, 380),        // Burst Rifle, level 17
                (86777, CrystiteSdbId, 380),        // Plasma Cannon, level 17
                (87063, CrystiteSdbId, 380),        // Smart Blaster, level 17
                (87421, CrystiteSdbId, 380),        // Arc Thrower, level 17
                (86886, CrystiteSdbId, 380),        // Heavy Machine Gun, level 17
                (87004, CrystiteSdbId, 380),        // Marksman Rifle, level 17
                (90976, CrystiteSdbId, 680),        // Healing Generator, level 18
                (91338, CrystiteSdbId, 680),        // Heavy Armor, level 18
                (91443, CrystiteSdbId, 680),        // Heavy Turret, level 18
                (88086, CrystiteSdbId, 680),        // Meteor Strike, level 18
                (124526, CrystiteSdbId, 805),       // Perk Unlock: Cryo-Cooled Magazine
                (30298, CrystiteSdbId, 80),         // Ammo Pack
                (56811, CrystiteSdbId, 40),         // Scan Hammer
            ])
        },
        {
            64, ("Supply Officer Chan", GearTitleId,
            [
                (87778, CrystiteSdbId, 440),        // Assault Rifle, level 19
                (87955, CrystiteSdbId, 440),        // Sub-Machine Gun, level 19
                (87837, CrystiteSdbId, 440),        // Shotgun, level 19
                (87896, CrystiteSdbId, 440),        // Grenade Launcher, level 19
                (88015, CrystiteSdbId, 440),        // Burst Rifle, level 19
                (86779, CrystiteSdbId, 440),        // Plasma Cannon, level 19
                (87065, CrystiteSdbId, 440),        // Smart Blaster, level 19
                (87423, CrystiteSdbId, 440),        // Arc Thrower, level 19
                (86888, CrystiteSdbId, 440),        // Heavy Machine Gun, level 19
                (87006, CrystiteSdbId, 440),        // Marksman Rifle, level 19
                (87791, CrystiteSdbId, 1100),       // Assault Rifle, level 19
                (87968, CrystiteSdbId, 1100),       // Sub-Machine Gun, level 19
                (87850, CrystiteSdbId, 1100),       // Shotgun, level 19
                (87909, CrystiteSdbId, 1100),       // Grenade Launcher, level 19
                (88028, CrystiteSdbId, 1100),       // Burst Rifle, level 19
                (102483, CrystiteSdbId, 760),       // Adrenaline Rush, level 20
                (104434, CrystiteSdbId, 760),       // Charge, level 20
                (91108, CrystiteSdbId, 760),        // Overclock, level 20
                (88144, CrystiteSdbId, 760),        // Afterburner, level 20
                (104190, CrystiteSdbId, 760),       // Teleport Beacon, level 20
                (124523, CrystiteSdbId, 805),       // Perk Unlock: Magnetic Cooling Array
                (30298, CrystiteSdbId, 80),         // Ammo Pack
                (56811, CrystiteSdbId, 40),         // Scan Hammer
            ])
        },
        {
            65, ("Supply Officer McFinn", GearTitleId,
            [
                (98845, CrystiteSdbId, 520),        // Assault Rifle, level 21
                (99067, CrystiteSdbId, 520),        // Sub-Machine Gun, level 21
                (98919, CrystiteSdbId, 520),        // Shotgun, level 21
                (98993, CrystiteSdbId, 520),        // Grenade Launcher, level 21
                (97623, CrystiteSdbId, 520),        // Burst Rifle, level 21
                (102056, CrystiteSdbId, 940),       // Shockwave, level 22
                (102851, CrystiteSdbId, 940),       // Heroism, level 22
                (123323, CrystiteSdbId, 940),       // Absorption Bomb, level 22
                (105880, CrystiteSdbId, 940),       // Anti-Personnel Turret, level 22
                (106124, CrystiteSdbId, 940),       // Artillery Strike, level 22
                (124525, CrystiteSdbId, 805),       // Perk Unlock: Defensive OS Daemon
                (30298, CrystiteSdbId, 80),         // Ammo Pack
                (56811, CrystiteSdbId, 40),         // Scan Hammer
            ])
        },
        {
            66, ("Supply Officer Stocks", GearTitleId,
            [
                (130275, CrystiteSdbId, 1000),      // Tesla Grenade, level 23
                (130129, CrystiteSdbId, 1000),      // Chemical Grenade, level 23
                (129983, CrystiteSdbId, 1000),      // Incendiary Grenade, level 23
                (129837, CrystiteSdbId, 1000),      // Freeze Grenade, level 23
                (129691, CrystiteSdbId, 1000),      // Fragmentation Grenade, level 23
                (97698, CrystiteSdbId, 1680),       // Plasma Cannon, level 24
                (97979, CrystiteSdbId, 1680),       // Smart Blaster, level 24
                (98423, CrystiteSdbId, 1680),       // Arc Thrower, level 24
                (97757, CrystiteSdbId, 1680),       // Heavy Machine Gun, level 24
                (97905, CrystiteSdbId, 1680),       // Marksman Rifle, level 24
                (97831, CrystiteSdbId, 1680),       // Mine Launcher, level 24
                (98497, CrystiteSdbId, 1680),       // Sniper Rifle, level 24
                (98053, CrystiteSdbId, 1680),       // Phason Thrower, level 24
                (98645, CrystiteSdbId, 1680),       // Bio Rifle, level 24
                (98127, CrystiteSdbId, 1680),       // Fusion Cannon, level 24
                (98201, CrystiteSdbId, 1680),       // Photon Lance, level 24
                (98349, CrystiteSdbId, 1680),       // Shock Rail, level 24
                (98275, CrystiteSdbId, 1680),       // Rotary Cannon, level 24
                (98571, CrystiteSdbId, 1680),       // Charge Rifle, level 24
                (98719, CrystiteSdbId, 1680),       // Bolt Driver, level 24
                (124527, CrystiteSdbId, 805),       // Perk Unlock: Electrolyte Supplements
                (30298, CrystiteSdbId, 80),         // Ammo Pack
                (56811, CrystiteSdbId, 40),         // Scan Hammer
            ])
        },
        {
            67, ("Supply Officer \"Jabs\"", GearTitleId,
            [
                (98849, CrystiteSdbId, 720),        // Assault Rifle, level 25
                (99071, CrystiteSdbId, 720),        // Sub-Machine Gun, level 25
                (98923, CrystiteSdbId, 720),        // Shotgun, level 25
                (98997, CrystiteSdbId, 720),        // Grenade Launcher, level 25
                (97627, CrystiteSdbId, 720),        // Burst Rifle, level 25
                (97813, CrystiteSdbId, 720),        // Mine Launcher, level 25
                (98479, CrystiteSdbId, 720),        // Sniper Rifle, level 25
                (98035, CrystiteSdbId, 720),        // Phason Thrower, level 25
                (98627, CrystiteSdbId, 720),        // Bio Rifle, level 25
                (98109, CrystiteSdbId, 720),        // Fusion Cannon, level 25
                (98183, CrystiteSdbId, 720),        // Photon Lance, level 25
                (98331, CrystiteSdbId, 720),        // Shock Rail, level 25
                (98257, CrystiteSdbId, 720),        // Rotary Cannon, level 25
                (98553, CrystiteSdbId, 720),        // Charge Rifle, level 25
                (98701, CrystiteSdbId, 720),        // Bolt Driver, level 25
                (106669, CrystiteSdbId, 1280),      // Overcharge, level 26
                (107351, CrystiteSdbId, 1280),      // Poison Ball, level 26
                (107387, CrystiteSdbId, 1280),      // Turret Mode, level 26
                (107590, CrystiteSdbId, 1280),      // Supply Station, level 26
                (103038, CrystiteSdbId, 1280),      // Remote Explosive, level 26
                (124521, CrystiteSdbId, 1260),      // Perk Unlock: Holmgang Power Amp
                (30298, CrystiteSdbId, 80),         // Ammo Pack
                (56811, CrystiteSdbId, 40),         // Scan Hammer
            ])
        },
        {
            84, ("Supply Officer Balanon", GearTitleId,
            [
                (98851, CrystiteSdbId, 820),        // Assault Rifle, level 27
                (99073, CrystiteSdbId, 820),        // Sub-Machine Gun, level 27
                (98925, CrystiteSdbId, 820),        // Shotgun, level 27
                (98999, CrystiteSdbId, 820),        // Grenade Launcher, level 27
                (97629, CrystiteSdbId, 820),        // Burst Rifle, level 27
                (97690, CrystiteSdbId, 820),        // Plasma Cannon, level 27
                (97963, CrystiteSdbId, 820),        // Smart Blaster, level 27
                (98407, CrystiteSdbId, 820),        // Arc Thrower, level 27
                (97741, CrystiteSdbId, 820),        // Heavy Machine Gun, level 27
                (97889, CrystiteSdbId, 820),        // Marksman Rifle, level 27
                (106784, CrystiteSdbId, 1480),      // Pulsar, level 28
                (102181, CrystiteSdbId, 1480),      // Fuel Cloud, level 28
                (106955, CrystiteSdbId, 1480),      // Emergency Response, level 28
                (102731, CrystiteSdbId, 1480),      // Poison Trail, level 28
                (105517, CrystiteSdbId, 1480),      // Penetrating Rounds, level 28
                (143318, CrystiteSdbId, 1480),      // Gravity Pull, level 28
                (143425, CrystiteSdbId, 1480),      // Deployable Shield, level 28
                (103710, CrystiteSdbId, 1480),      // Bulwark, level 28
                (107648, CrystiteSdbId, 1480),      // SIN Beacon, level 28
                (143701, CrystiteSdbId, 1480),      // Assassinate, level 28
                (124522, CrystiteSdbId, 805),       // Perk Unlock: Smart Shrapnel
                (30298, CrystiteSdbId, 80),         // Ammo Pack
                (56811, CrystiteSdbId, 40),         // Scan Hammer
            ])
        },
        {
            68, ("Supply Officer \"Shadow\"", GearTitleId,
            [
                (98853, CrystiteSdbId, 960),        // Assault Rifle, level 29
                (99075, CrystiteSdbId, 960),        // Sub-Machine Gun, level 29
                (98927, CrystiteSdbId, 960),        // Shotgun, level 29
                (99001, CrystiteSdbId, 960),        // Grenade Launcher, level 29
                (97631, CrystiteSdbId, 960),        // Burst Rifle, level 29
                (97817, CrystiteSdbId, 960),        // Mine Launcher, level 29
                (98483, CrystiteSdbId, 960),        // Sniper Rifle, level 29
                (98039, CrystiteSdbId, 960),        // Phason Thrower, level 29
                (98631, CrystiteSdbId, 960),        // Bio Rifle, level 29
                (98113, CrystiteSdbId, 960),        // Fusion Cannon, level 29
                (98187, CrystiteSdbId, 960),        // Photon Lance, level 29
                (98335, CrystiteSdbId, 960),        // Shock Rail, level 29
                (98261, CrystiteSdbId, 960),        // Rotary Cannon, level 29
                (98557, CrystiteSdbId, 960),        // Charge Rifle, level 29
                (98705, CrystiteSdbId, 960),        // Bolt Driver, level 29
                (102427, CrystiteSdbId, 1700),      // Hellfire, level 30
                (106690, CrystiteSdbId, 1700),      // Thermal Wave, level 30
                (102671, CrystiteSdbId, 1700),      // Healing Wave, level 30
                (102916, CrystiteSdbId, 1700),      // Creeping Death, level 30
                (104378, CrystiteSdbId, 1700),      // Sundering Blast, level 30
                (103406, CrystiteSdbId, 1700),      // Multi Turret, level 30
                (103650, CrystiteSdbId, 1700),      // Boomerang Shot, level 30
                (105945, CrystiteSdbId, 1700),      // Decoy, level 30
                (104011, CrystiteSdbId, 1700),      // Smoke Screen, level 30
                (124529, CrystiteSdbId, 805),       // Perk Unlock: Cryo Transmission
                (30298, CrystiteSdbId, 80),         // Ammo Pack
                (56811, CrystiteSdbId, 40),         // Scan Hammer
            ])
        },
        {
            70, ("Supply Officer Jones", GearTitleId,
            [
                (107730, CrystiteSdbId, 1020),      // Plasma Cannon, level 30
                (97966, CrystiteSdbId, 1020),       // Smart Blaster, level 30
                (98410, CrystiteSdbId, 1020),       // Arc Thrower, level 30
                (97744, CrystiteSdbId, 1020),       // Heavy Machine Gun, level 30
                (97892, CrystiteSdbId, 1020),       // Marksman Rifle, level 30
                (98873, CrystiteSdbId, 2280),       // Assault Rifle, level 30
                (99095, CrystiteSdbId, 2280),       // Sub-Machine Gun, level 30
                (98947, CrystiteSdbId, 2280),       // Shotgun, level 30
                (99021, CrystiteSdbId, 2280),       // Grenade Launcher, level 30
                (97651, CrystiteSdbId, 2280),       // Burst Rifle, level 30
                (137026, CrystiteSdbId, 2678),      // Perk Unlock: Compact Munitions
                (30298, CrystiteSdbId, 80),         // Ammo Pack
                (56811, CrystiteSdbId, 40),         // Scan Hammer
            ])
        },
        {
            71, ("Supply Officer Schwartz", GearTitleId,
            [
                (97820, CrystiteSdbId, 1180),       // Mine Launcher, level 32
                (98486, CrystiteSdbId, 1180),       // Sniper Rifle, level 32
                (98042, CrystiteSdbId, 1180),       // Phason Thrower, level 32
                (98634, CrystiteSdbId, 1180),       // Bio Rifle, level 32
                (98116, CrystiteSdbId, 1180),       // Fusion Cannon, level 32
                (98190, CrystiteSdbId, 1180),       // Photon Lance, level 32
                (98338, CrystiteSdbId, 1180),       // Shock Rail, level 32
                (98264, CrystiteSdbId, 1180),       // Rotary Cannon, level 32
                (98560, CrystiteSdbId, 1180),       // Charge Rifle, level 32
                (98708, CrystiteSdbId, 1180),       // Bolt Driver, level 32
                (102001, CrystiteSdbId, 2080),      // Overcharge, level 33
                (104984, CrystiteSdbId, 2080),      // Poison Ball, level 33
                (105100, CrystiteSdbId, 2080),      // Turret Mode, level 33
                (105825, CrystiteSdbId, 2080),      // Supply Station, level 33
                (107091, CrystiteSdbId, 2080),      // Remote Explosive, level 33
                (140686, CrystiteSdbId, 2678),      // Perk Unlock: Dancing Flames
                (30298, CrystiteSdbId, 80),         // Ammo Pack
                (56811, CrystiteSdbId, 40),         // Scan Hammer
            ])
        },
        {
            72, ("Supply Officer \"Raptor\"", GearTitleId,
            [
                (98858, CrystiteSdbId, 1340),       // Assault Rifle, level 34
                (99080, CrystiteSdbId, 1340),       // Sub-Machine Gun, level 34
                (98932, CrystiteSdbId, 1340),       // Shotgun, level 34
                (99006, CrystiteSdbId, 1340),       // Grenade Launcher, level 34
                (97636, CrystiteSdbId, 1340),       // Burst Rifle, level 34
                (107732, CrystiteSdbId, 1340),      // Plasma Cannon, level 34
                (97970, CrystiteSdbId, 1340),       // Smart Blaster, level 34
                (98414, CrystiteSdbId, 1340),       // Arc Thrower, level 34
                (97748, CrystiteSdbId, 1340),       // Heavy Machine Gun, level 34
                (97896, CrystiteSdbId, 1340),       // Marksman Rifle, level 34
                (102062, CrystiteSdbId, 2600),      // Shockwave, level 34
                (102857, CrystiteSdbId, 2600),      // Heroism, level 34
                (105156, CrystiteSdbId, 2600),      // Absorption Bomb, level 34
                (105886, CrystiteSdbId, 2600),      // Anti-Personnel Turret, level 34
                (106130, CrystiteSdbId, 2600),      // Artillery Strike, level 34
                (140732, CrystiteSdbId, 2678),      // Perk Unlock: Self-medicating
                (30298, CrystiteSdbId, 80),         // Ammo Pack
                (56811, CrystiteSdbId, 40),         // Scan Hammer
            ])
        },
        {
            74, ("Supply Officer White", GearTitleId,
            [
                (97823, CrystiteSdbId, 1440),       // Mine Launcher, level 35
                (98489, CrystiteSdbId, 1440),       // Sniper Rifle, level 35
                (98045, CrystiteSdbId, 1440),       // Phason Thrower, level 35
                (98637, CrystiteSdbId, 1440),       // Bio Rifle, level 35
                (98119, CrystiteSdbId, 1440),       // Fusion Cannon, level 35
                (98193, CrystiteSdbId, 1440),       // Photon Lance, level 35
                (98341, CrystiteSdbId, 1440),       // Shock Rail, level 35
                (98267, CrystiteSdbId, 1440),       // Rotary Cannon, level 35
                (98563, CrystiteSdbId, 1440),       // Charge Rifle, level 35
                (98711, CrystiteSdbId, 1440),       // Bolt Driver, level 35
                (102539, CrystiteSdbId, 960),       // Pulsar, level 35
                (102172, CrystiteSdbId, 960),       // Fuel Cloud, level 35
                (103274, CrystiteSdbId, 960),       // Emergency Response, level 35
                (102722, CrystiteSdbId, 960),       // Poison Trail, level 35
                (105508, CrystiteSdbId, 960),       // Penetrating Rounds, level 35
                (143299, CrystiteSdbId, 960),       // Gravity Pull, level 35
                (143406, CrystiteSdbId, 960),       // Deployable Shield, level 35
                (103701, CrystiteSdbId, 960),       // Bulwark, level 35
                (106057, CrystiteSdbId, 960),       // SIN Beacon, level 35
                (143688, CrystiteSdbId, 960),       // Assassinate, level 35
                (105041, CrystiteSdbId, 3400),      // Healing Generator, level 36
                (104442, CrystiteSdbId, 3400),      // Charge, level 36
                (105704, CrystiteSdbId, 3400),      // Heavy Turret, level 36
                (101886, CrystiteSdbId, 3400),      // Meteor Strike, level 36
                (104198, CrystiteSdbId, 3400),      // Teleport Beacon, level 36
                (140683, CrystiteSdbId, 2678),      // Perk Unlock: Explosives Expert
                (30298, CrystiteSdbId, 80),         // Ammo Pack
                (56811, CrystiteSdbId, 40),         // Scan Hammer
            ])
        },
        {
            75, ("Supply Officer Owens", GearTitleId,
            [
                (97695, CrystiteSdbId, 1640),       // A22 Regulus, level 37
                (98861, CrystiteSdbId, 1640),       // M15A Jackal, level 37
                (99083, CrystiteSdbId, 1640),       // MP20 Tempest, level 37
                (98935, CrystiteSdbId, 1640),       // SA17 Hammer, level 37
                (99009, CrystiteSdbId, 1640),       // MG13 Rainmaker, level 37
                (97639, CrystiteSdbId, 1640),       // M12B Coyote, level 37
                (97973, CrystiteSdbId, 1640),       // B27 Bishop, level 37
                (98417, CrystiteSdbId, 1640),       // E19 Tangaloa, level 37
                (97751, CrystiteSdbId, 1640),       // D20 Peacemaker, level 37
                (97899, CrystiteSdbId, 1640),       // R21 Bushmaster, level 37
                (143267, CrystiteSdbId, 3800),      // Mighty Charge, level 38
                (123474, CrystiteSdbId, 3800),      // Fuel Air Bomb, level 38
                (123490, CrystiteSdbId, 3800),      // Supercharge, level 38
                (103348, CrystiteSdbId, 3800),      // Healing Dome, level 38
                (123524, CrystiteSdbId, 3800),      // Necrosis, level 38
                (123614, CrystiteSdbId, 3800),      // Dreadfield, level 38
                (123566, CrystiteSdbId, 3800),      // Electrical Storm, level 38
                (123550, CrystiteSdbId, 3800),      // Fortify, level 38
                (123582, CrystiteSdbId, 3800),      // Eruption, level 38
                (123598, CrystiteSdbId, 3800),      // Overload, level 38
                (140684, CrystiteSdbId, 2678),      // Perk Unlock: Auto-Loader
                (30298, CrystiteSdbId, 80),         // Ammo Pack
                (56811, CrystiteSdbId, 40),         // Scan Hammer
            ])
        },
        {
            73, ("Supply Officer Bender", GearTitleId,
            [
                (97827, CrystiteSdbId, 1860),       // Mine Launcher, level 39
                (98493, CrystiteSdbId, 1860),       // Sniper Rifle, level 39
                (98049, CrystiteSdbId, 1860),       // Phason Thrower, level 39
                (98641, CrystiteSdbId, 1860),       // Bio Rifle, level 39
                (98123, CrystiteSdbId, 1860),       // Fusion Cannon, level 39
                (98197, CrystiteSdbId, 1860),       // Photon Lance, level 39
                (98345, CrystiteSdbId, 1860),       // Shock Rail, level 39
                (98271, CrystiteSdbId, 1860),       // Rotary Cannon, level 39
                (98567, CrystiteSdbId, 1860),       // Charge Rifle, level 39
                (98715, CrystiteSdbId, 1860),       // Bolt Driver, level 39
                (114106, CrystiteSdbId, 3300),      // Hellfire, level 40
                (114088, CrystiteSdbId, 3300),      // Thermal Wave, level 40
                (114214, CrystiteSdbId, 3300),      // Sundering Blast, level 40
                (114226, CrystiteSdbId, 3300),      // Thunderdome, level 40
                (113520, CrystiteSdbId, 3300),      // Creeping Death, level 40
                (114142, CrystiteSdbId, 3300),      // Multi Turret, level 40
                (114160, CrystiteSdbId, 3300),      // Boomerang Shot, level 40
                (114280, CrystiteSdbId, 3300),      // Decoy, level 40
                (114190, CrystiteSdbId, 3300),      // Smoke Screen, level 40
                (113853, CrystiteSdbId, 3300),      // Healing Dome, level 40
                (140685, CrystiteSdbId, 2678),      // Perk Unlock: Elemental Maelstrom
                (30298, CrystiteSdbId, 80),         // Ammo Pack
                (56811, CrystiteSdbId, 40),         // Scan Hammer
            ])
        },
        {
            76, ("Supply Officer Wachi", GearTitleId,
            [
                (114000, CrystiteSdbId, 1640),      // Plasma Cannon, level 40
                (114018, CrystiteSdbId, 1640),      // Smart Blaster, level 40
                (113988, CrystiteSdbId, 1640),      // Arc Thrower, level 40
                (114006, CrystiteSdbId, 1640),      // Heavy Machine Gun, level 40
                (114012, CrystiteSdbId, 1640),      // Marksman Rifle, level 40
                (113994, CrystiteSdbId, 9760),      // Mine Launcher, level 40
                (114054, CrystiteSdbId, 9760),      // Sniper Rifle, level 40
                (114024, CrystiteSdbId, 9760),      // Phason Thrower, level 40
                (114066, CrystiteSdbId, 9760),      // Bio Rifle, level 40
                (114030, CrystiteSdbId, 9760),      // Fusion Cannon, level 40
                (114036, CrystiteSdbId, 9760),      // Photon Lance, level 40
                (114048, CrystiteSdbId, 9760),      // Shock Rail, level 40
                (114042, CrystiteSdbId, 9760),      // Rotary Cannon, level 40
                (114060, CrystiteSdbId, 9760),      // Charge Rifle, level 40
                (114072, CrystiteSdbId, 9760),      // Bolt Driver, level 40
                (114316, CrystiteSdbId, 7920),      // Assault Rifle, level 40
                (114334, CrystiteSdbId, 7920),      // Sub-Machine Gun, level 40
                (114322, CrystiteSdbId, 7920),      // Shotgun, level 40
                (114328, CrystiteSdbId, 7920),      // Grenade Launcher, level 40
                (114340, CrystiteSdbId, 7920),      // Burst Rifle, level 40
                (124524, CrystiteSdbId, 7123),      // Perk Unlock: Offensive OS Daemon
                (30298, CrystiteSdbId, 80),         // Ammo Pack
                (56811, CrystiteSdbId, 40),         // Scan Hammer
            ])
        },
        {
            77, ("Supply Officer Reed", GearTitleId,
            [
                (134432, CrystiteSdbId, 2120),      // Mine Launcher, level 41
                (134672, CrystiteSdbId, 2120),      // Sniper Rifle, level 41
                (134472, CrystiteSdbId, 2120),      // Phason Thrower, level 41
                (134752, CrystiteSdbId, 2120),      // Bio Rifle, level 41
                (134512, CrystiteSdbId, 2120),      // Fusion Cannon, level 41
                (134552, CrystiteSdbId, 2120),      // Photon Lance, level 41
                (134632, CrystiteSdbId, 2120),      // Shock Rail, level 41
                (134592, CrystiteSdbId, 2120),      // Rotary Cannon, level 41
                (134712, CrystiteSdbId, 2120),      // Charge Rifle, level 41
                (134792, CrystiteSdbId, 2120),      // Bolt Driver, level 41
                (143260, CrystiteSdbId, 1420),      // Mighty Charge, level 41
                (134952, CrystiteSdbId, 1420),      // Fuel Air Bomb, level 41
                (135112, CrystiteSdbId, 1420),      // Supercharge, level 41
                (135432, CrystiteSdbId, 1420),      // Healing Dome, level 41
                (135272, CrystiteSdbId, 1420),      // Necrosis, level 41
                (139762, CrystiteSdbId, 1420),      // Dreadfield, level 41
                (135712, CrystiteSdbId, 1420),      // Electrical Storm, level 41
                (135552, CrystiteSdbId, 1420),      // Fortify, level 41
                (139526, CrystiteSdbId, 1420),      // Eruption, level 41
                (135872, CrystiteSdbId, 1420),      // Overload, level 41
                (132388, CrystiteSdbId, 3520),      // Healing Generator, level 41
                (132628, CrystiteSdbId, 3520),      // Heavy Armor, level 41
                (132708, CrystiteSdbId, 3520),      // Heavy Turret, level 41
                (132108, CrystiteSdbId, 3520),      // Afterburner, level 41
                (132908, CrystiteSdbId, 3520),      // Cryo Bolt, level 41
                (142351, CrystiteSdbId, 7123),      // Perk Unlock: Scavenger's Aim
                (30298, CrystiteSdbId, 80),         // Ammo Pack
                (56811, CrystiteSdbId, 40),         // Scan Hammer
            ])
        },
        {
            78, ("Supply Officer Smith", GearTitleId,
            [
                (131659, CrystiteSdbId, 2600),      // Plasma Cannon, level 42
                (131779, CrystiteSdbId, 2600),      // Smart Blaster, level 42
                (131819, CrystiteSdbId, 2600),      // Arc Thrower, level 42
                (131699, CrystiteSdbId, 2600),      // Heavy Machine Gun, level 42
                (131739, CrystiteSdbId, 2600),      // Marksman Rifle, level 42
                (131859, CrystiteSdbId, 2260),      // Assault Rifle, level 42
                (131979, CrystiteSdbId, 2260),      // Sub-Machine Gun, level 42
                (131899, CrystiteSdbId, 2260),      // Shotgun, level 42
                (131939, CrystiteSdbId, 2260),      // Grenade Launcher, level 42
                (132019, CrystiteSdbId, 2260),      // Burst Rifle, level 42
                (135073, CrystiteSdbId, 1500),      // Pulsar, level 42
                (134833, CrystiteSdbId, 1500),      // Thermal Wave, level 42
                (135393, CrystiteSdbId, 1500),      // Emergency Response, level 42
                (135193, CrystiteSdbId, 1500),      // Creeping Death, level 42
                (135913, CrystiteSdbId, 1500),      // Sundering Blast, level 42
                (136033, CrystiteSdbId, 1500),      // Thunderdome, level 42
                (130641, CrystiteSdbId, 1500),      // Multi Turret, level 42
                (135633, CrystiteSdbId, 1500),      // Bulwark, level 42
                (139447, CrystiteSdbId, 1500),      // Execution, level 42
                (135833, CrystiteSdbId, 1500),      // SIN Scrambler, level 42
                (132189, CrystiteSdbId, 3740),      // Shockwave, level 42
                (132309, CrystiteSdbId, 3740),      // Heroism, level 42
                (132469, CrystiteSdbId, 3740),      // Absorption Bomb, level 42
                (132829, CrystiteSdbId, 3740),      // Anti-Personnel Turret, level 42
                (132989, CrystiteSdbId, 3740),      // Artillery Strike, level 42
                (142333, CrystiteSdbId, 2678),      // Perk Unlock: Aviator
                (30298, CrystiteSdbId, 80),         // Ammo Pack
                (56811, CrystiteSdbId, 40),         // Scan Hammer
            ])
        },
        {
            79, ("Supply Officer Bryson", GearTitleId,
            [
                (134434, CrystiteSdbId, 2400),      // Mine Launcher, level 43
                (134674, CrystiteSdbId, 2400),      // Sniper Rifle, level 43
                (134474, CrystiteSdbId, 2400),      // Phason Thrower, level 43
                (134754, CrystiteSdbId, 2400),      // Bio Rifle, level 43
                (134514, CrystiteSdbId, 2400),      // Fusion Cannon, level 43
                (134554, CrystiteSdbId, 2400),      // Photon Lance, level 43
                (134634, CrystiteSdbId, 2400),      // Shock Rail, level 43
                (134594, CrystiteSdbId, 2400),      // Rotary Cannon, level 43
                (134714, CrystiteSdbId, 2400),      // Charge Rifle, level 43
                (134794, CrystiteSdbId, 2400),      // Bolt Driver, level 43
                (135004, CrystiteSdbId, 4000),      // Hellfire, level 43
                (134884, CrystiteSdbId, 4000),      // Fuel Cloud, level 43
                (132230, CrystiteSdbId, 4000),      // Healing Wave, level 43
                (135164, CrystiteSdbId, 4000),      // Poison Trail, level 43
                (132590, CrystiteSdbId, 4000),      // Penetrating Rounds, level 43
                (143333, CrystiteSdbId, 4000),      // Gravity Pull, level 43
                (135484, CrystiteSdbId, 4000),      // Shield Wall, level 43
                (135604, CrystiteSdbId, 4000),      // Boomerang Shot, level 43
                (132950, CrystiteSdbId, 4000),      // SIN Beacon, level 43
                (139498, CrystiteSdbId, 4000),      // Smoke Screen, level 43
                (142371, CrystiteSdbId, 7123),      // Perk Unlock: Animal Trainer
                (30298, CrystiteSdbId, 80),         // Ammo Pack
                (56811, CrystiteSdbId, 40),         // Scan Hammer
            ])
        },
        {
            80, ("Supply Officer Mandel", GearTitleId,
            [
                (131661, CrystiteSdbId, 2560),      // Plasma Cannon, level 44
                (131781, CrystiteSdbId, 2560),      // Smart Blaster, level 44
                (131821, CrystiteSdbId, 2560),      // Arc Thrower, level 44
                (131701, CrystiteSdbId, 2560),      // Heavy Machine Gun, level 44
                (131741, CrystiteSdbId, 2560),      // Marksman Rifle, level 44
                (131861, CrystiteSdbId, 2240),      // Assault Rifle, level 44
                (131981, CrystiteSdbId, 2240),      // Sub-Machine Gun, level 44
                (131901, CrystiteSdbId, 2240),      // Shotgun, level 44
                (131941, CrystiteSdbId, 2240),      // Grenade Launcher, level 44
                (132021, CrystiteSdbId, 2240),      // Burst Rifle, level 44
                (132141, CrystiteSdbId, 1700),      // Overcharge, level 44
                (132341, CrystiteSdbId, 1700),      // Poison Ball, level 44
                (135955, CrystiteSdbId, 1700),      // Charge, level 44
                (132501, CrystiteSdbId, 1700),      // Overclock, level 44
                (135795, CrystiteSdbId, 1700),      // Teleport Beacon, level 44
                (135045, CrystiteSdbId, 1700),      // Adrenaline Rush, level 44
                (132431, CrystiteSdbId, 4240),      // Turret Mode, level 44
                (132071, CrystiteSdbId, 4240),      // Meteor Strike, level 44
                (132791, CrystiteSdbId, 4240),      // Supply Station, level 44
                (139419, CrystiteSdbId, 4240),      // Remote Explosive, level 44
                (142370, CrystiteSdbId, 7123),      // Perk Unlock: Preventive Medicine
                (30298, CrystiteSdbId, 80),         // Ammo Pack
                (56811, CrystiteSdbId, 40),         // Scan Hammer
            ])
        },
        {
            81, ("Supply Officer Wyland", GearTitleId,
            [
                (134996, CrystiteSdbId, 3800),      // Hellfire, level 45
                (135076, CrystiteSdbId, 3800),      // Pulsar, level 45
                (134876, CrystiteSdbId, 3800),      // Fuel Cloud, level 45
                (134836, CrystiteSdbId, 3800),      // Thermal Wave, level 45
                (135396, CrystiteSdbId, 3800),      // Emergency Response, level 45
                (132222, CrystiteSdbId, 3800),      // Healing Wave, level 45
                (135196, CrystiteSdbId, 3800),      // Creeping Death, level 45
                (135156, CrystiteSdbId, 3800),      // Poison Trail, level 45
                (132582, CrystiteSdbId, 3800),      // Penetrating Rounds, level 45
                (135916, CrystiteSdbId, 3800),      // Sundering Blast, level 45
                (143309, CrystiteSdbId, 3800),      // Gravity Pull, level 45
                (136036, CrystiteSdbId, 3800),      // Thunderdome, level 45
                (143416, CrystiteSdbId, 3800),      // Deployable Shield, level 45
                (130644, CrystiteSdbId, 3800),      // Multi Turret, level 45
                (135596, CrystiteSdbId, 3800),      // Boomerang Shot, level 45
                (135636, CrystiteSdbId, 3800),      // Bulwark, level 45
                (132862, CrystiteSdbId, 3800),      // Decoy, level 45
                (132942, CrystiteSdbId, 3800),      // SIN Beacon, level 45
                (143014, CrystiteSdbId, 3800),      // Assassinate, level 45
                (135836, CrystiteSdbId, 3800),      // SIN Scrambler, level 45
                (134446, CrystiteSdbId, 5933),      // Mine Launcher, level 45
                (134686, CrystiteSdbId, 5933),      // Sniper Rifle, level 45
                (134486, CrystiteSdbId, 5933),      // Phason Thrower, level 45
                (134766, CrystiteSdbId, 5933),      // Bio Rifle, level 45
                (134526, CrystiteSdbId, 5933),      // Fusion Cannon, level 45
                (134566, CrystiteSdbId, 5933),      // Photon Lance, level 45
                (134646, CrystiteSdbId, 5933),      // Shock Rail, level 45
                (134606, CrystiteSdbId, 5933),      // Rotary Cannon, level 45
                (134726, CrystiteSdbId, 5933),      // Charge Rifle, level 45
                (134806, CrystiteSdbId, 5933),      // Bolt Driver, level 45
                (142369, CrystiteSdbId, 7123),      // Perk Unlock: Melding Infection
                (30298, CrystiteSdbId, 80),         // Ammo Pack
                (56811, CrystiteSdbId, 40),         // Scan Hammer
            ])
        },
    };

    private static Dictionary<uint, List<VendorOffer>> _offers;
    private static Dictionary<ulong, VendorOffer> _byProduct;

    public static IEnumerable<uint> VendorIds => Vendors.Keys.Concat(FixedVendors.Keys);

    public static bool TryGetTitle(uint vendorId, out string title, out ushort titleId)
    {
        if (FixedVendors.TryGetValue(vendorId, out var fixedVendor))
        {
            title = fixedVendor.Title;
            titleId = fixedVendor.TitleId;
            return true;
        }

        var found = Vendors.TryGetValue(vendorId, out var vendor);
        title = vendor.Title;
        titleId = vendor.TitleId;
        return found;
    }

    public static bool TryGetOffers(uint vendorId, out List<VendorOffer> offers)
    {
        EnsureBuilt();
        return _offers.TryGetValue(vendorId, out offers);
    }

    public static bool TryGetOffer(ulong productGuid, out VendorOffer offer)
    {
        EnsureBuilt();
        return _byProduct.TryGetValue(productGuid, out offer);
    }

    public static VendorProductsResponse BuildResponse(uint vendorId)
    {
        if (!TryGetOffers(vendorId, out var offers))
        {
            return null;
        }

        return new VendorProductsResponse
        {
            VendorId = vendorId,
            Id = vendorId,
            RemoteId = vendorId,
            Title = TryGetTitle(vendorId, out var title, out _) ? title : string.Empty,
            FactionId = 1,
            FactionDiscounts = [],
            Products = offers.Select(offer => new VendorProduct
            {
                GUID = offer.ProductGuid,
                SdbId = offer.ItemSdbId,
                Quantity = 1,
                Duration = 0,
                Prices = [new VendorProductPrice { GUID = offer.PriceGuid, CurrencyType = "resource", CurrencyRemoteId = offer.CurrencySdbId, Amount = offer.Amount }],
                Restrictions = [],
                Priority = 0,
            }).ToArray(),
        };
    }

    private static Func<RootItem, bool> ClassGear(ushort[] certs, byte itemType)
        => item => item.RequiredLevel == GearLevel
                   && item.Type == itemType
                   && item.ApprovalState == ApprovedState
                   && item.ModuleTable != 0
                   && item.Quality == EpicQuality
                   && certs.Contains(item.ClassCertId)
                   && !MiscItems.Contains(item.SdbId);

    private static Func<RootItem, bool> FactionGear(ushort factionId)
        => item => item.RequiredLevel == GearLevel
                   && item.Type == FrameModuleType
                   && item.ApprovalState == ApprovedState
                   && item.ModuleTable != 0
                   && item.Quality == EpicQuality
                   && item.FactionId == factionId
                   && SDBInterface.GetAbilityModule(item.SdbId) is { } module
                   && GearPieceModuleTypes.Contains(module.ModuleType);

    private static bool SecondaryOrAuxWeapon(RootItem item)
        => item.RequiredLevel == GearLevel
           && item.ApprovalState == ApprovedState
           && item.ModuleTable != 0
           && item.Quality == EpicQuality
           && ((item.Type == WeaponType && item.ClassCertId == 0)
               || (item.Type == AbilityType && SDBInterface.GetAbilityModule(item.SdbId) is { ModuleType: AuxWeaponModuleType }));

    private static Func<RootItem, bool> PlayerModule(byte tierId)
        => item => item.Type == ModuleType
                   && item.TierId == tierId
                   && item.ApprovalState == ApprovedState
                   && SDBInterface.GetItemModule(item.SdbId) is { IsPlayerUsable: 1 };

    private static void EnsureBuilt()
    {
        if (_offers != null)
        {
            return;
        }

        var offers = new Dictionary<uint, List<VendorOffer>>();
        var byProduct = new Dictionary<ulong, VendorOffer>();
        var items = SDBInterface.GetAllRootItems()
            .OrderBy(item => item.Type)
            .ThenBy(item => item.ClassCertId)
            .ThenBy(item => item.ItemSubtype)
            .ThenBy(item => item.SdbId)
            .ToList();

        foreach (var (vendorId, (title, _, sells, price)) in Vendors)
        {
            var list = new List<VendorOffer>();
            foreach (var item in items.Where(sells))
            {
                var productGuid = ((ulong)vendorId << ProductGuidShift) | (uint)list.Count;
                var offer = new VendorOffer(productGuid, productGuid | PriceGuidBit, vendorId, item.SdbId, CreditsSdbId, price);
                list.Add(offer);
                byProduct[productGuid] = offer;
            }

            if (list.Count > MaxProducts)
            {
                Logger.Warning("Vendor {VendorId} ({Title}) has {Count} products, keeping the first {Max}", vendorId, title, list.Count, MaxProducts);
                foreach (var dropped in list.Skip(MaxProducts))
                {
                    byProduct.Remove(dropped.ProductGuid);
                }

                list = list.Take(MaxProducts).ToList();
            }

            Logger.Information("Vendor {VendorId} ({Title}): {Count} products", vendorId, title, list.Count);
            offers[vendorId] = list;
        }

        foreach (var (vendorId, (title, _, fixedItems)) in FixedVendors)
        {
            var list = new List<VendorOffer>();
            foreach (var (item, currency, price) in fixedItems)
            {
                if (SDBInterface.GetRootItem(item) == null)
                {
                    Logger.Warning("Vendor {VendorId} ({Title}): item {Item} isn't in the SDB", vendorId, title, item);
                    continue;
                }

                var productGuid = ((ulong)vendorId << ProductGuidShift) | (uint)list.Count;
                var offer = new VendorOffer(productGuid, productGuid | PriceGuidBit, vendorId, item, currency, price);
                list.Add(offer);
                byProduct[productGuid] = offer;
            }

            Logger.Information("Vendor {VendorId} ({Title}): {Count} products", vendorId, title, list.Count);
            offers[vendorId] = list;
        }

        _byProduct = byProduct;
        _offers = offers;
    }
}
