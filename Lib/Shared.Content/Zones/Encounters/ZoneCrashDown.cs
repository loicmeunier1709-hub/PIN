using System.Collections.Generic;
using System.Numerics;
using System.Text.Json.Serialization;

namespace Shared.Content.Zones.Encounters;

/// <summary>
///     The Crash Down story mission (zone 1003): the Accord dropship flies the players to Oilspill's wreck on Harvester
///     Island, they blow the door open, defend it, gather parts for the repair and leave. The flow lives in the server's
///     CrashDown encounter, this entry holds where everything stands and the tunable numbers. Placed in Blender
///     (crashdown_blender.py) or in game with the crashdown command, both write this entry.
/// </summary>
public sealed record ZoneCrashDown : ZoneEncounter
{
    /// <summary>The wreck. Its type is the SDB deployable of the wreck model, 0 for the server's default.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PlacedObject? Wreck { get; init; }

    /// <summary>The wreck's door, where the explosive charge goes.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Pose? Door { get; init; }

    /// <summary>The explosives cache the players pick up.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Pose? Explosives { get; init; }

    /// <summary>Where the players' dropship sets down.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Pose? Landing { get; init; }

    /// <summary>Where the dropship flight starts.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Pose? Departure { get; init; }

    /// <summary>Where Oilspill and Rivers come out of the wreck.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Pose? Oilspill { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Pose? Rivers { get; init; }

    /// <summary>Where the boss shows up.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Pose? Boss { get; init; }

    /// <summary>Where the waves come from.</summary>
    public List<NamedPose> WaveGates { get; init; } = [];

    /// <summary>Where the repair parts lie.</summary>
    public List<NamedPose> PartPoints { get; init; } = [];

    /// <summary>Where monsters guard the parts, spawned once each.</summary>
    public List<NamedPose> GuardPoints { get; init; } = [];

    /// <summary>Invisible walls around the wreck.</summary>
    public List<NamedPose> Walls { get; init; } = [];

    public CrashDownSettings Settings { get; init; } = new();
}

/// <summary>A pose with a name, for objects that come several of a kind.</summary>
public sealed record NamedPose
{
    public required string Name { get; init; }

    public required Vector3 Position { get; init; }

    public Quaternion Orientation { get; init; } = Quaternion.Identity;
}

/// <summary>The tunable numbers of Crash Down. Rebuilt from 1.6/1.7 videos, the live server's values aren't known.</summary>
public sealed record CrashDownSettings
{
    /// <summary>How long the players defend the wreck while the charge arms (1.7: 4 minutes).</summary>
    public uint DefendSeconds { get; init; } = 240;

    /// <summary>Repair parts to bring to Oilspill (1.7: 0/10).</summary>
    public uint PartsNeeded { get; init; } = 10;

    /// <summary>"Darkslip Arrival Time", the time the players have for the parts.</summary>
    public uint DarkslipSeconds { get; init; } = 420;

    /// <summary>"Dropship Leaves in", the time to get on board at the end.</summary>
    public uint LeaveSeconds { get; init; } = 120;

    public uint WaveSeconds { get; init; } = 30;

    public uint RepairWaveSeconds { get; init; } = 45;

    /// <summary>Wave monsters alive at once for one player.</summary>
    public uint MaxAlive { get; init; } = 6;

    /// <summary>Monsters at each guard point for one player.</summary>
    public uint GuardsPerPoint { get; init; } = 4;

    /// <summary>More wave monsters alive at once for each player after the first.</summary>
    public uint ExtraAlivePerPlayer { get; init; } = 3;

    /// <summary>More health for every enemy for each player after the first, 0.5 = +50 %.</summary>
    public float HealthPerExtraPlayer { get; init; } = 0.5f;

    /// <summary>Enemy level in Hardcore.</summary>
    public byte HardcoreLevel { get; init; } = 40;
}
