using System;
using System.Collections.Generic;
using System.Linq;
using GameServer.Enums;
using GameServer.StaticDB;

namespace GameServer.Systems.Crafting;

/// <summary>
///     Manufacturing, research and salvage at the molecular printer. Manufacturing a blueprint needs its research done
///     (blueprints without one are known from the start), takes its ingredients and crystite, and gives research points
///     on top of the item. Research costs crystite and research points, and needs its prerequisite researched first.
///     Salvage is instant: an unequipped item becomes electronics, crystite and research points. The live game's
///     research-point and salvage yields never were in the SDB, so those numbers are this server's own design.
/// </summary>
public static partial class CraftingService
{
    public const uint ResearchPointsId = 86154;

    /// <summary>Multiplies the SDB research times, the slowest of which take five days</summary>
    public const double ResearchTimeScale = 1.0;

    private const int MaxListed = 8;
    private static readonly uint[] Electronics = [86703, 86709, 86711, 86713];

    public static string ResearchName(int id) => CraftingData.Research.TryGetValue(id, out var plan) ? plan.Name : $"recherche {id}";

    public static List<string> SearchPlans(IShard shard, INetworkPlayer player, string text)
    {
        var query = CraftingData.Normalize(text);
        var state = StateOf(shard, player.CharacterId);
        var found = CraftingData.Manufacturing.Values
            .Where(plan => CraftingData.Normalize(plan.Name).Contains(query))
            .OrderByDescending(plan => plan.Live)
            .ThenByDescending(plan => IsKnown(state, plan))
            .ThenBy(plan => plan.Level)
            .ToList();

        var lines = new List<string>();
        if (found.Count == 0)
        {
            lines.Add($"Aucun plan ne contient « {text} ».");
            return lines;
        }

        lines.Add($"{found.Count} plan(s) pour « {text} »" + (found.Count > MaxListed ? $", les {MaxListed} premiers :" : " :"));
        foreach (var plan in found.Take(MaxListed))
        {
            var status = IsKnown(state, plan) ? "connu" : $"à rechercher (#{plan.Research})";
            lines.Add($"  #{plan.Id} {plan.Name} (niv {plan.Level}) - {Duration(Math.Max(1, plan.Time))} - {status}");
        }

        lines.Add("Détails : \\craft info <#>   Fabriquer : \\craft build <#> [nombre]");
        return lines;
    }

    public static List<string> PlanInfo(IShard shard, INetworkPlayer player, int id)
    {
        var lines = new List<string>();
        if (!CraftingData.Manufacturing.TryGetValue(id, out var plan))
        {
            lines.Add($"Plan #{id} inconnu.");
            return lines;
        }

        var state = StateOf(shard, player.CharacterId);
        lines.Add($"#{plan.Id} {plan.Name} (niv {plan.Level}) x{Math.Max(1, plan.Quantity)} - {Duration(Math.Max(1, plan.Time))}");
        foreach (var input in plan.Inputs)
        {
            var owned = player.Inventory.GetItemCount(input.Item);
            lines.Add($"  {input.Quantity} {NameOf(input.Item)} (tu as {owned}){(owned >= input.Quantity ? string.Empty : " - MANQUE")}");
        }

        lines.Add(IsKnown(state, plan)
            ? "Plan connu : \\craft build " + plan.Id
            : $"Plan à rechercher d'abord : \\craft research {plan.Research} ({ResearchName(plan.Research)})");
        return lines;
    }

    public static string StartBuild(IShard shard, INetworkPlayer player, int id, uint count)
    {
        lock (Gate)
        {
            if (!CraftingData.Manufacturing.TryGetValue(id, out var plan))
            {
                return $"Plan #{id} inconnu.";
            }

            var state = StateOf(shard, player.CharacterId);
            if (!IsKnown(state, plan))
            {
                return $"Tu ne connais pas encore ce plan. Recherche d'abord : \\craft research {plan.Research} ({ResearchName(plan.Research)}).";
            }

            var bench = FreeBench(state);
            if (bench < 0)
            {
                return $"Tes {Workbenches} établis sont occupés. Récupère ce qui est terminé avec \\craft claim, ou attends qu'une tâche finisse.";
            }

            var missing = plan.Inputs
                .Where(input => player.Inventory.GetItemCount(input.Item) < input.Quantity * count)
                .Select(input => $"{(input.Quantity * count) - player.Inventory.GetItemCount(input.Item)} {NameOf(input.Item)}")
                .ToList();
            if (missing.Count > 0)
            {
                return "Il te manque : " + string.Join(", ", missing) + ".";
            }

            foreach (var input in plan.Inputs)
            {
                if (!Consume(player, input.Item, input.Quantity * count))
                {
                    shard.Logger.Warning("Crafting: could not take {Quantity} of {Item} from {Player} for blueprint {Id}", input.Quantity * count, input.Item, player.CharacterId, id);
                    return $"Impossible de retirer {NameOf(input.Item)} de ton inventaire.";
                }
            }

            var crystite = plan.Inputs.Where(input => input.Item == CrystiteId).Sum(input => (long)input.Quantity) * count;
            var points = (uint)Math.Max(1, crystite / 2);
            var seconds = Math.Max(5, plan.Time * (int)count);
            var job = new CraftingJob
            {
                Bench = bench,
                Kind = "build",
                Label = $"Fabrication : {count} x {plan.Name}",
                StartedAtMs = NowMs,
                EndsAtMs = NowMs + (seconds * 1000L),
                Outputs =
                [
                    new CraftingOutput { Item = plan.Output, Quantity = Math.Max(1, plan.Quantity) * count },
                    new CraftingOutput { Item = ResearchPointsId, Quantity = points },
                ],
            };
            state.Jobs.Add(job);
            Save(shard, player.CharacterId, state);
            ScheduleNotice(shard, player.CharacterId, job);
            return $"Établi {bench + 1} : fabrication de {count} x {plan.Name} lancée, prête dans {Duration(seconds)}.";
        }
    }

