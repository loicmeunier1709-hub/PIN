using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using GameServer.Entities.Deployable;
using GameServer.Enums;

namespace GameServer.Systems.Crafting;

/// <summary>
///     One way to refine a raw resource at a molecular printer: every <see cref="InputPerOutput"/> units of the raw
///     resource make one unit of the refined one, and each unit made may also give a rarer by-product.
/// </summary>
public record RefineRecipe(string Key, uint Input, uint Output, int Tier, uint InputPerOutput, (uint Item, float Chance)[] Byproducts);

/// <summary>
///     The old (pre-2015) molecular printer: jobs run on a few workbenches in real time, every printer of the world shares
///     them, and what a job makes is collected at any printer once it's done. Refining comes first; manufacturing and
///     research will use the same workbenches. The live game kept refining ratios on its web servers, so the numbers here
///     are this server's own design. Jobs are saved to crafting/ next to the content folder so they survive a restart.
/// </summary>
public static partial class CraftingService
{
    public const uint PrinterType = 446;
    public const float PrinterRange = 10f;
    public const int Workbenches = 2;
    public const uint CrystiteId = 10;
    private const int SecondsPerUnitPerTier = 2;
    private const int MinimumSeconds = 10;

    public static readonly RefineRecipe[] Refining =
    [
        new("fer", 86668, 86667, 1, 5, [(86675, 0.10f)]),
        new("tungstene", 86670, 86669, 2, 5, [(86676, 0.10f)]),
        new("titane", 86671, 86672, 3, 5, [(86678, 0.10f)]),
        new("uranium", 86674, 86673, 4, 5, [(86677, 0.08f), (86700, 0.02f)]),
        new("carapace", 86681, 86679, 1, 5, [(86680, 0.10f)]),
        new("os", 86682, 86683, 2, 5, [(86684, 0.10f)]),
        new("biomasse", 86695, 86696, 3, 5, [(86697, 0.10f)]),
        new("biofluides", 86698, 86699, 4, 5, [(86702, 0.03f)]),
    ];

    public static readonly Dictionary<uint, string> Names = new()
    {
        [10] = "Crystite",
        [86667] = "Barres de fer", [86668] = "Minerai de fer", [86675] = "Blindage en acier",
        [86669] = "Barres de tungstène", [86670] = "Minerai de tungstène", [86676] = "Blindage en tungstène",
        [86671] = "Minerai de titane", [86672] = "Barres de titane", [86678] = "Blindage en titane",
        [86673] = "Barrettes d'uranium", [86674] = "Minerai d'uranium", [86677] = "Cellules d'uranium", [86700] = "Noyaux d'uranium",
        [86679] = "Fibres de chitine", [86680] = "Plastiques bio-améliorés", [86681] = "Fragments de carapace",
        [86682] = "Fragments d'os", [86683] = "Poudre de carbone", [86684] = "Nanotubes de carbone",
        [86695] = "Échantillons de biomasse", [86696] = "Fils de biopolymère", [86697] = "Protéines recombinantes",
        [86698] = "Biofluides crystatiques", [86699] = "Nucléotides crystatiques", [86702] = "Nanovirus",
    };

    private static readonly ConcurrentDictionary<ulong, CraftingState> States = new();
    private static readonly object Gate = new();
    private static readonly Random Rng = new();

    public static string NameOf(uint item) => Names.TryGetValue(item, out var name) ? name : CraftingData.ItemName(item);

    public static long NowMs => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    /// <summary>The nearest molecular printer within reach of a position, or null</summary>
    public static DeployableEntity NearestPrinter(IShard shard, Vector3 position)
    {
        return shard.Entities.Values
            .OfType<DeployableEntity>()
            .Where(d => d.Type == PrinterType && Vector3.Distance(d.Position, position) <= PrinterRange)
            .OrderBy(d => Vector3.Distance(d.Position, position))
            .FirstOrDefault();
    }

    public static CraftingState StateOf(IShard shard, ulong characterId)
    {
        return States.GetOrAdd(characterId, id => Load(shard, id));
    }

