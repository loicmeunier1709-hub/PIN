#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using AeroMessages.Common;
using AeroMessages.GSS.Character;
using AeroMessages.GSS.Character.Event;
using GameServer.Protocol;

namespace GameServer.Systems.Rewards;

/// <summary>
///     The game's own reward displays, for anything the server hands out outside of loot drops (those show it already):
///     the item flying to the HUD with its name and amount (SimulateLootPickup), and the reward screen at the end of an
///     activity (DisplayRewards, like the LGV races).
/// </summary>
public static class RewardHud
{
    /// <summary>The item flying to the HUD, with its icon, name and amount</summary>
    public static void Pickup(INetworkPlayer player, uint sdbId, uint quantity, SimulateLootPickup.Type type = SimulateLootPickup.Type.General)
    {
        if (player.CharacterEntity == null || quantity == 0)
        {
            return;
        }

        var message = new SimulateLootPickup
        {
            Item = new RewardInfoData { SdbId = sdbId, Quantity = (ushort)Math.Min(quantity, ushort.MaxValue) },
            RewardType = type,
            HaveLootedBy = 1,
            LootedBy = player.CharacterEntity.AeroEntityId,
        };
        player.NetChannels[ChannelType.ReliableGss].SendMessage(message, player.CharacterEntity.EntityId);
    }

    /// <summary>The reward screen: a title (dblocalization::LocalizedText), the items won and a few stats</summary>
    public static void Screen(INetworkPlayer player, uint titleTextId, IEnumerable<(uint SdbId, uint Quantity)> items, IEnumerable<(uint NameTextId, float Value)>? stats = null)
    {
        if (player.CharacterEntity == null)
        {
            return;
        }

        var message = new DisplayRewards
        {
            IndexId = 1,
            TitleTextId = titleTextId,
            EventId = 0,
            Stats = (stats ?? []).Select(s => new StatInfo { NameId = s.NameTextId, Type = StatInfo.StatType.NumericValue, Value = s.Value, StringValue = string.Empty }).ToArray(),
            Rewards1 = items.Where(i => i.Quantity > 0).Select(i => new RewardInfoData { SdbId = i.SdbId, Quantity = (ushort)Math.Min(i.Quantity, ushort.MaxValue) }).ToArray(),
            Rewards2 = [],
            ResourceTargetId = new EntityId { Backing = 0 },
            ResourceTargetType = 0,
            Experience = 0,
            ScreenType = 0,
            DisplayQuality = 0,
            Reputations = [],
        };
        player.NetChannels[ChannelType.ReliableGss].SendMessage(message, player.CharacterEntity.EntityId);
    }
}
