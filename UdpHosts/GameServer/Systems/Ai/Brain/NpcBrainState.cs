namespace GameServer.Systems.Ai.Brain;

/// <summary>High-level state of an NPC brain (IA v2). Display/debug and leash logic read it.</summary>
public enum NpcBrainState
{
    Idle,
    Alert,
    Chase,
    Engage,
    Returning,
    Dead,
}
