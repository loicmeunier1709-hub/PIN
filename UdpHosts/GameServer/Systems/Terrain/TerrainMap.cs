#nullable enable
using System;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using Serilog;

namespace GameServer.Systems.Terrain;

/// <summary>What the ground is at a spot, from the colours of the in-game world map</summary>
public enum TerrainKind : byte
{
    Water = 0,
    Grass = 1,
    Forest = 2,
    Sand = 3,
    Rock = 4,
    None = 255,
}

/// <summary>
///     A zone's ground by 4 m cells (Content/zones/&lt;zone&gt;/terrain.bin, made by Tools/TerrainMap from the client's world
///     map): where the water, the forest, the open land, the sand and the rock are. The server's collision has no water,
///     so this is how it knows not to put a mission or a creature in a lake.
/// </summary>
public sealed class TerrainMap
{
    private readonly byte[] _cells;

    private TerrainMap(int width, int height, float west, float north, float cell, byte[] cells)
    {
        Width = width;
        Height = height;
        West = west;
        North = north;
        Cell = cell;
        _cells = cells;
    }

    public int Width { get; }

    public int Height { get; }

    public float West { get; }

    public float North { get; }

    public float Cell { get; }

    public static TerrainMap? Load(string contentRoot, uint zoneId, ILogger logger)
    {
        var path = Path.Combine(contentRoot, "zones", zoneId.ToString(), "terrain.bin");
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            using var file = File.OpenRead(path);
            using var gzip = new GZipStream(file, CompressionMode.Decompress);
            using var reader = new BinaryReader(gzip);
            if (new string(reader.ReadChars(4)) != "TERR")
            {
                logger.Warning("Terrain map {Path} is not a terrain map", path);
                return null;
            }

            var (width, height) = (reader.ReadInt32(), reader.ReadInt32());
            var (west, north, cell) = (reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            var cells = reader.ReadBytes(width * height);
            if (cells.Length != width * height)
            {
                logger.Warning("Terrain map {Path} is cut short", path);
                return null;
            }

            logger.Information("Terrain map of zone {Zone}: {Width}x{Height} cells of {Cell} m", zoneId, width, height, cell);
            return new TerrainMap(width, height, west, north, cell, cells);
        }
        catch (Exception e)
        {
            logger.Warning(e, "Could not read the terrain map {Path}", path);
            return null;
        }
    }

    public TerrainKind At(float x, float y)
    {
        var col = (int)MathF.Floor((x - West) / Cell);
        var row = (int)MathF.Floor((North - y) / Cell);
        if (col < 0 || row < 0 || col >= Width || row >= Height)
        {
            return TerrainKind.None;
        }

        return (TerrainKind)_cells[(row * Width) + col];
    }

    public TerrainKind At(Vector3 position) => At(position.X, position.Y);

    /// <summary>Water at the spot or within the radius around it</summary>
    public bool WaterNear(Vector3 position, float radius)
    {
        var steps = (int)MathF.Ceiling(radius / Cell);
        for (var dy = -steps; dy <= steps; dy++)
        {
            for (var dx = -steps; dx <= steps; dx++)
            {
                if (((dx * dx) + (dy * dy)) * Cell * Cell > radius * radius)
                {
                    continue;
                }

                if (At(position.X + (dx * Cell), position.Y + (dy * Cell)) == TerrainKind.Water)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>The share of each kind of ground within the radius, by TerrainKind value (0 to 4)</summary>
    public float[] Mix(Vector3 position, float radius)
    {
        var counts = new float[5];
        var total = 0f;
        var steps = (int)MathF.Ceiling(radius / Cell);
        for (var dy = -steps; dy <= steps; dy++)
        {
            for (var dx = -steps; dx <= steps; dx++)
            {
                if (((dx * dx) + (dy * dy)) * Cell * Cell > radius * radius)
                {
                    continue;
                }

                var kind = At(position.X + (dx * Cell), position.Y + (dy * Cell));
                if ((byte)kind < counts.Length)
                {
                    counts[(byte)kind]++;
                    total++;
                }
            }
        }

        for (var i = 0; i < counts.Length && total > 0; i++)
        {
            counts[i] /= total;
        }

        return counts;
    }
}
