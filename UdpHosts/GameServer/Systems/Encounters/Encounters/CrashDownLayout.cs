#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using Shared.Content;
using Shared.Content.Zones;
using Shared.Content.Zones.Encounters;

namespace GameServer.Systems.Encounters.Encounters;

/// <summary>
///     Where the objects of Crash Down stand and its tunable numbers: the <c>crash-down</c> entry of
///     <c>Content/zones/1003/encounters.json</c> (schema: encounters.schema.json, crash_down). Written by the Blender
///     add-on (crashdown_blender.py) and by the crashdown command. The mission code still asks for objects by their
///     Blender kind (epave, porte, explosifs, atterrissage, depart_vol, oilspill, rivers, boss, vague, piece, garde,
///     mur), mapped to the entry's fields here. Orientations in the file are game orientations, the
///     <see cref="Placed.Rotation" /> handed to the mission stays in Blender's convention (the inverse), as before.
///     The old <c>crashdown_layout.json</c> is still read when the entry doesn't exist yet, and moved over on the first save.
/// </summary>
public sealed class CrashDownLayout
{
    public const string FileName = "encounters.json";
    public const string OldFileName = "crashdown_layout.json";
    private const string EntryId = "crash-down";

    private readonly List<Placed> _objects = [];

    public bool IsEmpty => _objects.Count == 0;

    /// <summary>The tunable numbers of the mission (defaults when the file has none)</summary>
    public CrashDownSettings Settings { get; private set; } = new();

    /// <summary>When the layout was last written, to notice a new export from Blender</summary>
    public static DateTime LastWrite(IShard shard, uint zoneId)
    {
        var a = PathOf(shard, zoneId, FileName);
        var b = PathOf(shard, zoneId, OldFileName);
        var ta = File.Exists(a) ? File.GetLastWriteTimeUtc(a) : DateTime.MinValue;
        var tb = File.Exists(b) ? File.GetLastWriteTimeUtc(b) : DateTime.MinValue;
        return ta > tb ? ta : tb;
    }

    public static CrashDownLayout Load(IShard shard, uint zoneId)
    {
        var layout = new CrashDownLayout();
        try
        {
            var entry = ReadEntry(shard, zoneId);
            if (entry != null)
            {
                layout.Settings = entry.Settings ?? new CrashDownSettings();
                layout._objects.AddRange(ToPlaced(entry));
                shard.Logger.Information("Crash Down: {Count} objects from the crash-down entry of {Path}", layout._objects.Count, PathOf(shard, zoneId, FileName));
            }
            else
            {
                layout._objects.AddRange(LoadOld(shard, zoneId));
                shard.Logger.Information("Crash Down: {Count} objects from the old {File}", layout._objects.Count, OldFileName);
            }
        }
        catch (Exception ex)
        {
            shard.Logger.Warning(ex, "Crash Down: could not read the layout");
        }

        return layout;
    }

    /// <summary>Adds one more object of a list kind (mur, vague, garde...), or removes them all when clear is set</summary>
    public static int AddOrClear(IShard shard, uint zoneId, string kind, Vector3 position, Quaternion gameRotation, bool clear)
    {
        var entry = CurrentEntry(shard, zoneId);
        var list = ListOf(entry, kind);
        if (list == null)
        {
            WriteEntry(shard, zoneId, Single(entry, kind, position, gameRotation, 0));
            return 1;
        }

        var items = clear ? new List<NamedPose>() : new List<NamedPose>(list);
        if (!clear)
        {
            items.Add(new NamedPose { Name = $"{kind}.{items.Count + 1:000}", Position = Round(position), Orientation = gameRotation });
        }

        WriteEntry(shard, zoneId, WithList(entry, kind, items));
        return clear ? 0 : items.Count;
    }

    /// <summary>Same, with a rotation already in Blender's convention</summary>
    public static string SaveOneBlender(IShard shard, uint zoneId, string kind, Vector3 position, Quaternion rotation, uint model = 0)
        => SaveOne(shard, zoneId, kind, position, Quaternion.Conjugate(rotation), model);

    /// <summary>Puts one object (a game rotation) in place of every object of its kind</summary>
    public static string SaveOne(IShard shard, uint zoneId, string kind, Vector3 position, Quaternion rotation, uint model = 0)
    {
        var entry = CurrentEntry(shard, zoneId);
        entry = ListOf(entry, kind) != null
            ? WithList(entry, kind, [new NamedPose { Name = kind, Position = Round(position), Orientation = rotation }])
            : Single(entry, kind, position, rotation, model);
        WriteEntry(shard, zoneId, entry);
        return PathOf(shard, zoneId, FileName);
    }

    public Placed? First(string kind) => _objects.Where(o => o.Kind == kind).OrderBy(o => o.Name, StringComparer.Ordinal).Select(o => (Placed?)o).FirstOrDefault();

    public List<Placed> All(string kind) => _objects.Where(o => o.Kind == kind).OrderBy(o => o.Name, StringComparer.Ordinal).ToList();

    private static string PathOf(IShard shard, uint zoneId, string file) => Path.Combine(Path.GetFullPath(shard.Settings.ContentPath), "zones", zoneId.ToString(), file);

