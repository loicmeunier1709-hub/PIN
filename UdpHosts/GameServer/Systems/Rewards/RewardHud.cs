#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using AeroMessages.Common;
using AeroMessages.GSS.Character;
using AeroMessages.GSS.Character.Event;
using AeroMessages.GSS.Generic;
using GameServer.Protocol;

namespace GameServer.Systems.Rewards;

/// <summary>
///     The game's own reward displays, for anything the server hands out outside of loot drops (those show it already):
///     the item flying to the HUD with its name and amount (SimulateLootPickup), and the reward screen at the end of an
///     activity (DisplayRewards, like the LGV races; screen type 2 is the mission one), and the banner in the middle of
///     the screen (DisplayUiNotification, e.g. "Mission Complete").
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

    /// <summary>The banner in the middle of the screen with a game text (dblocalization::LocalizedText)</summary>
    public static void Banner(IShard shard, INetworkPlayer player, uint textId, uint seconds = 5)
    {
        if (player.CharacterEntity == null)
        {
            return;
        }

        var message = new DisplayUiNotification { LocalizedTextId = textId, Duration = seconds, Arguments = [], Banner = DisplayUiNotification.BannerType.Normal };
        player.NetChannels[ChannelType.ReliableGss].SendMessage(message, shard.InstanceId);   // a shard message, not a character one
    }

    /// <summary>The reward screen: a title (dblocalization::LocalizedText), the items won and a few stats</summary>
    public static void Screen(INetworkPlayer player, uint titleTextId, IEnumerable<(uint SdbId, uint Quantity)> items, IEnumerable<(uint NameTextId, float Value)>? stats = null, byte screenType = 0, uint experience = 0)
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
            Experience = experience,
            ScreenType = screenType,
            DisplayQuality = 0,
            Reputations = [],
        };
        player.NetChannels[ChannelType.ReliableGss].SendMessage(message, player.CharacterEntity.EntityId);
    }
}
