using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using GameServer.StaticDB;

namespace GameServer.Systems.Crafting;

public class CraftInput
{
    public uint Item { get; set; }
    public uint Quantity { get; set; }
}

/// <summary>A manufacturing blueprint of the old printer (dbitems::Blueprints type 0), or one of this server's own</summary>
public class ManufacturingPlan
{
    public int Id { get; set; }
    public string Name { get; set; }
    public int Level { get; set; }
    public int Time { get; set; }
    public uint Output { get; set; }
    public uint Quantity { get; set; }
    public int Research { get; set; }
    public bool Live { get; set; }
    public List<CraftInput> Inputs { get; set; } = [];
}

/// <summary>A research blueprint (dbitems::Blueprints type 2): what it costs and the research that must come first</summary>
public class ResearchPlan
{
    public int Id { get; set; }
    public string Name { get; set; }
    public int Time { get; set; }
    public uint Crystite { get; set; }
    public uint Points { get; set; }
    public int Prerequisite { get; set; }
}

/// <summary>
///     The printer's blueprints, read from StaticDB/CustomData/crafting_blueprints.json. That file was extracted from the
///     SDB: the manufacturing and research blueprints whose output and ingredients still exist, the French item names
///     (the server has no localized text of its own), and the hybrid components whose recipes never were in the SDB.
/// </summary>
public static class CraftingData
{
    private static readonly Lazy<Loaded> Data = new(Load);

    public static IReadOnlyDictionary<int, ManufacturingPlan> Manufacturing => Data.Value.Manufacturing;

    public static IReadOnlyDictionary<int, ResearchPlan> Research => Data.Value.Research;

    public static ILookup<int, ManufacturingPlan> UnlockedBy => Data.Value.UnlockedBy;

    private static readonly Lazy<Dictionary<uint, uint>> SalvageTables = new(() =>
    {
        // dbitems::SalvageRewards (RootItem.salvage_rewards -> loot table), extracted to salvage_rewards.json
        var file = "./StaticDB/CustomData/salvage_rewards.json";
        if (!File.Exists(file))
        {
            file = Path.Combine(AppContext.BaseDirectory, "StaticDB", "CustomData", "salvage_rewards.json");
        }

        var map = new Dictionary<uint, uint>();
        if (File.Exists(file))
        {
            foreach (var pair in System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file)) ?? [])
            {
                if (uint.TryParse(pair.Key, out var id) && uint.TryParse(pair.Value, out var table) && table != 0)
                {
                    map[id] = table;
                }
            }
        }

        return map;
    });

    /// <summary>The loot table an item is salvaged with, 0 when it has none</summary>
    public static uint SalvageTable(uint salvageRewardsId) => SalvageTables.Value.GetValueOrDefault(salvageRewardsId);

    public static string ItemName(uint item)
    {
        if (Data.Value.Names.TryGetValue(item.ToString(CultureInfo.InvariantCulture), out var name))
        {
            return name;
        }

        return $"objet {item}";
    }

    public static string Normalize(string text)
    {
        var decomposed = (text ?? string.Empty).ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder();
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                builder.Append(c);
            }
        }

        return builder.ToString();
    }

    public static int ItemLevel(uint item)
    {
        var root = SDBInterface.GetRootItem(item);
        return root == null ? 0 : Math.Max(root.Level, root.RequiredLevel);
    }

    private static Loaded Load()
    {
        var file = "./StaticDB/CustomData/crafting_blueprints.json";
        if (!File.Exists(file))
        {
            file = Path.Combine(AppContext.BaseDirectory, "StaticDB", "CustomData", "crafting_blueprints.json");
        }

        var raw = JsonSerializer.Deserialize<RawFile>(File.ReadAllText(file), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        return new Loaded
        {
            Manufacturing = raw.Manufacturing.ToDictionary(plan => plan.Id),
            Research = raw.Research.ToDictionary(plan => plan.Id),
            UnlockedBy = raw.Manufacturing.Where(plan => plan.Research != 0).ToLookup(plan => plan.Research),
            Names = raw.Names ?? [],
        };
    }

    private class RawFile
    {
        public List<ManufacturingPlan> Manufacturing { get; set; } = [];
        public List<ResearchPlan> Research { get; set; } = [];
        public Dictionary<string, string> Names { get; set; } = [];
    }

    private class Loaded
    {
        public Dictionary<int, ManufacturingPlan> Manufacturing { get; init; }
        public Dictionary<int, ResearchPlan> Research { get; init; }
        public ILookup<int, ManufacturingPlan> UnlockedBy { get; init; }
        public Dictionary<string, string> Names { get; init; }
    }
}
