using System.Collections.Generic;
using System.Numerics;

namespace Shared.Content.Zones.Encounters;

/// <summary>
///     The Chosen bomb a watchtower capture can throw in once the garrison is dead: the bomb arrives shielded by
///     generators, the players destroy them and defuse the bomb before its timer runs out. If it goes off, the garrison
///     comes back. The terminal stays locked while the bomb is there.
/// </summary>
public sealed record ZoneWatchtowerBomb
{
    /// <summary>Chance from 0 to 1 that the bomb comes when the garrison dies.</summary>
    public float Chance { get; init; } = 0.5f;

    /// <summary>Seconds the players have to defuse it.</summary>
    public uint Seconds { get; init; } = 120;

    /// <summary>Where the bomb lands, next to the terminal when left out.</summary>
    public Vector3? Position { get; init; }

    /// <summary>Where its shield generators stand, three around the bomb when left out.</summary>
    public List<Vector3> Generators { get; init; } = [];

    public uint BombType { get; init; } = 2731;

    public uint DisarmedType { get; init; } = 2764;

    public uint GeneratorType { get; init; } = 2568;

    /// <summary>SDB texts of the frame's activity line while the generators stand and once the bomb can be defused.</summary>
    public uint GeneratorsText { get; init; } = 215359;

    public uint DefuseText { get; init; } = 188921;

    /// <summary>SDB texts of the banners when the bomb is defused or goes off.</summary>
    public uint DefusedBanner { get; init; } = 477859;

    public uint ExplodedBanner { get; init; } = 477861;

    public string? ArrivedMessage { get; init; }

    public string? DefusedMessage { get; init; }

    public string? ExplodedMessage { get; init; }
}
