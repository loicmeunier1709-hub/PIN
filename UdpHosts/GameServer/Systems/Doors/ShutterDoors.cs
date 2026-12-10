using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AeroMessages.GSS;
using AeroMessages.GSS.Character.Event;
using GameServer.Entities.Character;
using GameServer.Entities.Deployable;
using GameServer.Protocol;

namespace GameServer.Systems.Doors;

/// <summary>
///     The shutter doors next to an authorization terminal (Copacabana's ARES buildings and others). The live servers
///     opened them from the missions' scripts, which never reached the client: here unlocking the terminal (its
///     "Authorization Terminal - Unlocked" ability, E for 2 s) takes the nearest shutter door away for a while, then
///     puts it back. The doorway keeps the client map's own collision, so while the door is open a player who walks into
///     it is moved through to the other side.
/// </summary>
public static class ShutterDoors
{
    public const uint UnlockedAbility = 39455;          // "Authorization Terminal - Unlocked"
    private const uint ShutterDoor = 3014;              // "Shutter Door"
    private const float DoorReach = 12f;
    private const ulong OpenMs = 60_000;

    // Going through the open doorway
    private const ulong PassCheckMs = 200;
    private const float PassRadius = 2.5f;              // this close to the door's middle (flat distance)
    private const float PassHeight = 3f;
    private const float PassDistance = 3.5f;            // lands this far past the door's middle
    private const ulong PassCooldownMs = 2500;          // no going straight back

    private static readonly Dictionary<ulong, ulong> _lastPass = new();   // character entity id -> time

    public static void OpenNear(IShard shard, DeployableEntity terminal)
    {
        var door = shard.Entities.Values.OfType<DeployableEntity>()
            .Where(d => d.Type == ShutterDoor && Vector3.Distance(d.Position, terminal.Position) <= DoorReach)
            .OrderBy(d => Vector3.Distance(d.Position, terminal.Position))
            .FirstOrDefault();
        if (door == null)
        {
            shard.Logger.Information("Terminal {Type} unlocked, no shutter door within {Reach} m", terminal.Type, DoorReach);
            return;
        }

        var (type, position, orientation) = (door.Type, door.Position, door.Orientation);
        shard.EntityMan.Remove(door);
        shard.Logger.Information("Terminal {Type} opened the shutter door at {Position} for {Seconds} s", terminal.Type, position, OpenMs / 1000);
        var closesAt = shard.CurrentTimeLong + OpenMs;
        shard.Post(() => WatchDoorway(shard, position, closesAt), PassCheckMs);
        shard.Post(() => shard.EntityMan.SpawnDeployable(type, position, orientation), OpenMs);
    }

    // While the door is open: whoever steps into the doorway comes out on the other side
    private static void WatchDoorway(IShard shard, Vector3 door, ulong closesAt)
    {
        var now = shard.CurrentTimeLong;
        if (now >= closesAt)
        {
            return;
        }

        foreach (var player in shard.Clients.Values.Where(p => p.CanReceiveGSS && p.CharacterEntity != null))
        {
            var me = player.CharacterEntity;
            var flat = new Vector2(door.X - me.Position.X, door.Y - me.Position.Y);
            if (flat.Length() > PassRadius || MathF.Abs(me.Position.Z - door.Z) > PassHeight || flat.Length() < 0.01f)
            {
                continue;
            }

            if (_lastPass.TryGetValue(me.EntityId, out var last) && now < last + PassCooldownMs)
            {
                continue;
            }

            _lastPass[me.EntityId] = now;
            var across = Vector2.Normalize(flat) * PassDistance;
            var destination = new Vector3(door.X + across.X, door.Y + across.Y, door.Z + 0.3f);
            MoveTo(player, me, destination);
            shard.Logger.Information("Character {Id} went through the shutter door at {Door}", me.EntityId, door);
        }

        shard.Post(() => WatchDoorway(shard, door, closesAt), PassCheckMs);
    }

    private static void MoveTo(INetworkPlayer player, CharacterEntity me, Vector3 destination)
    {
        me.SetPosition(destination);
        var effectiveTime = me.BeginTeleport(destination, false);
        var forcedMove = new ForcedMovement
        {
            Data = new ForcedMovementData
            {
                Type = 1,
                CommandId = 0,
                HaveRelativeTo = 0,
                Params1 = new ForcedMovementType1Params { Position = destination, Direction = me.AimDirection, Velocity = Vector3.Zero, Time = effectiveTime },
            },
            ShortTime = me.Shard.CurrentShortTime,
        };
        player.NetChannels[ChannelType.ReliableGss].SendMessage(forcedMove, me.EntityId);
    }
}
