using System;
using System.Collections.Generic;
using System.Linq;
using Aero.Protocol;
using AeroMessages.GSS;
using AeroMessages.GSS.Character;
using AeroMessages.GSS.Character.Command;
using AeroMessages.GSS.Character.Event;
using GameServer.Extensions;
using GameServer.Protocol;
using GameServer.Systems.Fabrication;
using Serilog;

namespace GameServer.Handlers.Gss.Character;

/// <summary>
///     The fabrication screen. A first pass to learn what the client sends: every command is logged with its raw
///     fields, the recipe list comes from the SDB, a started recipe becomes an instance kept in memory, and claiming
///     it rolls the recipe's result loot table. Ingredients aren't checked nor consumed yet, the client's actions,
///     quality and tinkering aren't simulated.
/// </summary>
public static partial class Character_BaseController
{
    private static readonly ILogger _fabricationLogger = Log.ForContext("System", "Fabrication");
    private static readonly Dictionary<ulong, List<FabricationCommonData1>> _fabricationInstances = [];
    private static uint _nextFabricationSequence = 1;

    [MessageID(GssCharacterCommand.Fabrication_FetchAllRecipes)]
    public static void FabricationFetchAllRecipes(NetworkClient client, IShard shard, IPlayer player, ulong entityId, GamePacket packet)
    {
        var recipes = FabricationRecipes.All.Select(recipe => recipe.Id).ToArray();
        _fabricationLogger.Information("Fabrication: {Player} fetched the recipes, sending {Count}", player.CharacterId, recipes.Length);
        client.NetChannels[ChannelType.ReliableGss].SendMessage(new FabricationFetchAllRecipesResponse { Recipes = recipes }, player.CharacterEntity.EntityId);
    }

    [MessageID(GssCharacterCommand.Fabrication_FetchAllInstances)]
    public static void FabricationFetchAllInstances(NetworkClient client, IShard shard, IPlayer player, ulong entityId, GamePacket packet)
    {
        var instances = InstancesOf(player);
        _fabricationLogger.Information("Fabrication: {Player} fetched the instances, sending {Count}", player.CharacterId, instances.Count);
        client.NetChannels[ChannelType.ReliableGss].SendMessage(new FabricationFetchAllInstancesResponse { Data = [.. instances] }, player.CharacterEntity.EntityId);
    }

    [MessageID(GssCharacterCommand.Fabrication_Start)]
    public static void FabricationStart(NetworkClient client, IShard shard, IPlayer player, ulong entityId, GamePacket packet)
    {
        var request = packet.Unpack<FabricationStart>();
        _fabricationLogger.Information("Fabrication: {Player} Start Unk1={Unk1} Unk2={Unk2}", player.CharacterId, request.Unk1, request.Unk2);

        // Unk1 looks like the recipe id, the client sends nothing else that could be one
        var recipe = FabricationRecipes.Get(request.Unk1);
        if (recipe == null)
        {
            _fabricationLogger.Warning("Fabrication: {Unk1} is not a known recipe", request.Unk1);
            client.NetChannels[ChannelType.ReliableGss].SendMessage(new FabricationStartResponse { Response = Empty(0, 0), Result = FabricationResult.InstanceNotFound }, player.CharacterEntity.EntityId);
            return;
        }

        var instance = Empty(_nextFabricationSequence++, recipe.Value.Id);
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        instance.ActionsLeft = recipe.Value.BaseActions;
        instance.Level = recipe.Value.BaseLevel;
        instance.Quantity = recipe.Value.BaseQuantity;
        instance.BuildTime = recipe.Value.BaseBuildTime;
        instance.StartedAt = now;
        instance.EndsAt = now + (long)(recipe.Value.BaseBuildTime * 1000f);
        InstancesOf(player).Add(instance);

        client.NetChannels[ChannelType.ReliableGss].SendMessage(new FabricationStartResponse { Response = instance, Result = FabricationResult.Success }, player.CharacterEntity.EntityId);
    }

