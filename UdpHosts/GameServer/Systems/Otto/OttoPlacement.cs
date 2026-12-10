#nullable enable
using System;
using System.Numerics;

namespace GameServer.Systems.Otto;

/// <summary>Where an Otto creature can stand: navmesh for its size, real ground, room around, and a path to the center</summary>
internal static class OttoPlacement
{
    public static Vector3? SpotAround(Shard shard, Random random, Vector3 center, float min, float max, float angle, float radius)
    {
        var mesh = shard.Navigation?.For(radius).Mesh;
        if (mesh is not { IsLoaded: true })
        {
            return null;
        }

        var centerOnMesh = mesh.FindNearestPoly(center, 10f, out _, out var c) ? c : center;
        for (var attempt = 0; attempt < 12; attempt++)
        {
            var a = angle + (float)((random.NextDouble() - 0.5) * 0.5 * (attempt + 1));
            var d = min + (float)(random.NextDouble() * (max - min));
            var wanted = center + new Vector3(MathF.Cos(a) * d, MathF.Sin(a) * d, 0f);
            if (!mesh.FindNearestPoly(wanted, 8f, out _, out var onMesh))
            {
                continue;
            }

            // A path that really ends near the center: not on a rock, not across water or a cliff
            var path = mesh.FindPath(onMesh, centerOnMesh);
            if (path is not { Count: > 0 } || Vector3.Distance(path[^1], centerOnMesh) > 5f)
            {
                continue;
            }

            if (!shard.Physics.TryFindSurfaceSpawn(onMesh + (Vector3.UnitZ * 1.5f), -Vector3.UnitZ, 3f, 0.5f, 0.5f, 0, out var ground))
            {
                ground = onMesh + (Vector3.UnitZ * 0.3f);
            }

            if (!Blocked(shard, ground, radius))
            {
                return ground;
            }
        }

        return null;
    }

    private static bool Blocked(Shard shard, Vector3 ground, float radius)
    {
        var from = ground + (Vector3.UnitZ * 1f);
        for (var k = 0; k < 8; k++)
        {
            var a = k * MathF.PI / 4f;
            if (shard.Physics.SegmentRayCast(from, from + (new Vector3(MathF.Cos(a), MathF.Sin(a), 0f) * (radius + 0.4f)), 0, ignoreNpcs: true).Hit)
            {
                return true;
            }
        }

        var up = ground + (Vector3.UnitZ * 0.3f);
        return shard.Physics.SegmentRayCast(up, up + (Vector3.UnitZ * (2.2f + radius)), 0, ignoreNpcs: true).Hit;
    }
}
