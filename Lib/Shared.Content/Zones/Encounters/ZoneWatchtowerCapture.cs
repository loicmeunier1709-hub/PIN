using System.Collections.Generic;

namespace Shared.Content.Zones.Encounters;

/// <summary>
///     A watchtower a hostile faction holds with a garrison from a spawn region. Killing the garrison hands the outpost
///     to the friendly faction and turns its services on, after a while the hostiles take it back and the garrison
///     returns. While the hostiles hold it, the services listed here can't be used.
/// </summary>
public sealed record ZoneWatchtowerCapture : ZoneEncounter
{
    /// <summary>The outpost id in this zone's outposts file.</summary>
    public required uint Outpost { get; init; }

    /// <summary>The id of the spawn region that holds the garrison.</summary>
    public required string Region { get; init; }

    /// <summary>Ids of entries in this zone's deployables file that only work while the friendly faction holds the tower.</summary>
    public List<string> Services { get; init; } = [];

    /// <summary>
    ///     Id of the watchtower terminal in this zone's deployables file. When set, killing the garrison isn't enough: a
    ///     player then has to hack the terminal to take the tower. Without one the tower changes hands as the garrison dies.
    /// </summary>
    public string? Terminal { get; init; }

    public byte HostileFaction { get; init; } = 2;

    public byte FriendlyFaction { get; init; } = 1;

    /// <summary>
    ///     How long the friendly faction holds the tower before the next Chosen attack. Without an <see cref="Attack" /> the
    ///     hostiles simply take it back after this long.
    /// </summary>
    public required NumberRange RetakeSeconds { get; init; }

    /// <summary>The Chosen squad that tries to take the tower back, none when left out.</summary>
    public ZoneWatchtowerAttack? Attack { get; init; }

    /// <summary>The Chosen device that brings the garrison back, none when left out.</summary>
    public ZoneWatchtowerSpawner? Spawner { get; init; }

    /// <summary>Said in zone chat when the players take the tower, and when the hostiles take it back.</summary>
    public string? CapturedMessage { get; init; }

    public string? LostMessage { get; init; }

    /// <summary>Said in zone chat once the garrison is dead and the terminal can be hacked.</summary>
    public string? ClearedMessage { get; init; }

    /// <summary>SDB text shown as a banner on the screen of the players near the tower when they take it, 0 for none.</summary>
    public uint CapturedBanner { get; init; }

    /// <summary>SDB text shown as a banner when the hostiles take the tower back, 0 for none.</summary>
    public uint LostBanner { get; init; }

    /// <summary>SDB text of the encounter frame shown to players near the tower while the hostiles hold it, 0 for none.</summary>
    public uint ArcName { get; init; }

    /// <summary>SDB text of the frame's activity line while the garrison stands.</summary>
    public uint ArcKillText { get; init; }

    /// <summary>SDB text of the frame's activity line once the garrison is dead and the terminal can be hacked.</summary>
    public uint ArcHackText { get; init; }

    /// <summary>The Chosen bomb that can come once the garrison is dead, none when left out.</summary>
    public ZoneWatchtowerBomb? Bomb { get; init; }

    /// <summary>How close to the tower a player has to be to see the banners and the frame, in meters.</summary>
    public float BannerRange { get; init; } = 1000f;
}
