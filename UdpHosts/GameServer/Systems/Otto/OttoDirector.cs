#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using GameServer.Entities.Character;
using GameServer.Enums;
using GameServer.Systems.Crafting;
using Serilog;

namespace GameServer.Systems.Otto;

/// <summary>
///     Otto, the activity director: now and then it starts a small event near a player in the open world, so the map
///     doesn't wait for the player to find something to do. Two kinds for now:
///     an ambush (a pack of the area's creatures comes for the player) and an ally in distress (an Accord soldier
///     fighting a pack, to help). The creatures are the ones of the nearest spawn region, at the player's level.
///     Clearing an event pays some Crystite to everyone who stayed close. The live game's Otto was server side only,
///     so the kinds, timings and rewards here are this server's own design.
/// </summary>
public sealed class OttoDirector
{
    public static bool Enabled = true;

    private const ulong _tickIntervalMs = 1000;
    private const ulong _firstEventMinMs = 90_000;      // after joining the zone
    private const ulong _firstEventMaxMs = 180_000;
    private const ulong _nextEventMinMs = 240_000;      // between two events of one player
    private const ulong _nextEventMaxMs = 480_000;
    private const double _startChance = 0.5;            // when the time comes, else it tries again a minute later
    private const ulong _retryMs = 60_000;
    private const ulong _eventLifetimeMs = 240_000;
    private const float _abandonDistance = 300f;
    private const float _rewardRange = 80f;
    private const float _busyRange = 150f;              // no second event close to a running one
    private const uint CrystiteId = 10;

    // Accord soldiers for the ally in distress
    private static readonly uint[] _allies = [1436, 1462, 1463, 290, 288];

    // Towns and outposts (where the Supply Officers stand): no event starts this close, and no creature appears there
    private const float _townRadius = 180f;
    private static readonly Dictionary<uint, Vector2[]> _towns = new()
    {
        [448] = [new(-369, -455), new(-327, 726), new(-1737, 1331), new(-1522, 424), new(-1140, -69), new(-1087, -910), new(-303, -850), new(689, -1499), new(160, -1865), new(-919, -1604), new(160, 250)],
        [1030] = [new(463, -1000), new(710, 408), new(-166, 1227), new(-915, 1046), new(-1404, 15), new(-466, -278)],
        [162] = [new(764, -269), new(1279, 477), new(531, 669), new(7, 799), new(-1112, 282), new(-1155, 284)],
    };

    // When no spawn region is near: Aranhas, spitters and workers
    private static readonly uint[] _fallbackMonsters = [2342, 2343, 2345];

    private readonly Shard _shard;
    private readonly ILogger _logger;
    private readonly Random _random = new();
    private readonly Dictionary<ulong, ulong> _nextEventAt = new();   // character id -> time
    private readonly List<OttoEvent> _events = [];
    private ulong _lastTick;

    public OttoDirector(Shard shard)
    {
        _shard = shard;
        _logger = shard.Logger.ForContext<OttoDirector>();
    }

    public int Started { get; private set; }

    public int Cleared { get; private set; }

    public IReadOnlyList<OttoEvent> Events => _events;

    public void Tick(double deltaTime, ulong currentTime, CancellationToken ct)
    {
        if (currentTime == 0 || currentTime < _lastTick + _tickIntervalMs || !global::GameServer.Data.Zone.OpenWorldZones.Contains(_shard.ZoneId))
        {
            return;
        }

        _lastTick = currentTime;
        foreach (var evt in _events.ToList())
        {
            Update(evt, currentTime);
        }

        if (!Enabled)
        {
            return;
        }

        foreach (var player in Players())
        {
            var character = player.CharacterEntity;
            if (!_nextEventAt.TryGetValue(character.EntityId, out var at))
            {
                _nextEventAt[character.EntityId] = currentTime + RandomMs(_firstEventMinMs, _firstEventMaxMs);
                continue;
            }

            if (currentTime < at)
            {
                continue;
            }

            if (!character.IsAlive || character.IsAttached || InTown(character.Position, _townRadius) || _events.Any(e => Vector3.Distance(e.Center, character.Position) < _busyRange)
                || _random.NextDouble() > _startChance)
            {
                _nextEventAt[character.EntityId] = currentTime + _retryMs;
                continue;
            }

            var started = _random.NextDouble() < 0.5 ? StartAmbush(player, currentTime) : StartRescue(player, currentTime);
            _nextEventAt[character.EntityId] = currentTime + (started ? RandomMs(_nextEventMinMs, _nextEventMaxMs) : _retryMs);
        }

        // Forget the players that left
        var here = Players().Select(p => p.CharacterEntity.EntityId).ToHashSet();
        foreach (var gone in _nextEventAt.Keys.Where(id => !here.Contains(id)).ToList())
        {
            _nextEventAt.Remove(gone);
        }
    }

