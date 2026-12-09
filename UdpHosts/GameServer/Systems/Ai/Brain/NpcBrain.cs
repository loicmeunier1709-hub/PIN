#nullable enable
using System.Numerics;

namespace GameServer.Systems.Ai.Brain;

/// <summary>
///     The decision state of one NPC (IA v2): its state machine state, its home (spawn point) and leash, and its
///     threat table. Owned by <see cref="NpcMovementComponent" />, driven by <see cref="NpcBehaviorSystem" />.
/// </summary>
public sealed class NpcBrain
{
    public NpcBrainState State { get; private set; } = NpcBrainState.Idle;

    public ulong StateSince { get; private set; }

    public ThreatTable Threat { get; } = new();

    /// <summary>Where the NPC was spawned. Only NPCs with a home leash back to it.</summary>
    public Vector3? Home { get; private set; }

    /// <summary>How far from home the NPC may chase before giving up (0 = computed from its aggro radius).</summary>
    public float LeashRadius { get; set; }

    /// <summary>The wander radius to restore once back home.</summary>
    public float HomeWanderRadius { get; private set; }

    /// <summary>Last time the NPC hit something or got hit (shard ms).</summary>
    public ulong LastCombatActivity { get; set; }

    /// <summary>Last time the brain ran its full decision (shard ms). Decisions are time-sliced.</summary>
    public ulong LastThink { get; set; }

    /// <summary>Which of the time slices this NPC decides on (-1 = not assigned yet). Handed out round-robin.</summary>
    public int ThinkSlot { get; set; } = -1;

    /// <summary>Set by events (hit, pack alert) to make the brain decide on the very next tick.</summary>
    public bool NeedsThink { get; set; }

    // Line-of-sight cache: one raycast per target per window instead of one per tick
    public ulong LosTargetId { get; set; }

    public bool LosResult { get; set; }

    public ulong LosUntil { get; set; }

    // Last known position of the current target (IA v2 step 4): where it was last seen and when
    public ulong LastSeenTargetId { get; set; }

    public Vector3 LastSeenPos { get; set; }

    public ulong LastSeenTime { get; set; }

    /// <summary>The NPC already went to the last known position (or gave up): track the real one now.</summary>
    public bool ChaseDone { get; set; }

    public void SetHome(Vector3 home, float wanderRadius)
    {
        Home = home;
        HomeWanderRadius = wanderRadius;
    }

    public bool SetState(NpcBrainState state, ulong now)
    {
        if (State == state)
        {
            return false;
        }

        State = state;
        StateSince = now;
        return true;
    }
}