    public static List<string> SearchResearch(IShard shard, INetworkPlayer player, string text)
    {
        var query = CraftingData.Normalize(text);
        var state = StateOf(shard, player.CharacterId);
        var found = CraftingData.Research.Values
            .Where(plan => CraftingData.UnlockedBy[plan.Id].Any(m => CraftingData.Normalize(m.Name).Contains(query)))
            .OrderBy(plan => state.Researched.Contains(plan.Id))
            .ThenByDescending(plan => plan.Prerequisite == 0 || state.Researched.Contains(plan.Prerequisite))
            .ThenBy(plan => plan.Crystite)
            .ToList();

        var lines = new List<string>();
        if (found.Count == 0)
        {
            lines.Add($"Aucune recherche ne débloque « {text} ».");
            return lines;
        }

        lines.Add($"{found.Count} recherche(s) pour « {text} »" + (found.Count > MaxListed ? $", les {MaxListed} premières :" : " :"));
        foreach (var plan in found.Take(MaxListed))
        {
            lines.Add($"  #{plan.Id} {plan.Name} - {plan.Crystite} crystite, {plan.Points} points de recherche, {Duration(ResearchSeconds(plan))} - {ResearchStatus(state, plan)}");
        }

        lines.Add("Lancer : \\craft research <#>");
        return lines;
    }

    public static string StartResearch(IShard shard, INetworkPlayer player, int id)
    {
        lock (Gate)
        {
            if (!CraftingData.Research.TryGetValue(id, out var plan))
            {
                return $"Recherche #{id} inconnue.";
            }

            var state = StateOf(shard, player.CharacterId);
            if (state.Researched.Contains(id))
            {
                return "Cette recherche est déjà faite.";
            }

            if (state.Jobs.Any(job => job.ResearchId == id))
            {
                return "Cette recherche est déjà en cours.";
            }

            if (plan.Prerequisite != 0 && !state.Researched.Contains(plan.Prerequisite))
            {
                return $"Il faut d'abord la recherche #{plan.Prerequisite} ({ResearchName(plan.Prerequisite)}).";
            }

            var bench = FreeBench(state);
            if (bench < 0)
            {
                return $"Tes {Workbenches} établis sont occupés. Récupère ce qui est terminé avec \\craft claim, ou attends qu'une tâche finisse.";
            }

            var crystite = player.Inventory.GetResourceQuantity(CrystiteId);
            var points = player.Inventory.GetResourceQuantity(ResearchPointsId);
            if (crystite < plan.Crystite || points < plan.Points)
            {
                return $"Il faut {plan.Crystite} crystite et {plan.Points} points de recherche (tu as {crystite} crystite et {points} points). Les points se gagnent en fabriquant et en recyclant (\\craft salvage).";
            }

            if ((plan.Crystite > 0 && !player.Inventory.ConsumeResource(CrystiteId, plan.Crystite))
                || (plan.Points > 0 && !player.Inventory.ConsumeResource(ResearchPointsId, plan.Points)))
            {
                return "Impossible de retirer le coût de ton inventaire.";
            }

            var seconds = ResearchSeconds(plan);
            var job = new CraftingJob
            {
                Bench = bench,
                Kind = "research",
                ResearchId = id,
                Label = $"Recherche : {plan.Name}",
                StartedAtMs = NowMs,
                EndsAtMs = NowMs + (seconds * 1000L),
            };
            state.Jobs.Add(job);
            Save(shard, player.CharacterId, state);
            ScheduleNotice(shard, player.CharacterId, job);
            return $"Établi {bench + 1} : recherche « {plan.Name} » lancée, terminée dans {Duration(seconds)}.";
        }
    }

