using System.Collections.Generic;
using AeroMessages.GSS.Generic.Event.EncounterView;

namespace GameServer.Systems.Encounters.Encounters;

/// <summary>An encounter that only shows an arc frame to one player, for the mtest admin command.</summary>
public class TestArcEncounter : BaseEncounter
{
    public TestArcEncounter(IShard shard, ulong entityId, INetworkPlayer player, uint nameTextId, uint activityTextId)
        : base(shard, entityId, new HashSet<INetworkPlayer> { player })
    {
        View = new ArcView
        {
            arc_nameProp = nameTextId,
            activity_stringProp = activityTextId,
            activity_visibleProp = (ushort)(activityTextId != 0 ? 1 : 0),
            healthbar_1_visibleProp = 0,
        };
    }

    public override ArcView View { get; }
}
