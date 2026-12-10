using System.Collections.Generic;
using AeroMessages.GSS.Generic.Event.EncounterView;
using SinCardTimer = AeroMessages.GSS.Timer;

namespace GameServer.Systems.Encounters.Encounters;

/// <summary>
///     The countdown at the top middle of the screen with its label ("Defend the Dropship", "Time Remaining", ...), the
///     one the LGV races use. Missions show one with this encounter and take it away when the time is up or changes.
/// </summary>
public sealed class HudTimerEncounter : BaseEncounter
{
    public HudTimerEncounter(IShard shard, ulong entityId, HashSet<INetworkPlayer> players, uint label, ulong endsAtMs)
        : base(shard, entityId, players)
    {
        Label = label;
        EndsAtMs = endsAtMs;
        View = new HudTimerView
        {
            hudtimer_labelProp = label,
            hudtimer_timerProp = new SinCardTimer { Micro = endsAtMs * 1000, State = SinCardTimer.TimerState.CountingDown },
        };
    }

    public uint Label { get; }

    public ulong EndsAtMs { get; }

    public override HudTimerView View { get; }
}
