using System.Collections.Generic;
using System.Numerics;
using Shared.Content.Spawns;

namespace Shared.Content.Zones.Encounters;

/// <summary>
///     A Chosen squad that marches on the tower while the friendly faction holds it. Once one of them stands within
///     <see cref="CaptureRadius" /> of the tower, the capture countdown runs, it pauses while none of them is inside. When it
///     runs out the hostiles take the tower, when the whole squad is dead the tower is defended.
/// </summary>
public sealed record ZoneWatchtowerAttack
{
    /// <summary>Where the squad arrives from, 120 m off the tower when left out.</summary>
    public Vector3? From { get; init; }

    public List<SpawnMember> Members { get; init; } = [];

    /// <summary>
    ///     The places squads can come from. An attack picks <see cref="SquadCount" /> of them, each lands in its own pod and
    ///     takes its own side of the tower. Without any, one squad comes from <see cref="From" />.
    /// </summary>
    public List<ZoneWatchtowerSquad> Squads { get; init; } = [];

    public NumberRange SquadCount { get; init; } = new(1, 1);

    /// <summary>How far from the tower's middle the squads spread out to hold it, in meters.</summary>
    public float Spread { get; init; } = 15f;

    /// <summary>The Chosen drop pod the squad arrives in, 0 for none. Players can destroy it, else it goes after <see cref="PodSeconds" />.</summary>
    public uint PodType { get; init; } = 1818;

    public uint PodSeconds { get; init; } = 20;

    public NumberRange? Level { get; init; }

    public uint CaptureSeconds { get; init; } = 60;

    public float CaptureRadius { get; init; } = 40f;

    /// <summary>The attack ends as defended when the squad hasn't taken the tower after this many seconds.</summary>
    public uint GiveUpSeconds { get; init; } = 600;

    /// <summary>SDB texts of the frame while the attack runs.</summary>
    public uint ArcName { get; init; } = 468191;

    public uint ArcText { get; init; } = 264033;

    /// <summary>SDB texts of the banners when the attack starts and when it fails.</summary>
    public uint AttackBanner { get; init; } = 151403;

    public uint DefendedBanner { get; init; } = 151406;

    public string? AttackMessage { get; init; }

    public string? DefendedMessage { get; init; }
}
