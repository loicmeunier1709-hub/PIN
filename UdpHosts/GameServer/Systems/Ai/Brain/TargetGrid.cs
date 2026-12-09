#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;
using GameServer.Entities;
using GameServer.Entities.Character;

namespace GameServer.Systems.Ai.Brain;

/// <summary>
///     Spatial hash of the living characters of the shard, rebuilt once per AI tick, so each NPC only looks at the
///     cells around it instead of every entity of the shard (O(n) instead of O(n²)).
/// </summary>
public sealed class TargetGrid
{
    private const float _cellSize = 32f;

    private readonly Dictionary<long, List<CharacterEntity>> _cells = [];
    private readonly Stack<List<CharacterEntity>> _pool = new();

    public void Rebuild(IEnumerable<IEntity> entities)
    {
        foreach (var list in _cells.Values)
        {
            list.Clear();
            _pool.Push(list);
        }

        _cells.Clear();
        foreach (var entity in entities)
        {
            if (entity is not CharacterEntity { IsAlive: true } character)
            {
                continue;
            }

            var key = Key(Cell(character.Position.X), Cell(character.Position.Y));
            if (!_cells.TryGetValue(key, out var list))
            {
                list = _pool.Count > 0 ? _pool.Pop() : new List<CharacterEntity>(8);
                _cells[key] = list;
            }

            list.Add(character);
        }
    }

    /// <summary>Adds to <paramref name="output" /> every character whose horizontal distance to center is within radius.</summary>
    public void Query(Vector3 center, float radius, List<CharacterEntity> output)
    {
        output.Clear();
        var minX = Cell(center.X - radius);
        var maxX = Cell(center.X + radius);
        var minY = Cell(center.Y - radius);
        var maxY = Cell(center.Y + radius);
        var r2 = radius * radius;
        for (var x = minX; x <= maxX; x++)
        {
            for (var y = minY; y <= maxY; y++)
            {
                if (!_cells.TryGetValue(Key(x, y), out var list))
                {
                    continue;
                }

                foreach (var c in list)
                {
                    var dx = c.Position.X - center.X;
                    var dy = c.Position.Y - center.Y;
                    if ((dx * dx) + (dy * dy) <= r2)
                    {
                        output.Add(c);
                    }
                }
            }
        }
    }

    private static int Cell(float v) => (int)MathF.Floor(v / _cellSize);

    private static long Key(int x, int y) => ((long)x << 32) ^ (uint)y;
}
