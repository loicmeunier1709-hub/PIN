#nullable enable
using System.Collections.Generic;
using AeroMessages.GSS.Generic.Event.EncounterView;
using GameServer.Systems.Encounters;

namespace GameServer.Systems.Otto;

/// <summary>The mission frame of an Otto event at the top of the screen: "ARES Mission" and the objective, with an ally's health bar</summary>
public sealed class OttoArc : BaseEncounter
{
    public const uint AresMission = 164248;      // "ARES Mission"

    public OttoArc(IShard shard, ulong entityId, HashSet<INetworkPlayer> players, uint activity, CharacterEntityHealth? health)
        : base(shard, entityId, players)
    {
        View = new ArcView
        {
            arc_nameProp = AresMission,
            activity_stringProp = activity,
            activity_visibleProp = 1,
            healthbar_1_visibleProp = (ushort)(health != null ? 1 : 0),
        };
        if (health != null)
        {
            View.healthbar_1Prop = health.Id;
        }
    }

    public override ArcView View { get; }
}

/// <summary>Whose health the frame shows</summary>
public sealed record CharacterEntityHealth(AeroMessages.Common.EntityId Id);