    /// <summary>Starts an event at once near the player (the otto command)</summary>
    public string Force(INetworkPlayer player, string kind)
    {
        var now = _shard.CurrentTimeLong;
        var started = kind is "allie" or "allié" or "rescue" or "secours" ? StartRescue(player, now) : StartAmbush(player, now);
        return started ? "Otto lance un événement près de toi." : "Otto n'a pas trouvé de place pour un événement ici : tu es en ville, ou il n'y a pas de sol praticable autour.";
    }

    public void StopAll()
    {
        foreach (var evt in _events.ToList())
        {
            End(evt, false, null);
        }
    }

    private bool InTown(Vector3 position, float radius)
        => _towns.TryGetValue(_shard.ZoneId, out var towns) && towns.Any(t => Vector2.Distance(t, new Vector2(position.X, position.Y)) < radius);

    // A spot for an event creature, never inside a town
    private Vector3? Spot(Vector3 center, float min, float max, float angle, float radius)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            if (OttoPlacement.SpotAround(_shard, _random, center, min, max, angle + (attempt * 2.1f), radius) is { } spot && !InTown(spot, _townRadius - 30f))
            {
                return spot;
            }
        }

        return null;
    }

    private IEnumerable<INetworkPlayer> Players() => _shard.Clients.Values.Where(p => p.CanReceiveGSS && p.CharacterEntity != null);

    private ulong RandomMs(ulong min, ulong max) => min + (ulong)(_random.NextDouble() * (max - min));

    // An ambush: a pack of the area comes for the player from one side
    private bool StartAmbush(INetworkPlayer player, ulong now)
    {
        var me = player.CharacterEntity;
        var (monsters, level) = AreaMonsters(me);
        var count = 3 + _random.Next(0, 3) + Math.Max(0, Players().Count(p => Vector3.Distance(p.CharacterEntity.Position, me.Position) < 60f) - 1);
        var side = (float)(_random.NextDouble() * MathF.Tau);
        var evt = new OttoEvent(OttoEventKind.Ambush, me.Position, now);
        for (var i = 0; i < count; i++)
        {
            var monster = monsters[_random.Next(monsters.Length)];
            if (Spot(me.Position, 35f, 50f, side, BodySize.ForMonster(monster).Radius) is not { } spot)
            {
                continue;
            }

            var npc = _shard.EntityMan.SpawnCharacter(monster, spot, level: level);
            if (npc == null)
            {
                continue;
            }

            evt.Hostiles.Add(npc);
            npc.NpcMovement?.Brain.Threat.Add(me.EntityId, 100f);
            _shard.AI.SetHome(npc, me.Position);
            _shard.AI.MoveTo(npc, me.Position);
        }

        if (evt.Hostiles.Count == 0)
        {
            return false;
        }

        _events.Add(evt);
        Started++;
        Tell(player, $"[Otto] Embuscade ! Des créatures arrivent {Direction(me.Position, evt.Hostiles[0].Position)}.");
        _logger.Information("Otto: ambush of {Count} at level {Level} on {Player}", evt.Hostiles.Count, level, me.EntityId);
        return true;
    }

    // An ally in distress: an Accord soldier fighting a pack, somewhere the player can see it
    private bool StartRescue(INetworkPlayer player, ulong now)
    {
        var me = player.CharacterEntity;
        var (monsters, level) = AreaMonsters(me);
        var allyMonster = _allies[_random.Next(_allies.Length)];
        var side = (float)(_random.NextDouble() * MathF.Tau);
        if (Spot(me.Position, 50f, 80f, side, BodySize.ForMonster(allyMonster).Radius) is not { } place)
        {
            return false;
        }

        var ally = _shard.EntityMan.SpawnCharacter(allyMonster, place, level: level);
        if (ally == null)
        {
            return false;
        }

        // Holds on long enough for the player to get there
        ally.FightsNpcs = true;
        ally.SetMaxHealth((int)(ally.MaxHealth.Value * 4), true);
        _shard.AI.SetHome(ally, place);

        var evt = new OttoEvent(OttoEventKind.Rescue, place, now) { Ally = ally };
        var count = 3 + _random.Next(0, 2);
        for (var i = 0; i < count; i++)
        {
            var monster = monsters[_random.Next(monsters.Length)];
            if (Spot(place, 12f, 20f, side + MathF.PI + ((i - 1) * 0.5f), BodySize.ForMonster(monster).Radius) is not { } spot)
            {
                continue;
            }

            var npc = _shard.EntityMan.SpawnCharacter(monster, spot, level: level);
            if (npc == null)
            {
                continue;
            }

            npc.FightsNpcs = true;
            evt.Hostiles.Add(npc);
            npc.NpcMovement?.Brain.Threat.Add(ally.EntityId, 100f);
            _shard.AI.SetHome(npc, place);
            _shard.AI.MoveTo(npc, place);
        }

        if (evt.Hostiles.Count == 0)
        {
            _shard.EntityMan.Remove(ally);
            return false;
        }

        _events.Add(evt);
        Started++;
        Tell(player, $"[Otto] Un soldat de l'Accord est attaqué {Direction(me.Position, place)}, à {Vector3.Distance(me.Position, place):0} m. Va l'aider !");
        _logger.Information("Otto: rescue with {Count} hostiles at level {Level} near {Player}", evt.Hostiles.Count, level, me.EntityId);
        return true;
    }

    private void Update(OttoEvent evt, ulong now)
    {
        evt.Hostiles.RemoveAll(n => !n.IsAlive || !_shard.Entities.ContainsKey(n.EntityId));
        var players = Players().Where(p => Vector3.Distance(p.CharacterEntity.Position, evt.Center) <= _abandonDistance).ToList();

        if (evt.Kind == OttoEventKind.Rescue && (evt.Ally == null || !evt.Ally.IsAlive || !_shard.Entities.ContainsKey(evt.Ally.EntityId)))
        {
            foreach (var player in players)
            {
                Tell(player, "[Otto] Le soldat de l'Accord est tombé.");
            }

            End(evt, false, null);
            return;
        }

        if (evt.Hostiles.Count == 0)
        {
            End(evt, true, players);
            return;
        }

        if (players.Count == 0 || now - evt.Start > _eventLifetimeMs)
        {
            End(evt, false, null);
            return;
        }

        SendMarkers(evt, players);
    }

    // A point on the map where to go (the client component that shows Crash Down's markers), sent when it moved
    private void SendMarkers(OttoEvent evt, List<INetworkPlayer> players)
    {
        var (label, at) = evt.Kind == OttoEventKind.Rescue && evt.Ally != null
            ? ("Soldat de l'Accord attaqué", evt.Ally.Position)
            : ("Embuscade", evt.Hostiles[0].Position);
        var key = $"{label}|{MathF.Round(at.X / 5f)}|{MathF.Round(at.Y / 5f)}";
        foreach (var player in players)
        {
            if (evt.MarkersSent.TryGetValue(player.CharacterEntity.EntityId, out var sent) && sent == key)
            {
                continue;
            }

            evt.MarkersSent[player.CharacterEntity.EntityId] = key;
            CraftingService.SendUi(_shard, player, new { r = "markers", list = new[] { new { label, x = MathF.Round(at.X, 1), y = MathF.Round(at.Y, 1), z = MathF.Round(at.Z, 1) } } });
        }
    }

    private void End(OttoEvent evt, bool cleared, List<INetworkPlayer>? players)
    {
        _events.Remove(evt);

        // Takes the point off the map
        foreach (var player in Players().Where(p => evt.MarkersSent.ContainsKey(p.CharacterEntity.EntityId)))
        {
            CraftingService.SendUi(_shard, player, new { r = "markers", list = Array.Empty<object>() });
        }

        foreach (var npc in evt.Hostiles.Where(n => _shard.Entities.ContainsKey(n.EntityId)))
        {
            _shard.EntityMan.Remove(npc);
        }

        if (cleared && players != null)
        {
            Cleared++;
            foreach (var player in players.Where(p => Vector3.Distance(p.CharacterEntity.Position, evt.Center) <= _rewardRange))
            {
                var level = Math.Max(1, (int)player.CharacterEntity.Level);
                var crystite = (uint)(evt.Kind == OttoEventKind.Rescue ? 40 + (6 * level) : 20 + (4 * level));
                player.Inventory.AddResource(CrystiteId, crystite);
                Tell(player, evt.Kind == OttoEventKind.Rescue
                    ? $"[Otto] Merci pour le coup de main ! (+{crystite} Crystite)"
                    : $"[Otto] Embuscade repoussée. (+{crystite} Crystite)");
            }
        }

        // The rescued soldier walks off a little later, a fallen one is cleaned up
        if (evt.Ally is { } ally && _shard.Entities.ContainsKey(ally.EntityId))
        {
            _shard.Post(() =>
            {
                if (_shard.Entities.ContainsKey(ally.EntityId))
                {
                    _shard.EntityMan.Remove(ally);
                }
            }, cleared ? 20_000UL : 5_000UL);
        }
    }

    // The creatures of the nearest spawn region and its level, else Aranhas at the player's level
    private (uint[] Monsters, byte Level) AreaMonsters(CharacterEntity me)
    {
        var playerLevel = (byte)Math.Clamp((int)me.Level, 1, 50);
        var region = _shard.Population.Regions
            .Where(r => Vector3.Distance(r.Region.Shape.Middle, me.Position) < 400f)
            .OrderBy(r => Vector3.Distance(r.Region.Shape.Middle, me.Position))
            .FirstOrDefault();
        if (region == null)
        {
            return (_fallbackMonsters, playerLevel);
        }

        var monsters = region.Table.Groups.SelectMany(g => g.Members).Select(m => m.Monster).Distinct().ToArray();
        var level = region.Table.Level is { } range ? (byte)Math.Clamp((int)range.Pick(_random), 1, 50) : playerLevel;
        return (monsters.Length > 0 ? monsters : _fallbackMonsters, level);
    }

    private static string Direction(Vector3 from, Vector3 to)
    {
        var a = MathF.Atan2(to.Y - from.Y, to.X - from.X) * 180f / MathF.PI;   // 0 = east, 90 = north
        string[] names = ["à l'est", "au nord-est", "au nord", "au nord-ouest", "à l'ouest", "au sud-ouest", "au sud", "au sud-est"];
        return names[(int)MathF.Round(((a + 360f) % 360f) / 45f) % 8];
    }

    private void Tell(INetworkPlayer player, string message) => _shard.Chat.SendToPlayer(message, ChatChannel.Zone, player);
}

public enum OttoEventKind
{
    Ambush,
    Rescue,
}

public sealed class OttoEvent(OttoEventKind kind, Vector3 center, ulong start)
{
    public OttoEventKind Kind { get; } = kind;

    public Vector3 Center { get; } = center;

    public ulong Start { get; } = start;

    public List<CharacterEntity> Hostiles { get; } = [];

    public CharacterEntity? Ally { get; init; }

    public Dictionary<ulong, string> MarkersSent { get; } = new();
}
