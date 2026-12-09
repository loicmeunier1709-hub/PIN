using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using GameServer.Enums;
using GameServer.StaticDB;

namespace GameServer.Systems.Crafting;

/// <summary>
///     The printer window (the Printer component added to the client's gui) talks to the server through hidden chat:
///     it sends <c>\craft ui ...</c> commands, and the answers come back as JSON on a chat channel the stock chat
///     doesn't display, cut in pieces that start with <see cref="UiPrefix"/> so the window can put them back together.
/// </summary>
public static partial class CraftingService
{
    public const string UiPrefix = "#PRN#";
    public const uint WorkbenchTerminalType = 3;
    private const ChatChannel UiChannel = ChatChannel.Debug;
    private const int UiChunk = 150;
    private const int UiListSize = 30;

    private static readonly HashSet<ulong> UiSeen = [];
    private static readonly JsonSerializerOptions UiJson = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static int _uiSequence;

    /// <summary>Called when a player uses a printer: opens the window, or tells how to craft without it</summary>
    public static void OpenWindow(IShard shard, INetworkPlayer player)
    {
        if (player == null)
        {
            return;
        }

        SendUi(shard, player, new { r = "open" });

        // The window gets its first content without asking, so it shows something even if its own requests are lost
        SendUi(shard, player, UiState(shard, player));
        SendUi(shard, player, UiRefine(player));
    }

    public static void HandleUi(IShard shard, INetworkPlayer player, string[] args)
    {
        lock (UiSeen)
        {
            UiSeen.Add(player.CharacterId);
        }

        var request = args.Length > 0 ? args[0].ToLowerInvariant() : "state";
        var rest = string.Join(' ', args.Skip(1));
        switch (request)
        {
            case "state":
                SendUi(shard, player, UiState(shard, player));
                break;
            case "refine":
                SendUi(shard, player, UiRefine(player));
                break;
            case "plans":
                SendUi(shard, player, UiPlans(shard, player, rest));
                break;
            case "plan":
                SendUi(shard, player, UiPlan(shard, player, ParseInt(args, 1)));
                break;
            case "research":
                SendUi(shard, player, UiResearch(shard, player, rest));
                break;
            case "salvage":
                SendUi(shard, player, UiSalvage(player));
                break;
            case "do":
                var text = UiAction(shard, player, args.Skip(1).ToArray());
                SendUi(shard, player, new { r = "done", text, state = UiState(shard, player) });
                break;
        }
    }

    private static string UiAction(IShard shard, INetworkPlayer player, string[] args)
    {
        var action = args.Length > 0 ? args[0].ToLowerInvariant() : string.Empty;
        if (action != "salvage" && NearestPrinter(shard, player.CharacterEntity.Position) == null)
        {
            return $"Il faut être à moins de {PrinterRange:0} m d'une imprimante moléculaire.";
        }

        var count = (uint)Math.Clamp(ParseInt(args, 2), 1, 100);
        switch (action)
        {
            case "refine":
                var recipe = Refining.FirstOrDefault(r => args.Length > 1 && r.Key == args[1]);
                return recipe == null ? "Ressource inconnue." : StartRefine(shard, player, recipe, args.Length > 2 ? count : null);
            case "build":
                return StartBuild(shard, player, ParseInt(args, 1), count);
            case "research":
                return StartResearch(shard, player, ParseInt(args, 1));
            case "salvage":
                return Salvage(shard, player, (uint)Math.Max(0, ParseInt(args, 1)), count);
            case "claim":
                return Claim(shard, player);
            default:
                return "Action inconnue.";
        }
    }

    private static object UiState(IShard shard, INetworkPlayer player)
    {
        lock (Gate)
        {
            var state = StateOf(shard, player.CharacterId);
            var benches = Enumerable.Range(0, Workbenches).Select(bench =>
            {
                var job = state.Jobs.FirstOrDefault(j => j.Bench == bench);
                return job == null
                    ? new { bench = bench + 1, label = string.Empty, left = -1L, total = 0L }
                    : new { bench = bench + 1, label = job.Label, left = Math.Max(0, (job.EndsAtMs - NowMs) / 1000), total = (job.EndsAtMs - job.StartedAtMs) / 1000 };
            }).ToList();
            return new
            {
                r = "state",
                benches,
                crystite = player.Inventory.GetResourceQuantity(CrystiteId),
                points = player.Inventory.GetResourceQuantity(ResearchPointsId),
            };
        }
    }