    private static Vector3 Round(Vector3 v) => new(MathF.Round(v.X, 3), MathF.Round(v.Y, 3), MathF.Round(v.Z, 3));

    // The entry as it is now, or one built from the old layout file the first time
    private static ZoneCrashDown CurrentEntry(IShard shard, uint zoneId)
    {
        var entry = ReadEntry(shard, zoneId);
        if (entry != null)
        {
            return entry;
        }

        var fresh = new ZoneCrashDown { Id = EntryId };
        foreach (var placed in LoadOld(shard, zoneId))
        {
            var game = Quaternion.Conjugate(placed.Rotation);
            fresh = ListOf(fresh, placed.Kind) != null
                ? WithList(fresh, placed.Kind, [.. ListOf(fresh, placed.Kind)!, new NamedPose { Name = placed.Name, Position = placed.Position, Orientation = game }])
                : Single(fresh, placed.Kind, placed.Position, game, placed.Model);
        }

        return fresh;
    }

    private static List<ZoneEncounter> ReadAll(IShard shard, uint zoneId)
    {
        var path = PathOf(shard, zoneId, FileName);
        return File.Exists(path) ? ContentJson.Read(ContentKinds.Encounters, File.ReadAllText(path), path).ToList() : [];
    }

    private static ZoneCrashDown? ReadEntry(IShard shard, uint zoneId) => ReadAll(shard, zoneId).OfType<ZoneCrashDown>().FirstOrDefault();

    // Rewrites the zone's encounters file in the content format, the other encounters stay as they are
    private static void WriteEntry(IShard shard, uint zoneId, ZoneCrashDown entry)
    {
        var path = PathOf(shard, zoneId, FileName);
        var all = ReadAll(shard, zoneId).Where(e => e is not ZoneCrashDown).ToList();
        all.Add(entry);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, ContentJson.Write(ContentKinds.Encounters, all));
    }

    private static IEnumerable<Placed> ToPlaced(ZoneCrashDown e)
    {
        Placed? One(string kind, Pose? pose) => pose == null ? null : new Placed(kind, kind, pose.Position, Quaternion.Conjugate(pose.Orientation));

        if (e.Wreck != null)
        {
            yield return new Placed("epave", "epave", e.Wreck.Position, Quaternion.Conjugate(e.Wreck.Orientation), e.Wreck.Type);
        }

        foreach (var p in new[] { One("porte", e.Door), One("explosifs", e.Explosives), One("atterrissage", e.Landing), One("depart_vol", e.Departure), One("oilspill", e.Oilspill), One("rivers", e.Rivers), One("boss", e.Boss) })
        {
            if (p is { } placed)
            {
                yield return placed;
            }
        }

        foreach (var kind in new[] { "vague", "piece", "garde", "mur" })
        {
            foreach (var np in ListOf(e, kind)!)
            {
                yield return new Placed(kind, np.Name, np.Position, Quaternion.Conjugate(np.Orientation));
            }
        }
    }

    private static List<NamedPose>? ListOf(ZoneCrashDown e, string kind) => kind switch
    {
        "vague" => e.WaveGates,
        "piece" => e.PartPoints,
        "garde" => e.GuardPoints,
        "mur" => e.Walls,
        _ => null,
    };

    private static ZoneCrashDown WithList(ZoneCrashDown e, string kind, List<NamedPose> items) => kind switch
    {
        "vague" => e with { WaveGates = items },
        "piece" => e with { PartPoints = items },
        "garde" => e with { GuardPoints = items },
        "mur" => e with { Walls = items },
        _ => e,
    };

    private static ZoneCrashDown Single(ZoneCrashDown e, string kind, Vector3 position, Quaternion game, uint model)
    {
        var pose = new Pose { Position = Round(position), Orientation = game };
        return kind switch
        {
            "epave" => e with { Wreck = new PlacedObject { Type = model != 0 ? model : e.Wreck?.Type ?? 0, Position = pose.Position, Orientation = game } },
            "porte" => e with { Door = pose },
            "explosifs" => e with { Explosives = pose },
            "atterrissage" => e with { Landing = pose },
            "depart_vol" => e with { Departure = pose },
            "oilspill" => e with { Oilspill = pose },
            "rivers" => e with { Rivers = pose },
            "boss" => e with { Boss = pose },
            _ => e,
        };
    }

    // The layout file before the encounters entry: objects with kind, pos and a Blender rotation [w, x, y, z]
    private static List<Placed> LoadOld(IShard shard, uint zoneId)
    {
        var result = new List<Placed>();
        var path = PathOf(shard, zoneId, OldFileName);
        if (!File.Exists(path))
        {
            return result;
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
            result.Add(new Placed(
                obj.GetProperty("kind").GetString()?.ToLowerInvariant() ?? string.Empty,
                obj.TryGetProperty("name", out var n) ? n.GetString() ?? string.Empty : string.Empty,
                new Vector3(pos[0], pos[1], pos[2]),
                Quaternion.Normalize(new Quaternion(rot[1], rot[2], rot[3], rot[0])),
                obj.TryGetProperty("model", out var m) && m.TryGetUInt32(out var model) ? model : 0));
        }

        return result;
    }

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
