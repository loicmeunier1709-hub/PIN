using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace GameServer.Systems.Resources;

/// <summary>
///     What the ground holds at a spot. The live servers had resource maps per zone that never reached the client,
///     so this one is made up: every ore has its own smooth noise field over the zone, with cells of a few hundred
///     meters, which gives veins where one ore dominates and plain ground where they mix. A second field says how rich
///     the spot is. The same spot always reads the same, so the scan hammer and the thumper agree.
/// </summary>
public static class ResourceMap
{
    // Iron, tungsten, titanium and uranium ore
    public static readonly IReadOnlyList<uint> Ores = [86668, 86670, 86671, 86674];

    public static readonly IReadOnlyDictionary<uint, string> OreNames = new Dictionary<uint, string>
    {
        [86668] = "Minerai de fer",
        [86670] = "Minerai de tungstène",
        [86671] = "Minerai de titane",
        [86674] = "Minerai d'uranium",
    };

    // Rarer ores are less common where they occur at all: iron, tungsten, titanium, uranium
    private static readonly float[] _oreWeights = [1.0f, 0.8f, 0.6f, 0.45f];

    private const float CellSize = 220f;
    private const float RichnessCellSize = 160f;

    /// <summary>
    ///     The ores at a spot with their share from 0 to 1, the biggest first, how rich the spot is (0.5 to 1.6) and the
    ///     area's ore tier (1 to 4). The tier follows the level band of the nearest outpost, like the live game where the
    ///     low level Coral Forest only held iron and tungsten and titanium and uranium waited in the high level areas.
    ///     Ores above the tier aren't in the ground at all.
    /// </summary>
    public static (List<(uint Ore, float Share)> Ores, float Richness, int Tier) At(IShard shard, Vector3 position)
    {
        var tier = AreaTier(shard, position);
        var zoneId = shard.ZoneId;

        // Sharpened so that veins stand out from mixed ground
        var weights = Ores
            .Select((ore, index) => (ore, weight: index < tier ? _oreWeights[index] * MathF.Pow(Noise(zoneId, (uint)index + 1, position, CellSize), 3f) : 0f))
            .ToList();
        var total = weights.Sum(w => w.weight);
        var shares = weights
            .Where(w => w.weight > 0f)
            .Select(w => (w.ore, share: w.weight / total))
            .OrderByDescending(w => w.share)
            .ToList();
        if (shares.Count == 0)
        {
            shares.Add((Ores[0], 1f));
        }

        var richness = 0.5f + (1.1f * Noise(zoneId, 99, position, RichnessCellSize));
        return (shares, richness, tier);
    }

    /// <summary>How many of <see cref="Ores" /> the area holds, from the level band of the nearest outpost.</summary>
    public static int AreaTier(IShard shard, Vector3 position)
    {
        if (!shard.Outposts.TryGetValue(shard.ZoneId, out var outposts) || outposts.Count == 0)
        {
            return 2;
        }

        var nearest = outposts.Values.MinBy(outpost => Vector3.DistanceSquared(outpost.Position, position));
        var band = StaticDB.SDBInterface.GetLevelBand(nearest.Outpost_ObserverView.LevelBandIdProp);
        var level = band?.Max ?? 15;
        return level switch
        {
            <= 14 => 2,
            <= 24 => 3,
            _ => 4,
        };
    }

    // Value noise from 0 to 1, bilinear between the corners of the cell
    private static float Noise(uint zoneId, uint channel, Vector3 position, float cellSize)
    {
        var x = position.X / cellSize;
        var y = position.Y / cellSize;
        var x0 = (int)MathF.Floor(x);
        var y0 = (int)MathF.Floor(y);
        var fx = Smooth(x - x0);
        var fy = Smooth(y - y0);

        var a = Hash(zoneId, channel, x0, y0);
        var b = Hash(zoneId, channel, x0 + 1, y0);
        var c = Hash(zoneId, channel, x0, y0 + 1);
        var d = Hash(zoneId, channel, x0 + 1, y0 + 1);
        return Lerp(Lerp(a, b, fx), Lerp(c, d, fx), fy);
    }

    private static float Smooth(float t) => t * t * (3f - (2f * t));

    private static float Lerp(float a, float b, float t) => a + ((b - a) * t);

    private static float Hash(uint zoneId, uint channel, int x, int y)
    {
        unchecked
        {
            var h = (zoneId * 0x9E3779B1u) ^ (channel * 0x85EBCA77u) ^ ((uint)x * 0xC2B2AE3Du) ^ ((uint)y * 0x27D4EB2Fu);
            h ^= h >> 15;
            h *= 0x2C1B3C6Du;
            h ^= h >> 12;
            h *= 0x297A2D39u;
            h ^= h >> 15;
            return (h & 0xFFFFFF) / (float)0xFFFFFF;
        }
    }
}
