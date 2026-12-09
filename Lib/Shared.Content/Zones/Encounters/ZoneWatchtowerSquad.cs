using System.Collections.Generic;
using System.Numerics;
using Shared.Content.Spawns;

namespace Shared.Content.Zones.Encounters;

/// <summary>One Chosen squad of a watchtower attack: where its drop pod lands and who steps out of it.</summary>
public sealed record ZoneWatchtowerSquad
{
    public required Vector3 From { get; init; }

    /// <summary>Who steps out, the attack's members when left out.</summary>
    public List<SpawnMember> Members { get; init; } = [];
}
