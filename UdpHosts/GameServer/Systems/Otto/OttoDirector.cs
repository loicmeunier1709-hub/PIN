#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using AeroMessages.Common;
using GameServer.Entities.Carryable;
using GameServer.Entities.Character;
using GameServer.Enums;
using GameServer.Systems.Crafting;
using GameServer.Systems.Encounters;
using GameServer.Systems.Rewards;
using Serilog;

namespace GameServer.Systems.Otto;

/// <summary>
///     Otto, the activity director: now and then it gives a player in the open world an ARES mission close to them, so
///     the map doesn't wait for the player to find something to do. Four contracts:
///     Ambush (a pack of the area's creatures comes for the player), Rescue (an Accord engineer fighting a pack, to keep
///     alive), Defense (hold a zone against waves) and Recovery (pick up the crystite cores scattered around a spot).
///     The creatures are the ones of the nearest spawn region, at its level. The mission frame shows "ARES Mission" and
///     the objective, a map marker shows where to go, the chat tells the details. Clearing one pays Crystite to everyone
///     who took part. No mission starts in towns and outposts. The live game's Otto ran on the servers only, so the
///     contracts, timings and rewards here are this server's own design.
/// </summary>
public sealed class OttoDirector
{
    public static bool Enabled = true;

    private const ulong _tickIntervalMs = 1000;
    private const ulong _firstEventMinMs = 90_000;      // after joining the zone
    private const ulong _firstEventMaxMs = 180_000;
    private const ulong _nextEventMinMs = 240_000;      // between two missions of one player
    private const ulong _nextEventMaxMs = 480_000;
    private const double _startChance = 0.5;            // when the time comes, else it tries again a minute later
    private const ulong _retryMs = 60_000;
    private const ulong _eventLifetimeMs = 300_000;
    private const float _abandonDistance = 300f;
    private const float _partyRange = 60f;              // players this close when it starts take part
    private const float _rewardRange = 100f;
    private const float _busyRange = 150f;              // no second mission close to a running one
    private const uint CrystiteId = 10;
    private const uint AccordMeritPoint = 80404;
    private const uint CrystiteResonator = 30412;

    // Defense: hold the zone this long, waves meanwhile
    private const float _zoneRadius = 25f;
    private const ulong _defendMs = 150_000;
    private const ulong _defendWaveMs = 30_000;
    private const ulong _reachZoneMs = 120_000;         // to get there

    // Recovery: crystite cores to pick up
    private const uint CrystiteCoreCarryable = 30;      // "Crystite Core"
    private const int _coresNeeded = 5;

    // Objective texts of the game (dblocalization::LocalizedText)
    private const uint TextAmbush = 473334;             // "Ambush! - Defeat all enemies"
    private const uint TextProtectEngineer = 214712;    // "Defend the Accord Engineer"
    private const uint TextDefendZone = 201941;         // "Defend Zone"
    private const uint TextRetrieveCrystals = 415948;   // "Retrieve Crystals"
    private const uint TextAresJobComplete = 219520;    // "ARES Job Complete", title of the reward screen
    private const uint TextAresMission = 164248;        // "ARES Mission", banner when one starts
    private const uint TextMissionComplete = 10292;     // "Mission Complete"
    private const uint TextMissionFailed = 128679;      // "Mission Failed"
    private const byte MissionRewardScreen = 2;         // dbcharacter::RewardScreenType "Mission"
    private const ulong BannerDelayMs = 1500;

    // Accord engineers, for "Defend the Accord Engineer"
    private static readonly uint[] _engineers = [288, 316, 319, 1481];

    // When no spawn region is near: Aranhas, spitters and workers
    private static readonly uint[] _fallbackMonsters = [2342, 2343, 2345];

    // Towns and outposts (where the Supply Officers stand): no mission starts this close, and no creature appears there
    private const float _townRadius = 180f;
    private static readonly Dictionary<uint, Vector2[]> _towns = new()
    {
        [448] = [new(-369, -455), new(-327, 726), new(-1737, 1331), new(-1522, 424), new(-1140, -69), new(-1087, -910), new(-303, -850), new(689, -1499), new(160, -1865), new(-919, -1604), new(160, 250)],
        [1030] = [new(463, -1000), new(710, 408), new(-166, 1227), new(-915, 1046), new(-1404, 15), new(-466, -278)],
        [162] = [new(764, -269), new(1279, 477), new(531, 669), new(7, 799), new(-1112, 282), new(-1155, 284)],
    };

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

