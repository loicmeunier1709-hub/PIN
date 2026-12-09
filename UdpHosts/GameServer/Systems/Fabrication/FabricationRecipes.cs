using System.Collections.Generic;
using System.Linq;

namespace GameServer.Systems.Fabrication;

/// <summary>A fabrication recipe of the SDB, dbfabrication::Recipe, with the columns the server uses so far.</summary>
public readonly record struct FabricationRecipe(uint Id, uint BaseActions, uint BaseLevel, uint BaseQuantity, float BaseBuildTime, uint ResultLootTableId, uint ItemType);

/// <summary>
///     The recipes of dbfabrication::Recipe in the 1962 SDB, written out from the client's database, without the
///     tutorial and example recipes (item type 17). PIN doesn't load the dbfabrication tables yet.
/// </summary>
public static class FabricationRecipes
{
    public static readonly IReadOnlyList<FabricationRecipe> All =
    [
        new(124820, 32, 1, 1, 0f, 7800, 10), // 
        new(137088, 10, 50, 1, 0f, 7802, 0), // TEST WPN L50
        new(137143, 9, 39, 1, 0f, 0, 0), // TEST WPN L39
        new(137198, 8, 28, 1, 0f, 0, 0), // TEST WPN L28
        new(137199, 7, 17, 1, 0f, 0, 0), // TEST WPN L17
        new(138535, 8, 15, 1, 0f, 7617, 10), // Chassis Tier 1
        new(138796, 9, 26, 1, 0f, 7617, 10), // Chassis Tier 2
        new(138797, 10, 37, 1, 0f, 7617, 10), // Chassis Tier 3
        new(138798, 11, 50, 1, 0f, 7617, 10), // Chassis Tier 4
        new(139298, 8, 21, 1, 0f, 7617, 10), // Headgear Tier 1
        new(139299, 9, 32, 1, 0f, 7617, 10), // Headgear Tier 2
        new(139305, 10, 43, 1, 0f, 7617, 10), // Headgear Tier 3
        new(139306, 11, 50, 1, 0f, 7617, 10), // Headgear Tier 4
        new(139307, 8, 17, 1, 0f, 7617, 10), // Arms Gear Tier 1
        new(139308, 9, 28, 1, 0f, 7617, 10), // Arms Gear Tier 2
        new(139309, 10, 39, 1, 0f, 7617, 10), // Arms Gear Tier 3
        new(139310, 11, 50, 1, 0f, 7617, 10), // Arms Gear Tier 4
        new(139311, 8, 19, 1, 0f, 7617, 10), // Legs Gear Tier 1
        new(139312, 9, 30, 1, 0f, 7617, 10), // Legs Gear Tier 2
        new(139313, 10, 41, 1, 0f, 7617, 10), // Legs Gear Tier 3
        new(139314, 11, 50, 1, 0f, 7617, 10), // Legs Gear Tier 4
        new(139315, 8, 15, 1, 0f, 7617, 10), // Reactor Tier 1
        new(139316, 9, 26, 1, 0f, 7617, 10), // Reactor Tier 2
        new(139317, 10, 37, 1, 0f, 7617, 10), // Reactor Tier 3
        new(139318, 11, 50, 1, 0f, 7617, 10), // Reactor Tier 4
        new(139319, 8, 19, 1, 0f, 7617, 10), // Operating System Tier 1
        new(139320, 9, 2, 1, 0f, 7617, 10), // Operating System Tier 2
        new(139321, 10, 2, 1, 0f, 7617, 10), // Operating System Tier 3
        new(139322, 11, 50, 1, 0f, 7617, 10), // Operating System Tier 4
        new(139384, 8, 16, 1, 0f, 7802, 1), // Assault Rifle Tier 1
        new(139561, 9, 27, 1, 0f, 7802, 1), // Assault Rifle Tier 2
        new(139562, 10, 38, 1, 0f, 7802, 1), // Assault Rifle Tier 3
        new(139563, 11, 50, 1, 0f, 7802, 1), // Assault Rifle Tier 4
        new(139564, 8, 17, 1, 0f, 7807, 0), // Shotgun Tier 1
        new(139565, 9, 28, 1, 0f, 7807, 1), // Shotgun Tier 2
        new(139566, 10, 39, 1, 0f, 7807, 1), // Shotgun Tier 3
        new(139567, 11, 39, 1, 0f, 7807, 0), // Shotgun Tier 4
        new(139568, 8, 18, 1, 0f, 7812, 1), // Burst Rifle Tier 1
        new(139569, 9, 29, 1, 0f, 7812, 0), // Burst Rifle Tier 2
        new(139570, 10, 40, 1, 0f, 7812, 1), // Burst Rifle Tier 3
        new(139571, 11, 50, 1, 0f, 7812, 0), // Burst Rifle Tier 4
        new(139572, 8, 20, 1, 0f, 7817, 1), // Grenade Launcher Tier 1
        new(139573, 9, 31, 1, 0f, 7817, 1), // Grenade Launcher Tier 2
        new(139574, 10, 42, 1, 0f, 7817, 1), // Grenade Launcher Tier 3
        new(139575, 11, 50, 1, 0f, 7817, 0), // Grenade Launcher Tier 4
        new(139576, 8, 21, 1, 0f, 7822, 0), // SMG Tier 1
        new(139577, 9, 32, 1, 0f, 7822, 0), // SMG Tier 2
        new(139578, 10, 43, 1, 0f, 7822, 0), // SMG Tier 3
        new(139579, 11, 50, 1, 0f, 7822, 0), // SMG Tier 4
        new(139581, 8, 15, 1, 0f, 7827, 0), // Plasma Cannon Tier 1
        new(139582, 9, 26, 1, 0f, 7827, 0), // Plasma Cannon Tier 2
        new(139583, 10, 37, 1, 0f, 7827, 0), // Plasma Cannon Tier 3
        new(139584, 11, 50, 1, 0f, 7827, 0), // Plasma Cannon Tier 4
        new(139585, 8, 15, 1, 0f, 7832, 0), // Biomass Launcher Tier 1
        new(139586, 9, 26, 1, 0f, 7832, 0), // Biomass Launcher Tier 2
        new(139587, 10, 37, 1, 0f, 7832, 0), // Biomass Launcher Tier 3
        new(139588, 11, 50, 1, 0f, 7832, 0), // Biomass Launcher Tier 4
        new(139589, 8, 15, 1, 0f, 7837, 0), // Heavy Machine Gun Tier 1
        new(139590, 9, 26, 1, 0f, 7837, 0), // Heavy Machine Gun Tier 2
        new(139591, 10, 37, 1, 0f, 7837, 0), // Heavy Machine Gun Tier 3
        new(139592, 11, 50, 1, 0f, 7837, 0), // Heavy Machine Gun Tier 4
        new(139593, 8, 15, 1, 0f, 7842, 0), // Tesla Rifle Tier 1
        new(139594, 9, 26, 1, 0f, 7842, 0), // Tesla Rifle Tier 2
        new(139595, 10, 37, 1, 0f, 7842, 0), // Tesla Rifle Tier 3
        new(139596, 11, 50, 1, 0f, 7842, 0), // Tesla Rifle Tier 4
        new(139597, 8, 15, 1, 0f, 7847, 0), // R36 Assault Rifle Tier 1
        new(139598, 9, 26, 1, 0f, 7847, 0), // R36 Assault Rifle Tier 2
        new(139599, 10, 37, 1, 0f, 7847, 0), // R36 Assault Rifle Tier 3
        new(139600, 11, 50, 1, 0f, 7847, 0), // R36 Assault Rifle Tier 4
        new(139909, 8, 15, 1, 0f, 7617, 10), // Medical System Tier 1
        new(139910, 9, 15, 1, 0f, 7617, 10), // Medical System Tier 2
        new(139911, 10, 40, 1, 0f, 7617, 10), // Medical System Tier 3
        new(139912, 11, 50, 1, 0f, 7617, 10), // Medical System Tier 4
        new(139936, 8, 15, 1, 0f, 7617, 10), // Plasma Grenade Tier 1
        new(139937, 9, 27, 1, 0f, 7617, 10), // Plasma Grenade Tier 2
        new(139938, 10, 39, 1, 0f, 7617, 10), // Plasma Grenade Tier 3
        new(139951, 10, 17, 1, 0f, 7617, 10), // Overcharge Tier 1
        new(139952, 10, 28, 1, 0f, 7617, 10), // Overcharge Tier 2
        new(139953, 10, 40, 1, 0f, 7617, 10), // Overcharge Tier 3
        new(139954, 10, 19, 1, 0f, 7617, 10), // Afterburner Tier 1
        new(139955, 10, 30, 1, 0f, 7617, 10), // Afterburner Tier 2
        new(139956, 10, 41, 1, 0f, 7617, 10), // Afterburner Tier 3
        new(139957, 10, 21, 1, 0f, 7617, 10), // Crater Tier 1
        new(139958, 10, 32, 1, 0f, 7617, 10), // Crater Tier 2
        new(139959, 10, 44, 1, 0f, 7617, 10), // Crater Tier 3
        new(139990, 10, 16, 1, 0f, 7617, 10), // Shockwave Tier 1
        new(139992, 10, 28, 1, 0f, 7617, 10), // Shockwave Tier 2
        new(139993, 10, 40, 1, 0f, 7617, 10), // Shockwave Tier 3
        new(139994, 8, 20, 1, 0f, 7617, 10), // Thermal Wave Tier 1
        new(139995, 8, 31, 1, 0f, 7617, 10), // Thermal Wave Tier 2
        new(139996, 8, 42, 1, 0f, 7617, 10), // Thermal Wave Tier 3
        new(139997, 8, 25, 1, 0f, 7617, 10), // Immolate Tier 1
        new(139998, 8, 36, 1, 0f, 7617, 10), // Immolate Tier 2
        new(139999, 8, 47, 1, 0f, 7617, 10), // Immolate Tier 3
        new(140000, 8, 30, 1, 0f, 7617, 10), // Inferno Dash Tier 2
        new(140001, 8, 42, 1, 0f, 7617, 10), // Inferno Dash Tier 3
        new(140002, 8, 40, 1, 0f, 7617, 10), // Burn Jets Tier 3
        new(140003, 8, 45, 1, 0f, 7617, 10), // Back Draft Tier 3
        new(140004, 8, 35, 1, 0f, 7617, 10), // Air Fuel Bomb Tier 2
        new(140005, 8, 46, 1, 0f, 7617, 10), // Air Fuel Bomb Tier 3
        new(140007, 8, 20, 1, 0f, 7617, 10), // Disruption Tier 1
        new(140008, 8, 31, 1, 0f, 7617, 10), // Disruption Tier 2
        new(140009, 8, 42, 1, 0f, 7617, 10), // Disruption Tier 3
        new(140010, 8, 25, 1, 0f, 7617, 10), // Missile Barrage Tier 1
        new(140011, 8, 36, 1, 0f, 7617, 10), // Missile Barrage Tier 2
        new(140012, 8, 47, 1, 0f, 7617, 10), // Missile Barrage Tier 3
        new(140013, 8, 30, 1, 0f, 7617, 10), // Trail Blaze Tier 2
        new(140014, 8, 41, 1, 0f, 7617, 10), // Trail Blaze Tier 3
        new(140015, 8, 40, 1, 0f, 7617, 10), // Bombs Away Tier 3
        new(140016, 8, 45, 1, 0f, 7617, 10), // Lightning Rod Tier 3
        new(140017, 8, 35, 1, 0f, 7617, 10), // Tether Field Tier 2
        new(140018, 8, 46, 1, 0f, 7617, 10), // Tether Field Tier 3
        new(140022, 8, 15, 1, 0f, 7617, 10), // Heavy Turret Tier 1
        new(140023, 8, 27, 1, 0f, 7617, 10), // Heavy Turret Tier 2
        new(140024, 8, 39, 1, 0f, 7617, 10), // Heavy Turret Tier 3
        new(140025, 8, 17, 1, 0f, 7617, 10), // Deployable Shield Tier 1
        new(140026, 8, 28, 1, 0f, 7617, 10), // Deployable Shield Tier 2
        new(140027, 8, 39, 1, 0f, 7617, 10), // Deployable Shield Tier 3
        new(140028, 8, 19, 1, 0f, 7617, 10), // Supply Station Tier 1
        new(140029, 8, 30, 1, 0f, 7617, 10), // Supply Station Tier 2
        new(140030, 8, 41, 1, 0f, 7617, 10), // Supply Station Tier 3
        new(140031, 8, 21, 1, 0f, 7617, 10), // Charged Pulse Generator Tier 1
        new(140032, 8, 32, 1, 0f, 7617, 10), // Charged Pulse Generator Tier 2
        new(140033, 8, 44, 1, 0f, 7617, 10), // Charged Pulse Generator Tier 3
        new(140034, 8, 16, 1, 0f, 7617, 10), // Anti-Personel Turret Tier 1
        new(140035, 8, 28, 1, 0f, 7617, 10), // Anti-Personel Turret Tier 2
        new(140036, 8, 28, 1, 0f, 7617, 10), // Anti-Personel Turret Tier 3
        new(140037, 8, 20, 1, 0f, 7617, 10), // Mini Turrets Tier 1
        new(140038, 8, 31, 1, 0f, 7617, 10), // Mini Turrets Tier 2
        new(140039, 8, 42, 1, 0f, 7617, 10), // Mini Turrets Tier 3
        new(140040, 8, 25, 1, 0f, 7617, 10), // Sentinel Pod Tier 1
        new(140041, 8, 36, 1, 0f, 7617, 10), // Sentinel Pod Tier 2
        new(140042, 8, 47, 1, 0f, 7617, 10), // Sentinel Pod Tier 3
        new(140043, 8, 30, 1, 0f, 7617, 10), // Energy Shield Wall Tier 2
        new(140044, 8, 41, 1, 0f, 7617, 10), // Energy Shield Wall Tier 3
        new(140058, 8, 40, 1, 0f, 7617, 10), // Taser Claymores Tier 3
        new(140059, 8, 45, 1, 0f, 7617, 10), // Deconstruct Tier 3
        new(140060, 8, 35, 1, 0f, 7617, 10), // Fortify Tier 2
        new(140061, 8, 46, 1, 0f, 7617, 10), // Fortify Tier 3
        new(140062, 8, 20, 1, 0f, 7617, 10), // Energy Bulwark Tier 1
        new(140063, 8, 31, 1, 0f, 7617, 10), // Energy Bulwark Tier 2
        new(140064, 8, 31, 1, 0f, 7617, 10), // Energy Bulwark Tier 3
        new(140066, 8, 25, 1, 0f, 7617, 10), // Overclocking Station Tier 1
        new(140067, 8, 36, 1, 0f, 7617, 10), // Overclocking Station Tier 2
        new(140068, 8, 47, 1, 0f, 7617, 10), // Overclocking Station Tier 3
        new(140069, 8, 30, 1, 0f, 7617, 10), // Boomerang Station Tier 2
        new(140070, 8, 41, 1, 0f, 7617, 10), // Boomerang Station Tier 3
        new(140071, 8, 40, 1, 0f, 7617, 10), // Weapons Crate Tier 3
        new(140072, 8, 45, 1, 0f, 7617, 10), // Micro Drone Tier 3
        new(140073, 8, 35, 1, 0f, 7617, 10), // Electrical Storm Tier 2
        new(140074, 8, 46, 1, 0f, 7617, 10), // Electrical Storm Tier 3
        new(140075, 8, 15, 1, 0f, 7617, 10), // Heavy Armor Tier 1
        new(140076, 8, 27, 1, 0f, 7617, 10), // Heavy Armor Tier 2
        new(140077, 8, 39, 1, 0f, 7617, 10), // Heavy Armor Tier 3
        new(140078, 8, 17, 1, 0f, 7617, 10), // Turret Mode Tier 1
        new(140079, 8, 28, 1, 0f, 7617, 10), // Turret Mode Tier 2
        new(140080, 8, 40, 1, 0f, 7617, 10), // Turret Mode Tier 3
        new(140081, 8, 19, 1, 0f, 7617, 10), // Explosive Rounds Tier 1
        new(140082, 8, 30, 1, 0f, 7617, 10), // Explosive Rounds Tier 2
        new(140083, 8, 41, 1, 0f, 7617, 10), // Explosive Rounds Tier 3
        new(140084, 8, 21, 1, 0f, 7617, 10), // Absorption Bomb Tier 1
        new(140085, 8, 32, 1, 0f, 7617, 10), // Absorption Bomb Tier 2
        new(140086, 8, 44, 1, 0f, 7617, 10), // Absorption Bomb Tier 3
        new(140087, 8, 16, 1, 0f, 7617, 10), // Mortar Arcfold Tier 1
        new(140088, 8, 28, 1, 0f, 7617, 10), // Mortar Arcfold Tier 2
        new(140089, 8, 40, 1, 0f, 7617, 10), // Mortar Arcfold Tier 3
        new(140090, 8, 20, 1, 0f, 7617, 10), // Energy Forward Shield Tier 1
        new(140222, 8, 31, 1, 0f, 7617, 10), // Energy Forward Shield Tier 2
        new(140223, 8, 42, 1, 0f, 7617, 10), // Energy Forward Shield Tier 3
        new(140224, 8, 25, 1, 0f, 7617, 10), // Energy Thunder Dome Tier 1
        new(140225, 8, 36, 1, 0f, 7617, 10), // Energy Thunder Dome Tier 2
        new(140226, 8, 47, 1, 0f, 7617, 10), // Energy Thunder Dome Tier 3
        new(140227, 8, 30, 1, 0f, 7617, 10), // Teleport Defense Tier 2
        new(140228, 8, 41, 1, 0f, 7617, 10), // Teleport Defense Tier 3
        new(140229, 8, 40, 1, 0f, 7617, 10), // Gravity Bomb Tier 3
        new(140230, 8, 45, 1, 0f, 7617, 10), // Enrage Tier 3
        new(140231, 8, 35, 1, 0f, 7617, 10), // Tremors Tier 2
        new(140232, 8, 46, 1, 0f, 7617, 10), // Tremors Tier 3
        new(140233, 8, 20, 1, 0f, 7617, 10), // Charge Tier 1
        new(140234, 8, 31, 1, 0f, 7617, 10), // Charge Tier 2
        new(140235, 8, 42, 1, 0f, 7617, 10), // Charge Tier 3
        new(140236, 8, 25, 1, 0f, 7617, 10), // Gravity Field Grenade Tier 1
        new(140237, 8, 36, 1, 0f, 7617, 10), // Gravity Field Grenade Tier 2
        new(140238, 8, 47, 1, 0f, 7617, 10), // Gravity Field Grenade Tier 3
        new(140239, 8, 30, 1, 0f, 7617, 10), // Sundering Wave Tier 2
        new(140240, 8, 41, 1, 0f, 7617, 10), // Sundering Wave Tier 3
        new(140241, 8, 40, 1, 0f, 7617, 10), // Tractor Beam Tier 3
        new(140242, 8, 45, 1, 0f, 7617, 10), // Mightly Leap Tier 3
        new(140243, 8, 35, 1, 0f, 7617, 10), // Dread Field Tier 2
        new(140244, 8, 35, 1, 0f, 7617, 10), // Dread Field Tier 3
        new(140245, 8, 15, 1, 0f, 7617, 10), // Healing Generator Tier 1
        new(140246, 8, 27, 1, 0f, 7617, 10), // Healing Generator Tier 2
        new(140247, 8, 39, 1, 0f, 7617, 10), // Healing Generator Tier 3
        new(140248, 8, 17, 1, 0f, 7617, 10), // Poison Ball Tier 1
        new(140249, 8, 28, 1, 0f, 7617, 10), // Poison Ball Tier 2
        new(140250, 8, 40, 1, 0f, 7617, 10), // Poison Ball Tier 3
        new(140251, 8, 19, 1, 0f, 7617, 10), // Healing Wave Tier 1
        new(140252, 8, 30, 1, 0f, 7617, 10), // Healing Wave Tier 2
        new(140253, 8, 41, 1, 0f, 7617, 10), // Healing Wave Tier 3
        new(140254, 8, 21, 1, 0f, 7617, 10), // Triage Tier 1
        new(140255, 8, 32, 1, 0f, 7617, 10), // Triage Tier 2
        new(140256, 8, 44, 1, 0f, 7617, 10), // Triage Tier 3
        new(140257, 8, 16, 1, 0f, 7617, 10), // Chemsprayer Arcfold Tier 1
        new(140258, 8, 28, 1, 0f, 7617, 10), // Chemsprayer Arcfold Tier 2
        new(140259, 8, 40, 1, 0f, 7617, 10), // Chemsprayer Arcfold Tier 3
        new(140260, 8, 20, 1, 0f, 7617, 10), // Healing Pillar Tier 1
        new(140261, 8, 31, 1, 0f, 7617, 10), // Healing Pillar Tier 2
        new(140262, 8, 42, 1, 0f, 7617, 10), // Healing Pillar Tier 3
        new(140263, 8, 25, 1, 0f, 7617, 10), // Healing Ball Tier 1
        new(140264, 8, 36, 1, 0f, 7617, 10), // Healing Ball Tier 2
        new(140265, 8, 47, 1, 0f, 7617, 10), // Healing Ball Tier 3
        new(140266, 8, 30, 1, 0f, 7617, 10), // Emergency Response Tier 2
        new(140267, 8, 41, 1, 0f, 7617, 10), // Emergency Response Tier 3
        new(140268, 8, 40, 1, 0f, 7617, 10), // Triage Drone Tier 3
        new(140269, 8, 45, 1, 0f, 7617, 10), // Medi-Pack Tier 3
        new(140270, 8, 35, 1, 0f, 7617, 10), // Healing Sphere Tier 2
        new(140271, 8, 46, 1, 0f, 7617, 10), // Healing Sphere Tier 3
        new(140272, 8, 20, 1, 0f, 7617, 10), // Creeping Death Tier 1
        new(140273, 8, 31, 1, 0f, 7617, 10), // Creeping Death Tier 2
        new(140274, 8, 42, 1, 0f, 7617, 10), // Creeping Death Tier 3
        new(140275, 8, 25, 1, 0f, 7617, 10), // Poison Trail Tier 1
        new(140276, 8, 36, 1, 0f, 7617, 10), // Poison Trail Tier 2
        new(140277, 8, 47, 1, 0f, 7617, 10), // Poison Trail Tier 3
        new(140278, 8, 30, 1, 0f, 7617, 10), // Evacuate Tier 2
        new(140279, 8, 41, 1, 0f, 7617, 10), // Evacuate Tier 3
        new(140280, 8, 40, 1, 0f, 7617, 10), // Masochism Generator Tier 3
        new(140281, 8, 45, 1, 0f, 7617, 10), // Plague Tier 3
        new(140282, 8, 35, 1, 0f, 7617, 10), // Desecrated Tier 2
        new(140283, 8, 46, 1, 0f, 7617, 10), // Desecrated Tier 3
        new(140509, 8, 15, 1, 0f, 7617, 10), // Cryo Grenade Tier 1
        new(140510, 8, 27, 1, 0f, 7617, 10), // Cryo Grenade Tier 2
        new(140511, 8, 39, 1, 0f, 7617, 10), // Cryo Grenade Tier 3
        new(140512, 8, 17, 1, 0f, 7617, 10), // Decoy Tier 1
        new(140513, 8, 28, 1, 0f, 7617, 10), // Decoy Tier 2
        new(140514, 8, 40, 1, 0f, 7617, 10), // Decoy Tier 3
        new(140515, 8, 19, 1, 0f, 7617, 10), // Sin Beacon Tier 1
        new(140516, 8, 30, 1, 0f, 7617, 10), // Sin Beacon Tier 2
        new(140517, 8, 41, 1, 0f, 7617, 10), // Sin Beacon Tier 3
        new(140518, 8, 21, 1, 0f, 7617, 10), // Resonating Bolts Tier 1
        new(140519, 8, 32, 1, 0f, 7617, 10), // Resonating Bolts Tier 2
        new(140520, 8, 43, 1, 0f, 7617, 10), // Resonating Bolts Tier 3
        new(140521, 8, 16, 1, 0f, 7617, 10), // Artillary Arcfold Tier 1
        new(140522, 8, 28, 1, 0f, 7617, 10), // Artillary Arcfold Tier 2
        new(140523, 8, 40, 1, 0f, 7617, 10), // Artillary Arcfold Tier 3
        new(140524, 8, 20, 1, 0f, 7617, 10), // Execution Tier 1
        new(140525, 8, 31, 1, 0f, 7617, 10), // Execution Tier 2
        new(140526, 8, 42, 1, 0f, 7617, 10), // Execution Tier 3
        new(140527, 8, 25, 1, 0f, 7617, 10), // Smoke Screen Tier 1
        new(140537, 8, 36, 1, 0f, 7617, 10), // Smoke Screen Tier 2
        new(140538, 8, 37, 1, 0f, 7617, 10), // Smoke Screen Tier 3
        new(140539, 8, 30, 1, 0f, 7617, 10), // Remote Flashbang Tier 2
        new(140540, 8, 41, 1, 0f, 7617, 10), // Remote Flashbang Tier 3
        new(140541, 8, 40, 1, 0f, 7617, 10), // Power Shot Tier 3
        new(140542, 8, 45, 1, 0f, 7617, 10), // Duplicate Tier 3
        new(140543, 8, 35, 1, 0f, 7617, 10), // Eruption Rounds Tier 2
        new(140544, 8, 46, 1, 0f, 7617, 10), // Eruption Rounds Tier 3
        new(140545, 8, 20, 1, 0f, 7617, 10), // Sin Scrambler Tier 1
        new(140546, 8, 31, 1, 0f, 7617, 10), // Sin Scrambler Tier 2
        new(140547, 8, 42, 1, 0f, 7617, 10), // Sin Scrambler Tier 3
        new(140548, 8, 25, 1, 0f, 7617, 10), // Teleportal Tier 1
        new(140549, 8, 36, 1, 0f, 7617, 10), // Teleportal Tier 2
        new(140550, 8, 47, 1, 0f, 7617, 10), // Teleportal Tier 3
        new(140551, 8, 30, 1, 0f, 7617, 10), // Power Field Tier 2
        new(140552, 8, 30, 1, 0f, 7617, 10), // Power Field Tier 3
        new(140553, 8, 40, 1, 0f, 7617, 10), // Mark Target Tier 3
        new(140554, 8, 45, 1, 0f, 7617, 10), // Serial Killer Tier 3
        new(140555, 8, 35, 1, 0f, 7617, 10), // Arcing Bolts Tier 2
        new(140556, 8, 46, 1, 0f, 7617, 10), // Arcing Bolts Tier 3
    ];

    private static readonly Dictionary<uint, FabricationRecipe> _byId = All.ToDictionary(recipe => recipe.Id);

    public static FabricationRecipe? Get(uint id) => _byId.TryGetValue(id, out var recipe) ? recipe : null;
}
