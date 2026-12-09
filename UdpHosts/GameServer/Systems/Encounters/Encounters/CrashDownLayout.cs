using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;

namespace GameServer.Systems.Encounters.Encounters;

/// <summary>
///     Where the objects of Crash Down stand, placed in Blender and exported by crashdown_blender.py to
///     <c>Content/zones/1003/crashdown_layout.json</c>. Each object has a kind (the start of its Blender name:
///     epave, oilspill, rivers, atterrissage, depart_vol, rocher, piece, vague, boss), a position and a rotation.
/// </summary>
public sealed class CrashDownLayout
{
    public const string FileName = "crashdown_layout.json";

    private readonly List<Placed> _objects = [];

    public bool IsEmpty => _objects.Count == 0;

    /// <summary>When the layout file was last written, to notice a new export from Blender</summary>
    public static DateTime LastWrite(IShard shard, uint zoneId)
    {
        var path = Path.Combine(Path.GetFullPath(shard.Settings.ContentPath), "zones", zoneId.ToString(), FileName);
        return File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
    }

    public static CrashDownLayout Load(IShard shard, uint zoneId)
    {
        var layout = new CrashDownLayout();
        try
        {
            var path = Path.Combine(Path.GetFullPath(shard.Settings.ContentPath), "zones", zoneId.ToString(), FileName);
            if (!File.Exists(path))
            {
                return layout;
            }

            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            foreach (var obj in doc.RootElement.GetProperty("objects").EnumerateArray())
            {
                var pos = obj.GetProperty("pos").EnumerateArray().Select(v => v.GetSingle()).ToArray();
                if (MathF.Abs(pos[0]) < 1f && MathF.Abs(pos[1]) < 1f && MathF.Abs(pos[2]) < 1f)
                {
                    continue; // left at the 3D cursor's start (0, 0, 0), not placed
                }

                var rot = obj.TryGetProperty("rot", out var r) ? r.EnumerateArray().Select(v => v.GetSingle()).ToArray() : [1f, 0f, 0f, 0f];
                layout._objects.Add(new Placed(
                    obj.GetProperty("kind").GetString()?.ToLowerInvariant() ?? string.Empty,
                    obj.TryGetProperty("name", out var n) ? n.GetString() ?? string.Empty : string.Empty,
                    new Vector3(pos[0], pos[1], pos[2]),
                    Quaternion.Normalize(new Quaternion(rot[1], rot[2], rot[3], rot[0])), // Blender writes w, x, y, z
                    obj.TryGetProperty("model", out var m) && m.TryGetUInt32(out var model) ? model : 0));
            }

            shard.Logger.Information("Crash Down: layout {Path} with {Count} objects", path, layout._objects.Count);
        }
        catch (Exception ex)
        {
            shard.Logger.Warning(ex, "Crash Down: could not read the layout");
        }

        return layout;
    }

    /// <summary>Writes one object (its kind as name) into the layout file, replacing the objects of that kind</summary>
    /// <summary>Adds one more object of a kind (mur.001, mur.002...), or removes them all when clear is set</summary>
    public static int AddOrClear(IShard shard, uint zoneId, string kind, Vector3 position, Quaternion gameRotation, bool clear)
    {
        var path = Path.Combine(Path.GetFullPath(shard.Settings.ContentPath), "zones", zoneId.ToString(), FileName);
        var objects = new List<Dictionary<string, object>>();
        var count = 0;
        if (File.Exists(path))
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            foreach (var obj in doc.RootElement.GetProperty("objects").EnumerateArray())
            {
                if (obj.GetProperty("kind").GetString() == kind)
                {
                    if (clear)
                    {
                        continue;
                    }

                    count++;
                }

                objects.Add(JsonSerializer.Deserialize<Dictionary<string, object>>(obj.GetRawText()));
            }
        }

        if (!clear)
        {
            count++;
            var r = Quaternion.Conjugate(gameRotation);
            objects.Add(new Dictionary<string, object>
            {
                ["name"] = $"{kind}.{count:000}",
                ["kind"] = kind,
                ["pos"] = new[] { MathF.Round(position.X, 3), MathF.Round(position.Y, 3), MathF.Round(position.Z, 3) },
                ["rot"] = new[] { r.W, r.X, r.Y, r.Z },
            });
        }

        File.WriteAllText(path, JsonSerializer.Serialize(new { zone = zoneId, objects }, new JsonSerializerOptions { WriteIndented = true }));
        return clear ? 0 : count;
    }

    /// <summary>Same, with a rotation already in Blender's convention</summary>
    public static string SaveOneBlender(IShard shard, uint zoneId, string kind, Vector3 position, Quaternion rotation, uint model = 0)
        => SaveOne(shard, zoneId, kind, position, Quaternion.Conjugate(rotation), model);

    public static string SaveOne(IShard shard, uint zoneId, string kind, Vector3 position, Quaternion rotation, uint model = 0)
    {
        var path = Path.Combine(Path.GetFullPath(shard.Settings.ContentPath), "zones", zoneId.ToString(), FileName);
        var objects = new List<Dictionary<string, object>>();
        if (File.Exists(path))
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            foreach (var obj in doc.RootElement.GetProperty("objects").EnumerateArray())
            {
                if (obj.GetProperty("kind").GetString() == kind)
                {
                    continue;
                }

                objects.Add(JsonSerializer.Deserialize<Dictionary<string, object>>(obj.GetRawText()));
            }
        }

        objects.Add(new Dictionary<string, object>
        {
            ["name"] = kind,
            ["kind"] = kind,
            ["pos"] = new[] { MathF.Round(position.X, 3), MathF.Round(position.Y, 3), MathF.Round(position.Z, 3) },
            ["rot"] = new[] { rotation.W, -rotation.X, -rotation.Y, -rotation.Z }, // game rotation -> Blender (inverse)
        });
        if (model != 0)
        {
            objects[^1]["model"] = model;
        }

        File.WriteAllText(path, JsonSerializer.Serialize(new { zone = zoneId, objects }, new JsonSerializerOptions { WriteIndented = true }));
        return path;
    }

    public Placed? First(string kind) => _objects.Where(o => o.Kind == kind).OrderBy(o => o.Name, StringComparer.Ordinal).Select(o => (Placed?)o).FirstOrDefault();

    public List<Placed> All(string kind) => _objects.Where(o => o.Kind == kind).OrderBy(o => o.Name, StringComparer.Ordinal).ToList();

    public readonly record struct Placed(string Kind, string Name, Vector3 Position, Quaternion Rotation, uint Model = 0)
    {
        /// <summary>The object's +Y axis on the ground, the way its nose points in Blender</summary>
        public Vector2 Heading
        {
            get
            {
                var f = Vector3.Transform(Vector3.UnitY, Rotation);
                var flat = new Vector2(f.X, f.Y);
                return flat.LengthSquared() < 1e-4f ? new Vector2(0, 1) : Vector2.Normalize(flat);
            }
        }
    }
}