            if (!character.IsAlive || character.IsAttached || InTown(character.Position, _townRadius)
                || _events.Any(e => e.Players.Contains(player) || Vector3.Distance(e.Center, character.Position) < _busyRange)
                || _random.NextDouble() > _startChance)
            {
                _nextEventAt[character.EntityId] = currentTime + _retryMs;
                continue;
            }

            var started = Start((OttoEventKind)_random.Next(4), player, currentTime);
            _nextEventAt[character.EntityId] = currentTime + (started ? RandomMs(_nextEventMinMs, _nextEventMaxMs) : _retryMs);
        }

        // Forget the players that left
        var here = Players().Select(p => p.CharacterEntity.EntityId).ToHashSet();
        foreach (var gone in _nextEventAt.Keys.Where(id => !here.Contains(id)).ToList())
        {
            _nextEventAt.Remove(gone);
        }
    }

    /// <summary>Starts a mission at once near the player (the otto command)</summary>
    public string Force(INetworkPlayer player, string kind)
    {
        var which = kind switch
        {
            "allie" or "allié" or "secours" or "soutien" => OttoEventKind.Rescue,
            "defense" or "défense" or "zone" => OttoEventKind.Defense,
            "recuperation" or "récupération" or "cristaux" => OttoEventKind.Recovery,
            _ => OttoEventKind.Ambush,
        };
        return Start(which, player, _shard.CurrentTimeLong)
            ? "Otto lance une mission ARES près de toi."
            : "Otto n'a pas trouvé de place pour une mission ici : tu es en ville, ou il n'y a pas de sol praticable autour.";
    }

    public void StopAll()
    {
        foreach (var evt in _events.ToList())
        {
            End(evt, false);
        }
    }

    private bool Start(OttoEventKind kind, INetworkPlayer player, ulong now) => kind switch
    {
        OttoEventKind.Rescue => StartRescue(player, now),
        OttoEventKind.Defense => StartDefense(player, now),
        OttoEventKind.Recovery => StartRecovery(player, now),
        _ => StartAmbush(player, now),
    };

    private IEnumerable<INetworkPlayer> Players() => _shard.Clients.Values.Where(p => p.CanReceiveGSS && p.CharacterEntity != null);

    private HashSet<INetworkPlayer> Party(INetworkPlayer player)
        => Players().Where(p => p == player || Vector3.Distance(p.CharacterEntity.Position, player.CharacterEntity.Position) <= _partyRange).ToHashSet();

    private ulong RandomMs(ulong min, ulong max) => min + (ulong)(_random.NextDouble() * (max - min));

    private bool InTown(Vector3 position, float radius)
        => _towns.TryGetValue(_shard.ZoneId, out var towns) && towns.Any(t => Vector2.Distance(t, new Vector2(position.X, position.Y)) < radius);

    // A spot for a mission creature or object, never inside a town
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

    // A pack of the area: `count` creatures around `around`, after `target` (a character) and heading to `goal`
    private int SpawnPack(OttoEvent evt, uint[] monsters, byte level, int count, Vector3 around, float min, float max, float side, CharacterEntity? target, Vector3 goal, bool fightsNpcs)
    {
        var spawned = 0;
        for (var i = 0; i < count; i++)
        {
            var monster = monsters[_random.Next(monsters.Length)];
            if (Spot(around, min, max, side + ((i - (count / 2)) * 0.35f), BodySize.ForMonster(monster).Radius) is not { } spot)
            {
                continue;
            }

            var npc = _shard.EntityMan.SpawnCharacter(monster, spot, level: level);
            if (npc == null)
            {
                continue;
            }

            npc.FightsNpcs = fightsNpcs;
            evt.Hostiles.Add(npc);
            if (target != null)
            {
                npc.NpcMovement?.Brain.Threat.Add(target.EntityId, 100f);
            }

            _shard.AI.SetHome(npc, goal);
            _shard.AI.MoveTo(npc, goal);
            spawned++;
        }

        return spawned;
    }

    // Ambush: a pack of the area comes for the player from one side
    private bool StartAmbush(INetworkPlayer player, ulong now)
    {
        var me = player.CharacterEntity;
        var (monsters, level) = AreaMonsters(me);
        var party = Party(player);
        var evt = new OttoEvent(OttoEventKind.Ambush, me.Position, now, party);
        var side = (float)(_random.NextDouble() * MathF.Tau);
        if (SpawnPack(evt, monsters, level, 3 + _random.Next(0, 3) + (party.Count - 1), me.Position, 35f, 50f, side, me, me.Position, false) == 0)
        {
            return false;
        }

        Begin(evt, TextAmbush, null);
        TellParty(evt, $"[ARES] Embuscade ! Des créatures arrivent {Direction(me.Position, evt.Hostiles[0].Position)}. Élimine-les toutes.");
        return true;
    }

    // Rescue: an Accord engineer fighting a pack, to keep alive
    private bool StartRescue(INetworkPlayer player, ulong now)
    {
        var me = player.CharacterEntity;
        var (monsters, level) = AreaMonsters(me);
        var engineer = _engineers[_random.Next(_engineers.Length)];
        var side = (float)(_random.NextDouble() * MathF.Tau);
        if (Spot(me.Position, 50f, 80f, side, BodySize.ForMonster(engineer).Radius) is not { } place)
        {
            return false;
        }

        var ally = _shard.EntityMan.SpawnCharacter(engineer, place, level: level);
        if (ally == null)
        {
            return false;
        }

        // Holds on long enough for the player to get there
        ally.FightsNpcs = true;
        ally.SetMaxHealth((int)(ally.MaxHealth.Value * 4), true);
        _shard.AI.SetHome(ally, place);

        var evt = new OttoEvent(OttoEventKind.Rescue, place, now, Party(player)) { Ally = ally };
        if (SpawnPack(evt, monsters, level, 3 + _random.Next(0, 2), place, 12f, 20f, side + MathF.PI, ally, place, true) == 0)
        {
            _shard.EntityMan.Remove(ally);
            return false;
        }

        Begin(evt, TextProtectEngineer, ally);
        TellParty(evt, $"[ARES] Un ingénieur de l'Accord est attaqué {Direction(me.Position, place)}, à {Vector3.Distance(me.Position, place):0} m. Garde-le en vie !");
        return true;
    }

    // Defense: a zone to hold, waves come while someone stands in it
    private bool StartDefense(INetworkPlayer player, ulong now)
    {
        var me = player.CharacterEntity;
        var side = (float)(_random.NextDouble() * MathF.Tau);
        if (Spot(me.Position, 30f, 50f, side, 1f) is not { } place)
        {
            return false;
        }

        var evt = new OttoEvent(OttoEventKind.Defense, place, now, Party(player));
        Begin(evt, TextDefendZone, null);
        TellParty(evt, $"[ARES] Une zone est à défendre {Direction(me.Position, place)}, à {Vector3.Distance(me.Position, place):0} m. Tiens-la {_defendMs / 60000.0:0.#} minutes.");
        return true;
    }

    // Recovery: crystite cores scattered around a spot, a few creatures on them
    private bool StartRecovery(INetworkPlayer player, ulong now)
    {
        var me = player.CharacterEntity;
        var (monsters, level) = AreaMonsters(me);
        var side = (float)(_random.NextDouble() * MathF.Tau);
        if (Spot(me.Position, 40f, 60f, side, 1f) is not { } place)
        {
            return false;
        }

        var evt = new OttoEvent(OttoEventKind.Recovery, place, now, Party(player));
        for (var i = 0; i < _coresNeeded + 1; i++)
        {
            if (Spot(place, 3f, 18f, i * MathF.Tau / (_coresNeeded + 1), 0.5f) is { } spot)
            {
                evt.Cores.Add(_shard.EntityMan.SpawnCarryable(CrystiteCoreCarryable, spot + new Vector3(0, 0, 0.3f)));
            }
        }

        if (evt.Cores.Count < _coresNeeded)
        {
            foreach (var core in evt.Cores)
            {
                _shard.EntityMan.Remove(core);
            }

            return false;
        }

        SpawnPack(evt, monsters, level, 2 + _random.Next(0, 2), place, 4f, 12f, side, null, place, false);
        Begin(evt, TextRetrieveCrystals, null);
        TellParty(evt, $"[ARES] Des noyaux de crystite sont tombés {Direction(me.Position, place)}, à {Vector3.Distance(me.Position, place):0} m. Ramasses-en {_coresNeeded} (touche E).");
        return true;
    }

    // Shows the mission frame to the party
    private void Begin(OttoEvent evt, uint activity, CharacterEntity? healthOf)
    {
        var guid = _shard.GetNextGuid((byte)Controller.Encounter);
        evt.Arc = new OttoArc(_shard, guid, evt.Players, activity, healthOf != null ? new CharacterEntityHealth(healthOf.AeroEntityId) : null);
        _shard.EncounterMan.Add(guid, evt.Arc);
        // A moment later: the client drops a banner that arrives together with the mission frame
        var starting = evt.Players.ToList();
        _shard.Post(() =>
        {
            foreach (var player in starting.Where(p => p.CharacterEntity != null))
            {
                RewardHud.Banner(_shard, player, TextAresMission, 5);
            }
        }, BannerDelayMs);

        _events.Add(evt);
        Started++;
        _logger.Information("Otto: {Kind} at [{X:0}, {Y:0}] for {Count} player(s), {Hostiles} creatures", evt.Kind, evt.Center.X, evt.Center.Y, evt.Players.Count, evt.Hostiles.Count);
    }

    private void Update(OttoEvent evt, ulong now)
    {
        evt.Hostiles.RemoveAll(n => !n.IsAlive || !_shard.Entities.ContainsKey(n.EntityId));
        evt.Players.RemoveWhere(p => p.CharacterEntity == null || !_shard.Clients.Values.Contains(p));
        var near = evt.Players.Where(p => Vector3.Distance(p.CharacterEntity.Position, evt.Center) <= _abandonDistance).ToList();
        if (near.Count == 0 || now - evt.Start > _eventLifetimeMs)
        {
            TellParty(evt, "[ARES] Mission abandonnée.");
            End(evt, false);
            return;
        }

        switch (evt.Kind)
        {
            case OttoEventKind.Ambush:
                if (evt.Hostiles.Count == 0)
                {
                    End(evt, true);
                    return;
                }

                break;

            case OttoEventKind.Rescue:
                if (evt.Ally == null || !evt.Ally.IsAlive || !_shard.Entities.ContainsKey(evt.Ally.EntityId))
                {
                    TellParty(evt, "[ARES] L'ingénieur de l'Accord est tombé. Mission échouée.");
                    End(evt, false);
                    return;
                }

                if (evt.Hostiles.Count == 0)
                {
                    End(evt, true);
                    return;
                }

                break;

            case OttoEventKind.Defense:
                if (!UpdateDefense(evt, now))
                {
                    return;
                }

                break;

            case OttoEventKind.Recovery:
                UpdateRecovery(evt);
                if (evt.Collected >= _coresNeeded)
                {
                    End(evt, true);
                    return;
                }

                if (evt.Cores.Count + evt.Collected < _coresNeeded)
                {
                    TellParty(evt, "[ARES] Il ne reste plus assez de noyaux. Mission échouée.");
                    End(evt, false);
                    return;
                }

                break;
        }

        SendMarkers(evt);
    }

    // False when the mission ended
    private bool UpdateDefense(OttoEvent evt, ulong now)
    {
        var inZone = evt.Players.Where(p => Vector3.Distance(p.CharacterEntity.Position, evt.Center) <= _zoneRadius).ToList();
        if (evt.HoldStart == 0)
        {
            if (inZone.Count > 0)
            {
                evt.HoldStart = now;
                evt.NextWave = now + 5_000;
                evt.LastInZone = now;
                TellParty(evt, $"[ARES] Zone atteinte : tiens-la {_defendMs / 60000.0:0.#} minutes, reste à moins de {_zoneRadius:0} m du centre.");
            }
            else if (now - evt.Start > _reachZoneMs)
            {
                TellParty(evt, "[ARES] Personne n'a rejoint la zone. Mission échouée.");
                End(evt, false);
                return false;
            }

            return true;
        }

        if (inZone.Count > 0)
        {
            evt.LastInZone = now;
        }
        else if (now - evt.LastInZone > 20_000)
        {
            TellParty(evt, "[ARES] La zone a été abandonnée. Mission échouée.");
            End(evt, false);
            return false;
        }

        var held = now - evt.HoldStart;
        if (held >= _defendMs)
        {
            End(evt, true);
            return false;
        }

        // The time left, every 30 s
        var left = (_defendMs - held) / 1000;
        if (left / 30 != evt.LastAnnounce && left > 5)
        {
            evt.LastAnnounce = left / 30;
            TellParty(evt, $"[ARES] Défense : encore {left} s.");
        }

        if (now >= evt.NextWave && evt.Hostiles.Count < 10)
        {
            evt.NextWave = now + _defendWaveMs;
            var anyone = inZone.Count > 0 ? inZone[_random.Next(inZone.Count)].CharacterEntity : null;
            var (monsters, level) = AreaMonsters(anyone ?? evt.Players.First().CharacterEntity);
            SpawnPack(evt, monsters, level, 2 + _random.Next(0, 2) + (evt.Players.Count - 1), evt.Center, 35f, 45f, (float)(_random.NextDouble() * MathF.Tau), anyone, evt.Center, false);
        }

        return true;
    }

    // A core someone picked up counts and goes away
    private void UpdateRecovery(OttoEvent evt)
    {
        foreach (var core in evt.Cores.ToList())
        {
            if (!_shard.Entities.ContainsKey(core.EntityId))
            {
                evt.Cores.Remove(core);
                continue;
            }

            if (core.Carrier is not CharacterEntity carrier)
            {
                continue;
            }

            _shard.Carryables.Drop(carrier);
            evt.Cores.Remove(core);
            _shard.EntityMan.Remove(core);
            evt.Collected++;
            TellParty(evt, $"[ARES] Noyaux de crystite : {evt.Collected}/{_coresNeeded}");
        }
    }

    private void End(OttoEvent evt, bool cleared)
    {
        _events.Remove(evt);
        if (evt.Arc != null)
        {
            _shard.EncounterMan.Remove(evt.Arc);
        }

        // Takes the points off the map
        foreach (var player in evt.Players.Where(p => p.CharacterEntity != null && evt.MarkersSent.ContainsKey(p.CharacterEntity.EntityId)))
        {
            CraftingService.SendUi(_shard, player, new { r = "markers", list = Array.Empty<object>() });
        }

        foreach (var npc in evt.Hostiles.Where(n => _shard.Entities.ContainsKey(n.EntityId)))
        {
            _shard.EntityMan.Remove(npc);
        }

        foreach (var core in evt.Cores.Where(c => _shard.Entities.ContainsKey(c.EntityId)))
        {
            _shard.EntityMan.Remove(core);
        }

        if (!cleared)
        {
            var failed = evt.Players.Where(p => p.CharacterEntity != null).ToList();
            _shard.Post(() =>
            {
                foreach (var player in failed.Where(p => p.CharacterEntity != null))
                {
                    RewardHud.Banner(_shard, player, TextMissionFailed);
                }
            }, BannerDelayMs);
        }

        if (cleared)
        {
            Cleared++;
            var winners = evt.Players.Where(p => p.CharacterEntity != null && Vector3.Distance(p.CharacterEntity.Position, evt.Center) <= _rewardRange).ToList();
            var squad = winners.Count > 1;
            var (ores, _, _) = Resources.ResourceMap.At(_shard, evt.Center);
            var seconds = MathF.Floor((_shard.CurrentTimeLong - evt.Start) / 1000f);
            foreach (var player in winners)
            {
                var items = MissionRewards(evt.Kind, Math.Max(1, (int)player.CharacterEntity.Level), squad, ores, out var xp);
                foreach (var (sdbId, quantity) in items)
                {
                    player.Inventory.AddResource(sdbId, quantity);
                    RewardHud.Pickup(player, sdbId, quantity, AeroMessages.GSS.Character.Event.SimulateLootPickup.Type.MissionReward);
                }

                _shard.Progression.AwardXp(player, xp, uiType: global::GameServer.Systems.Progression.XpRewardUiType.FromMission);
                Tell(player, $"[ARES] Contrat rempli ! +{xp} XP, " + string.Join(", ", items.Select(i => $"{i.Quantity} {ItemName(i.SdbId)}")));

                // "Mission Complete" once the mission frame is gone, then the mission reward screen ("ARES Job Complete",
                // everything won, the time) once the banner had its time
                var winner = player;
                _shard.Post(() => RewardHud.Banner(_shard, winner, TextMissionComplete), BannerDelayMs);
                _shard.Post(() => RewardHud.Screen(winner, TextAresJobComplete, items, [(RewardStatNames.Time, seconds), (RewardStatNames.ExperiencePoints, xp)], MissionRewardScreen, xp), BannerDelayMs + 4_000);
            }
        }

        // The rescued engineer walks off a little later, a fallen one is cleaned up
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

    // What an ARES mission paid in 1.x (the FireFall wiki, New Eden): a solo one about 3,500 XP, 150 Crystite, 250 raw
    // resources, 1-2 Accord Merit Points and 0-2 Crystite Resonators; a squad one 6,000-10,000 XP, 250 Crystite and 400
    // resources. Higher levels get a little more, an ambush (the shortest) a little less. The raw resources are the ores
    // of the ground there, in their shares.
    private List<(uint SdbId, uint Quantity)> MissionRewards(OttoEventKind kind, int level, bool squad, List<(uint Ore, float Share)> ores, out uint xp)
    {
        var scale = kind == OttoEventKind.Ambush ? 0.8f : 1f;
        var levelBonus = 1f + (Math.Clamp(level, 1, 45) / 45f);       // x1 at level 1, x2 at 45
        xp = (uint)(MathF.Min(squad ? 10_000f : 6_000f, (squad ? 6_000f : 3_500f) * levelBonus * scale) + _random.Next(0, 300));
        var crystite = (uint)((squad ? 250f : 150f) * levelBonus * scale);
        var raw = (squad ? 400f : 250f) * levelBonus * scale;
        var items = new List<(uint SdbId, uint Quantity)> { (CrystiteId, crystite) };
        foreach (var (ore, share) in ores)
        {
            var amount = (uint)MathF.Round(raw * share);
            if (amount > 0)
            {
                items.Add((ore, amount));
            }
        }

        items.Add((AccordMeritPoint, (uint)_random.Next(1, 3)));
        var resonators = (uint)_random.Next(0, 3);
        if (resonators > 0)
        {
            items.Add((CrystiteResonator, resonators));
        }

        return items;
    }

    private static string ItemName(uint sdbId) => sdbId switch
    {
        CrystiteId => "Crystite",
        AccordMeritPoint => "Accord Merit Point",
        CrystiteResonator => "Crystite Resonator",
        _ => Resources.ResourceMap.OreNames.TryGetValue(sdbId, out var name) ? name : sdbId.ToString(),
    };

    // The points on the map where to go (the client component that shows Crash Down's markers), sent when they moved
    private void SendMarkers(OttoEvent evt)
    {
        var markers = new List<(string Label, Vector3 At)>();
        switch (evt.Kind)
        {
            case OttoEventKind.Ambush:
                markers.Add(("Embuscade", evt.Hostiles[0].Position));
                break;
            case OttoEventKind.Rescue:
                markers.Add(("Ingénieur de l'Accord", evt.Ally!.Position));
                break;
            case OttoEventKind.Defense:
                markers.Add(("Zone à défendre", evt.Center));
                break;
            case OttoEventKind.Recovery:
                markers.AddRange(evt.Cores.Select(c => ("Noyau de crystite", c.Position)));
                break;
        }

        var key = string.Join(";", markers.Select(m => $"{m.Label}|{MathF.Round(m.At.X / 5f)}|{MathF.Round(m.At.Y / 5f)}"));
        var list = markers.Select(m => new { label = m.Label, x = MathF.Round(m.At.X, 1), y = MathF.Round(m.At.Y, 1), z = MathF.Round(m.At.Z, 1) }).ToArray();
        foreach (var player in evt.Players.Where(p => p.CharacterEntity != null))
        {
            if (evt.MarkersSent.TryGetValue(player.CharacterEntity.EntityId, out var sent) && sent == key)
            {
                continue;
            }

            evt.MarkersSent[player.CharacterEntity.EntityId] = key;
            CraftingService.SendUi(_shard, player, new { r = "markers", list });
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

    private void TellParty(OttoEvent evt, string message)
    {
        foreach (var player in evt.Players.Where(p => p.CharacterEntity != null))
        {
            Tell(player, message);
        }
    }

    private void Tell(INetworkPlayer player, string message) => _shard.Chat.SendToPlayer(message, ChatChannel.Zone, player);
}

public enum OttoEventKind
{
    Ambush,
    Rescue,
    Defense,
    Recovery,
}

public sealed class OttoEvent(OttoEventKind kind, Vector3 center, ulong start, HashSet<INetworkPlayer> players)
{
    public OttoEventKind Kind { get; } = kind;

    public Vector3 Center { get; } = center;

    public ulong Start { get; } = start;

    /// <summary>Who takes part: the player it started for and those close to them then</summary>
    public HashSet<INetworkPlayer> Players { get; } = players;

    public OttoArc? Arc { get; set; }

    public List<CharacterEntity> Hostiles { get; } = [];

    public CharacterEntity? Ally { get; init; }

    public List<CarryableEntity> Cores { get; } = [];

    public int Collected { get; set; }

    public ulong HoldStart { get; set; }

    public ulong LastInZone { get; set; }

    public ulong NextWave { get; set; }

    public ulong LastAnnounce { get; set; } = ulong.MaxValue;

    public Dictionary<ulong, string> MarkersSent { get; } = new();
}