    public static List<string> SalvageList(INetworkPlayer player)
    {
        var lines = new List<string>();
        var items = player.Inventory.GetUnequippedItemSdbIds()
            .GroupBy(item => item)
            .Select(group => (Item: group.Key, Count: group.Count()))
            .OrderByDescending(entry => CraftingData.ItemLevel(entry.Item))
            .ToList();
        if (items.Count == 0)
        {
            lines.Add("Rien à recycler : seuls les objets non équipés peuvent l'être.");
            return lines;
        }

        lines.Add("Objets recyclables (non équipés) :");
        foreach (var (item, count) in items.Take(15))
        {
            lines.Add($"  {item} {NameOf(item)} (niv {CraftingData.ItemLevel(item)}) x{count}");
        }

        if (items.Count > 15)
        {
            lines.Add($"  ... et {items.Count - 15} autres");
        }

        lines.Add("Recycler : \\craft salvage <numéro> [nombre]");
        return lines;
    }

    public static string Salvage(IShard shard, INetworkPlayer player, uint item, uint count)
    {
        lock (Gate)
        {
            var root = SDBInterface.GetRootItem(item);
            if (root == null || ((ItemFlags)root.Flags).HasFlag(ItemFlags.Resource))
            {
                return "Seuls les objets (armes, modules, équipements) se recyclent, pas les ressources.";
            }

            var owned = (uint)player.Inventory.GetUnequippedItemSdbIds().Count(sdbId => sdbId == item);
            if (owned < count)
            {
                return owned == 0 ? $"Tu n'as pas de {NameOf(item)} non équipé." : $"Tu n'as que {owned} {NameOf(item)} non équipé(s).";
            }

            uint done = 0;
            for (; done < count; done++)
            {
                if (!player.Inventory.ConsumeItem(item))
                {
                    break;
                }
            }

            if (done == 0)
            {
                return "Impossible de retirer l'objet de ton inventaire.";
            }

            var level = Math.Max(1, CraftingData.ItemLevel(item));

            // The live game's salvage: the item's own dbitems::SalvageRewards loot table, rolled at its level and rarity
            var table = CraftingData.SalvageTable(root.SalvageRewards);
            if (table != 0)
            {
                var got = new Dictionary<uint, uint>();
                for (var i = 0; i < done; i++)
                {
                    foreach (var result in shard.Loot.GrantLoot(player, player, table, level, root.Quality))
                    {
                        got[result.SdbId] = got.GetValueOrDefault(result.SdbId) + result.Quantity;
                    }
                }

                if (got.Count > 0)
                {
                    shard.Logger.Information("Crafting: {Player} salvaged {Count} x {Item} with table {Table}", player.CharacterId, done, item, table);
                    return $"Recyclé {done} x {NameOf(item)} : " + string.Join(", ", got.Select(g => $"{g.Value} {NameOf(g.Key)}"));
                }
            }

            var tier = level < 15 ? 0 : level < 25 ? 1 : level < 35 ? 2 : 3;
            var electronics = (uint)(1 + (level / 10)) * done;
            var points = (uint)(25 * level) * done;
            var crystite = (uint)(5 * level) * done;
            player.Inventory.AddResource(Electronics[tier], electronics);
            player.Inventory.AddResource(ResearchPointsId, points);
            player.Inventory.AddResource(CrystiteId, crystite);
            shard.Logger.Information("Crafting: {Player} salvaged {Count} x {Item}", player.CharacterId, done, item);
            return $"Recyclé {done} x {NameOf(item)} : {electronics} {NameOf(Electronics[tier])}, {points} points de recherche, {crystite} crystite.";
        }
    }

    private static bool IsKnown(CraftingState state, ManufacturingPlan plan) => plan.Research == 0 || state.Researched.Contains(plan.Research);

    private static int ResearchSeconds(ResearchPlan plan) => Math.Max(5, (int)(plan.Time * ResearchTimeScale));

    private static string ResearchStatus(CraftingState state, ResearchPlan plan)
    {
        if (state.Researched.Contains(plan.Id))
        {
            return "faite";
        }

        return plan.Prerequisite == 0 || state.Researched.Contains(plan.Prerequisite)
            ? "disponible"
            : $"après #{plan.Prerequisite}";
    }

    private static void Grant(INetworkPlayer player, uint item, uint quantity)
    {
        var root = SDBInterface.GetRootItem(item);
        if (root == null || ((ItemFlags)root.Flags).HasFlag(ItemFlags.Resource))
        {
            player.Inventory.AddResource(item, quantity);
            return;
        }

        for (var i = 0; i < quantity; i++)
        {
            player.Inventory.CreateItem(item);
        }
    }

    private static bool Consume(INetworkPlayer player, uint item, uint quantity)
    {
        if (quantity == 0)
        {
            return true;
        }

        var root = SDBInterface.GetRootItem(item);
        if (root == null || ((ItemFlags)root.Flags).HasFlag(ItemFlags.Resource))
        {
            return player.Inventory.ConsumeResource(item, quantity);
        }

        for (var i = 0; i < quantity; i++)
        {
            if (!player.Inventory.ConsumeItem(item))
            {
                return false;
            }
        }

        return true;
    }
}