    private static object UiRefine(INetworkPlayer player)
    {
        var list = Refining.Select(r => new
        {
            key = r.Key,
            input = NameOf(r.Input),
            owned = player.Inventory.GetResourceQuantity(r.Input),
            output = NameOf(r.Output),
            ratio = r.InputPerOutput,
            makes = player.Inventory.GetResourceQuantity(r.Input) / r.InputPerOutput,
        }).ToList();
        return new { r = "refine", list };
    }

    private static object UiPlans(IShard shard, INetworkPlayer player, string text)
    {
        var state = StateOf(shard, player.CharacterId);
        var query = CraftingData.Normalize(text);
        var plans = CraftingData.Manufacturing.Values
            .Where(plan => query.Length == 0 ? IsKnown(state, plan) : CraftingData.Normalize(plan.Name).Contains(query))
            .OrderByDescending(plan => IsKnown(state, plan))
            .ThenByDescending(plan => plan.Live)
            .ThenBy(plan => plan.Level)
            .Take(UiListSize)
            .Select(plan => new { id = plan.Id, name = plan.Name, level = plan.Level, time = plan.Time, known = IsKnown(state, plan) })
            .ToList();
        return new { r = "plans", list = plans };
    }

    private static object UiPlan(IShard shard, INetworkPlayer player, int id)
    {
        if (!CraftingData.Manufacturing.TryGetValue(id, out var plan))
        {
            return new { r = "msg", text = $"Plan #{id} inconnu." };
        }

        var state = StateOf(shard, player.CharacterId);
        return new
        {
            r = "plan",
            id = plan.Id,
            name = plan.Name,
            level = plan.Level,
            time = plan.Time,
            quantity = Math.Max(1, plan.Quantity),
            known = IsKnown(state, plan),
            research = plan.Research,
            researchName = plan.Research == 0 ? string.Empty : ResearchName(plan.Research),
            inputs = plan.Inputs.Select(input => new { name = NameOf(input.Item), need = input.Quantity, have = player.Inventory.GetItemCount(input.Item) }).ToList(),
        };
    }

    private static object UiResearch(IShard shard, INetworkPlayer player, string text)
    {
        var state = StateOf(shard, player.CharacterId);
        var query = CraftingData.Normalize(text);
        var list = CraftingData.Research.Values
            .Where(plan => query.Length == 0
                ? !state.Researched.Contains(plan.Id) && (plan.Prerequisite == 0 || state.Researched.Contains(plan.Prerequisite))
                : CraftingData.UnlockedBy[plan.Id].Any(m => CraftingData.Normalize(m.Name).Contains(query)))
            .OrderBy(plan => state.Researched.Contains(plan.Id))
            .ThenBy(plan => plan.Crystite)
            .Take(UiListSize)
            .Select(plan => new { id = plan.Id, name = plan.Name, crystite = plan.Crystite, points = plan.Points, time = ResearchSeconds(plan), status = ResearchStatus(state, plan) })
            .ToList();
        return new { r = "research", list };
    }

    private static object UiSalvage(INetworkPlayer player)
    {
        var list = player.Inventory.GetUnequippedItemSdbIds()
            .Where(item => SDBInterface.GetRootItem(item) is { } root && !((ItemFlags)root.Flags).HasFlag(ItemFlags.Resource))
            .GroupBy(item => item)
            .Select(group => new { item = group.Key, name = NameOf(group.Key), level = CraftingData.ItemLevel(group.Key), count = group.Count() })
            .OrderByDescending(entry => entry.level)
            .Take(UiListSize)
            .ToList();
        return new { r = "salvage", list };
    }

    private static int ParseInt(string[] args, int index)
    {
        return args.Length > index && int.TryParse(args[index].TrimStart('#'), out var value) ? value : 0;
    }

    /// <summary>Sends a JSON payload to the client components through the hidden chat channel</summary>
    public static void SendUi(IShard shard, INetworkPlayer player, object payload)
    {
        var json = JsonSerializer.Serialize(payload, UiJson);
        var sequence = System.Threading.Interlocked.Increment(ref _uiSequence) % 100000;
        var pieces = (json.Length + UiChunk - 1) / UiChunk;
        for (var i = 0; i < pieces; i++)
        {
            var chunk = json.Substring(i * UiChunk, Math.Min(UiChunk, json.Length - (i * UiChunk)));
            shard.Chat.SendToPlayerReliable($"{UiPrefix}{sequence}|{i + 1}|{pieces}|{chunk}", UiChannel, player);
        }
    }
}