    /// <summary>Starts a refining job on a free workbench. Returns what to tell the player.</summary>
    public static string StartRefine(IShard shard, INetworkPlayer player, RefineRecipe recipe, uint? wantedOutputs)
    {
        lock (Gate)
        {
            var state = StateOf(shard, player.CharacterId);
            var bench = FreeBench(state);
            if (bench < 0)
            {
                return $"Tes {Workbenches} établis sont occupés. Récupère ce qui est terminé avec \\craft claim, ou attends qu'une tâche finisse.";
            }

            var owned = player.Inventory.GetResourceQuantity(recipe.Input);
            var possible = owned / recipe.InputPerOutput;
            if (possible == 0)
            {
                return $"Il faut au moins {recipe.InputPerOutput} {NameOf(recipe.Input)} pour raffiner (tu en as {owned}).";
            }

            var outputs = wantedOutputs.HasValue ? Math.Min(wantedOutputs.Value, possible) : possible;
            if (outputs == 0)
            {
                return "Quantité invalide.";
            }

            var cost = outputs * recipe.InputPerOutput;
            if (!player.Inventory.ConsumeResource(recipe.Input, cost))
            {
                return "Impossible de retirer les ressources de ton inventaire.";
            }

            var made = new Dictionary<uint, uint> { [recipe.Output] = outputs, [CrystiteId] = outputs * (uint)recipe.Tier };
            for (var i = 0; i < outputs; i++)
            {
                foreach (var (item, chance) in recipe.Byproducts)
                {
                    if (Rng.NextDouble() < chance)
                    {
                        made[item] = made.GetValueOrDefault(item) + 1;
                    }
                }
            }

            var seconds = Math.Max(MinimumSeconds, (int)outputs * recipe.Tier * SecondsPerUnitPerTier);
            var job = new CraftingJob
            {
                Bench = bench,
                Kind = "refine",
                Label = $"Raffinage : {cost} {NameOf(recipe.Input)}",
                StartedAtMs = NowMs,
                EndsAtMs = NowMs + (seconds * 1000L),
                Outputs = made.Select(pair => new CraftingOutput { Item = pair.Key, Quantity = pair.Value }).ToList(),
            };
            state.Jobs.Add(job);
            Save(shard, player.CharacterId, state);
            ScheduleNotice(shard, player.CharacterId, job);

            return $"Établi {bench + 1} : raffinage de {cost} {NameOf(recipe.Input)} lancé, prêt dans {Duration(seconds)}.";
        }
    }

    /// <summary>Collects every finished job into the inventory. Returns what to tell the player.</summary>
    public static string Claim(IShard shard, INetworkPlayer player)
    {
        lock (Gate)
        {
            var state = StateOf(shard, player.CharacterId);
            var done = state.Jobs.Where(j => j.EndsAtMs <= NowMs).ToList();
            if (done.Count == 0)
            {
                return state.Jobs.Count == 0 ? "Aucune tâche en cours." : "Rien n'est encore terminé.";
            }

            var total = new Dictionary<uint, uint>();
            var researched = new List<string>();
            foreach (var job in done)
            {
                foreach (var output in job.Outputs)
                {
                    Grant(player, output.Item, output.Quantity);
                    total[output.Item] = total.GetValueOrDefault(output.Item) + output.Quantity;
                }

                if (job.Kind == "research" && job.ResearchId != 0 && !state.Researched.Contains(job.ResearchId))
                {
                    state.Researched.Add(job.ResearchId);
                    researched.Add(ResearchName(job.ResearchId));
                }

                state.Jobs.Remove(job);
            }

            Save(shard, player.CharacterId, state);
            var parts = total.OrderBy(p => p.Key == CrystiteId).Select(p => $"{p.Value} {NameOf(p.Key)}").ToList();
            var message = parts.Count > 0 ? "Récupéré : " + string.Join(", ", parts) + "." : string.Empty;
            if (researched.Count > 0)
            {
                message += (message.Length > 0 ? " " : string.Empty) + "Recherche terminée : " + string.Join(", ", researched) + ". Les plans sont débloqués.";
            }

            return message;
        }
    }

