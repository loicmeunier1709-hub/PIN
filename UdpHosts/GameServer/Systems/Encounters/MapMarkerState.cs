using AeroMessages.Common;

namespace GameServer.Systems.Encounters;

public class MapMarkerState
{
    public EntityId EncounterId;
    public EntityId EncounterMarkerId;

    /// <summary>Who placed it, for markers a system replaces as a whole (Otto's, the story's)</summary>
    public string Owner;
}