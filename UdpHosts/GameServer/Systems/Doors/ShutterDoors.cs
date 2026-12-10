using System.Linq;
using System.Numerics;
using GameServer.Entities.Deployable;

namespace GameServer.Systems.Doors;

/// <summary>
///     The shutter doors next to an authorization terminal (Copacabana's ARES buildings and others). The live servers
///     opened them from the missions' scripts, which never reached the client: here unlocking the terminal (its
///     "Authorization Terminal - Unlocked" ability, E for 2 s) takes the nearest shutter door away for a while, then
///     puts it back.
/// </summary>
public static class ShutterDoors
{
    public const uint UnlockedAbility = 39455;          // "Authorization Terminal - Unlocked"
    private const uint ShutterDoor = 3014;              // "Shutter Door"
    private const float DoorReach = 12f;
    private const ulong OpenMs = 60_000;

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
        shard.Post(() => shard.EntityMan.SpawnDeployable(type, position, orientation), OpenMs);
    }
}
