using System.Numerics;

namespace Shared.Content.Zones.Encounters;

/// <summary>
///     The Chosen device in the tower that brings the garrison back. While it stands, a dead garrison returns after
///     <see cref="RespawnSeconds" />. Once it's destroyed nobody comes back until the hostiles take the tower again.
/// </summary>
public sealed record ZoneWatchtowerSpawner
{
    public uint Type { get; init; } = 211;

    /// <summary>Where it stands, next to the terminal when left out.</summary>
    public Vector3? Position { get; init; }

    public uint RespawnSeconds { get; init; } = 45;

    /// <summary>SDB text of the frame's activity line while it stands.</summary>
    public uint ArcText { get; init; } = 285778;

    public string? DestroyedMessage { get; init; }
}