    public static List<string> Status(IShard shard, INetworkPlayer player)
    {
        var lines = new List<string>();
        lock (Gate)
        {
            var state = StateOf(shard, player.CharacterId);
            for (var bench = 0; bench < Workbenches; bench++)
            {
                var job = state.Jobs.FirstOrDefault(j => j.Bench == bench);
                if (job == null)
                {
                    lines.Add($"Établi {bench + 1} : libre");
                    continue;
                }

                var left = (int)Math.Ceiling((job.EndsAtMs - NowMs) / 1000.0);
                lines.Add(left <= 0
                    ? $"Établi {bench + 1} : {job.Label} - TERMINÉ, à récupérer"
                    : $"Établi {bench + 1} : {job.Label} - encore {Duration(left)}");
            }
        }

        return lines;
    }

    public static string Duration(int seconds)
    {
        var t = TimeSpan.FromSeconds(seconds);
        if (t.TotalHours >= 1)
        {
            return $"{(int)t.TotalHours} h {t.Minutes:00} min";
        }

        return t.TotalMinutes >= 1 ? $"{t.Minutes} min {t.Seconds:00} s" : $"{t.Seconds} s";
    }

    private static int FreeBench(CraftingState state)
    {
        for (var bench = 0; bench < Workbenches; bench++)
        {
            if (state.Jobs.All(j => j.Bench != bench))
            {
                return bench;
            }
        }

        return -1;
    }

    // Tells the player when a job finishes, if they're still on this shard then
    private static void ScheduleNotice(IShard shard, ulong characterId, CraftingJob job)
    {
        var delay = (ulong)Math.Max(0, job.EndsAtMs - NowMs);
        shard.Post(
            () =>
            {
                var player = shard.Clients.Values.FirstOrDefault(c => c.CharacterId == characterId);
                if (player != null)
                {
                    shard.Chat.SendToPlayer($"Imprimante moléculaire : établi {job.Bench + 1} terminé ({job.Label}). Récupère-le à n'importe quelle imprimante avec \\craft claim.", ChatChannel.Zone, player);
                }
            },
            delay);
    }

    private static string Folder(IShard shard)
    {
        var content = Path.GetFullPath(shard.Settings.ContentPath);
        var parent = Directory.GetParent(content.TrimEnd(Path.DirectorySeparatorChar))?.FullName ?? content;
        return Path.Combine(parent, "crafting");
    }

    private static CraftingState Load(IShard shard, ulong characterId)
    {
        try
        {
            var file = Path.Combine(Folder(shard), $"{characterId}.json");
            if (File.Exists(file))
            {
                return JsonSerializer.Deserialize<CraftingState>(File.ReadAllText(file)) ?? new CraftingState();
            }
        }
        catch (Exception e)
        {
            shard.Logger.Warning(e, "Crafting: could not read the jobs of character {Id}", characterId);
        }

        return new CraftingState();
    }

    private static void Save(IShard shard, ulong characterId, CraftingState state)
    {
        try
        {
            var folder = Folder(shard);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, $"{characterId}.json"), JsonSerializer.Serialize(state, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception e)
        {
            shard.Logger.Warning(e, "Crafting: could not save the jobs of character {Id}", characterId);
        }
    }
}

public class CraftingState
{
    public List<CraftingJob> Jobs { get; set; } = [];

    public List<int> Researched { get; set; } = [];
}

public class CraftingJob
{
    public int Bench { get; set; }
    public string Kind { get; set; }
    public string Label { get; set; }

    public int ResearchId { get; set; }
    public long StartedAtMs { get; set; }
    public long EndsAtMs { get; set; }
    public List<CraftingOutput> Outputs { get; set; } = [];
}

public class CraftingOutput
{
    public uint Item { get; set; }
    public uint Quantity { get; set; }
}
