#nullable enable
using System.Numerics;
using AeroMessages.Common;
using AeroMessages.GSS.Character.Controller;

namespace GameServer.Systems.Encounters;

/// <summary>
///     The game's own map markers (Character MissionAndMarkerController, PersonalMapMarkers): an icon of
///     dbencounterdata::MapMarkerInfo on the world map and the minimap, with a title, and for the types that have it a
///     waypoint on screen and the navigation line. No client mod needed.
/// </summary>
public static class NativeMapMarkers
{
    // dbencounterdata::MapMarkerInfo
    public const ushort AresMission = 104;          // "ARES Mission", navigation and waypoint
    public const ushort CoreMission = 449;          // "Core Mission Map Marker", the story missions
    public const ushort Waypoint = 231;             // "Waypoint"
    public const ushort Eliminate = 280;            // "Eliminate"
    public const ushort Defend = 327;               // "Defend"
    public const ushort SupplyCache = 221;          // "Supply Cache", things to pick up
    public const ushort Reach = 275;                // "Reach", where to bring them
    public const ushort BountyTarget = 39;          // "Bounty Target"

    /// <summary>
    ///     A marker of an encounter (the mission's frame), told apart from the encounter's other markers by markerId (the
    ///     entity it points at, or any number of its own)
    /// </summary>
    public static PersonalMapMarkerData Make(ushort type, uint titleId, uint descriptionId, Vector3 at, ulong encounterId, ulong markerId)
    {
        return new PersonalMapMarkerData
        {
            MarkerType = type,
            TitleId = titleId,
            DescriptionId = descriptionId,
            EncounterId = new EntityId { Backing = encounterId, ControllerId = Controller.Encounter },
            EncounterMarkerId = new EntityId { Backing = markerId, ControllerId = Controller.Generic },
            HasDuration = 0,
            Position = at,
        };
    }
}