    [MessageID(GssCharacterCommand.Fabrication_ApplyAction)]
    public static void FabricationApplyAction(NetworkClient client, IShard shard, IPlayer player, ulong entityId, GamePacket packet)
    {
        var request = packet.Unpack<FabricationApplyAction>();
        _fabricationLogger.Information("Fabrication: {Player} ApplyAction Unk1={Unk1} Unk2={Unk2} Unk3={Unk3}", player.CharacterId, request.Unk1, request.Unk2, request.Unk3);
    }

    [MessageID(GssCharacterCommand.Fabrication_GenerateResult)]
    public static void FabricationGenerateResult(NetworkClient client, IShard shard, IPlayer player, ulong entityId, GamePacket packet)
    {
        var request = packet.Unpack<FabricationGenerateResult>();
        _fabricationLogger.Information("Fabrication: {Player} GenerateResult Unk1={Unk1} Unk2={Unk2} Unk3={Unk3}", player.CharacterId, request.Unk1, request.Unk2, request.Unk3);
        client.NetChannels[ChannelType.ReliableGss].SendMessage(new FabricationGenerateResultResponse { Unk1 = 1 }, player.CharacterEntity.EntityId);
    }

    [MessageID(GssCharacterCommand.Fabrication_Finalize)]
    public static void FabricationFinalize(NetworkClient client, IShard shard, IPlayer player, ulong entityId, GamePacket packet)
    {
        var request = packet.Unpack<FabricationFinalize>();
        _fabricationLogger.Information("Fabrication: {Player} Finalize Unk1={Unk1} Unk2={Unk2}", player.CharacterId, request.Unk1, request.Unk2);
        client.NetChannels[ChannelType.ReliableGss].SendMessage(new FabricationFinalizeResponse { Finalized = 1 }, player.CharacterEntity.EntityId);
    }

    [MessageID(GssCharacterCommand.Fabrication_Claim)]
    public static void FabricationClaim(NetworkClient client, IShard shard, IPlayer player, ulong entityId, GamePacket packet)
    {
        var request = packet.Unpack<FabricationClaim>();
        _fabricationLogger.Information("Fabrication: {Player} Claim Unk1={Unk1} Unk2={Unk2}", player.CharacterId, request.Unk1, request.Unk2);

        // Unk1 may be the sequence id or the recipe id, either finds the instance
        var instances = InstancesOf(player);
        var index = instances.FindIndex(i => i.SequenceId == request.Unk1 || i.SequenceId == request.Unk2 || i.RecipeId == request.Unk1);
        if (index < 0)
        {
            client.NetChannels[ChannelType.ReliableGss].SendMessage(new FabricationClaimResponse { Response = Empty(0, 0), Success = 0 }, player.CharacterEntity.EntityId);
            return;
        }

        var instance = instances[index];
        instances.RemoveAt(index);
        var recipe = FabricationRecipes.Get(instance.RecipeId);
        if (recipe is { ResultLootTableId: > 0 } found)
        {
            var results = shard.Loot.GrantLoot(client, player, found.ResultLootTableId, (int)Math.Max(1, found.BaseLevel));
            _fabricationLogger.Information("Fabrication: {Player} claimed recipe {Recipe}, got {Items}", player.CharacterId, found.Id, string.Join(", ", results.Select(r => $"{r.SdbId}x{r.Quantity}")));
        }

        client.NetChannels[ChannelType.ReliableGss].SendMessage(new FabricationClaimResponse { Response = instance, Success = 1 }, player.CharacterEntity.EntityId);
    }

    private static List<FabricationCommonData1> InstancesOf(IPlayer player)
    {
        if (!_fabricationInstances.TryGetValue(player.CharacterId, out var list))
        {
            list = [];
            _fabricationInstances[player.CharacterId] = list;
        }

        return list;
    }

    private static FabricationCommonData1 Empty(uint sequenceId, uint recipeId) => new()
    {
        SequenceId = sequenceId,
        RecipeId = recipeId,
        ActionSet = [],
        UsedActions = [],
        Modules = [],
        IngredientMultipliers = [],
        LuaVars = [],
    };
}
