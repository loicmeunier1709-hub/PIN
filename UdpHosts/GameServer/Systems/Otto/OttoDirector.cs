#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using AeroMessages.Common;
using GameServer.Entities.Carryable;
using GameServer.Entities.Character;
using GameServer.Entities.Deployable;
using GameServer.Entities;
using GameServer.Enums;
using GameServer.Systems.Crafting;
using GameServer.Systems.Encounters;
using GameServer.Systems.Rewards;
using Serilog;

namespace GameServer.Systems.Otto;

/// <summary>
///     Otto, the activity director: now and then it posts an ARES mission close to a player in the open world, so the map
///     doesn't wait for the player to find something to do. A posted mission waits at its site, shown on the map to every
///     player around, and only starts when someone gets there; whoever comes along while it runs joins it. When everyone
///     leaves a running mission, it goes back to waiting for the next one to come. Four contracts:
///     Ambush (a pack of the area's creatures comes at whoever arrives), Rescue (an Accord engineer fighting a pack, to keep
///     alive), Defense (hold a zone against waves) and Recovery (kill the creatures of a spot, they drop the crystite cores to pick up).
///     The creatures are the ones of the nearest spawn region, at its level. The mission frame shows "ARES Mission" and
///     the objective, the chat tells the details, and the game's banners, XP popup and mission reward screen show the end.
///     No mission is posted in towns and outposts. The live game's Otto ran on the servers only, so the contracts, timings
///     and rewards here are this server's own design, the rewards after the FireFall wiki's table.
/// </summary>
public sealed class OttoDirector
{
    public static bool Enabled = true;

    private const ulong _tickIntervalMs = 1000;
    private const ulong _firstOfferMinMs = 90_000;      // after joining the zone
    private const ulong _firstOfferMaxMs = 180_000;
    private const ulong _nextOfferMinMs = 240_000;      // between two missions posted for one player
    private const ulong _nextOfferMaxMs = 480_000;
    private const double _offerChance = 0.5;            // when the time comes, else it tries again a minute later
    private const double _idleOfferChance = 0.85;       // for a player who did nothing for a while
    private const ulong _idleMs = 180_000;              // no fight and no mission this long: idle, the next one comes sooner
    private const ulong _retryMs = 60_000;
    private const ulong _offerLifetimeMs = 600_000;     // a posted mission nobody went to goes away
    private const float _offerVisibleRange = 500f;      // players this close see a posted mission on the map
    private const ulong _activeLifetimeMs = 360_000;    // a started mission has this long
    private const float _presenceRange = 150f;          // a started mission needs a participant this close
    private const ulong _absenceMs = 30_000;            // ... or it goes back to waiting
    private const float _joinRange = 60f;               // players this close to a started mission join it
    private const float _rewardRange = 100f;
    private const ulong _guideMs = 300_000;             // the assistant's waypoint stays this long, or until reached
    private const float _busyRange = 200f;              // no second mission close to another one
    private const uint CrystiteId = 10;
    private const uint AccordMeritPoint = 80404;
    private const uint CrystiteResonator = 30412;

    // Defense: hold the zone this long, waves meanwhile
    private const float _zoneRadius = 25f;
    private const ulong _defendMs = 150_000;
    private const ulong _defendWaveMs = 30_000;
    private const ulong _emptyZoneMs = 20_000;

    // Recovery: the creatures drop crystite cores to pick up
    private const uint CrystiteCoreCarryable = 30;      // "Crystite Core"
    private const int _coresNeeded = 5;
    private const ulong _recoveryWaveMs = 15_000;       // creatures with more cores, when those left can't make it

    // Data pad and payload: carried to an arcporting pylon
    private const uint ArcportingPylon = 721;           // "Arcporting Pylon"
    private const uint DatapadCarryable = 26;           // "Accord Datapad"
    private const uint SuppliesCarryable = 205;         // "Box of Supplies"
    private const int _payloadNeeded = 3;
    private const float _deliverRadius = 6f;

    // Manhunt: a chief of the area's creatures, tougher, with its guards
    private const int _chiefHealthFactor = 6;
    private const byte _chiefExtraLevels = 3;

    // 1.x: now and then an extra boss joins a mission (the wiki: Giant Aranha, Crystite Aranha, Giant Nautilus, Toxic
    // Land Shark; the two Aranhas here, the others belong to the water)
    private static readonly uint[] _surpriseBosses = [2346, 2406];
    private const double _surpriseBossChance = 0.15;

    // Objective texts of the game (dblocalization::LocalizedText)
    private const uint TextRetrieveDatapads = 416111;   // "Retrieve Datapads"
    private const uint TextRetrieveShipment = 123546;   // "Retrieve the shipment"
    private const uint TextEliminateTarget = 181469;    // "Eliminate the target."
    private const uint TextAmbush = 473334;             // "Ambush! - Defeat all enemies"
    private const uint TextProtectEngineer = 214712;    // "Defend the Accord Engineer"
    private const uint TextDefendZone = 201941;         // "Defend Zone"
    private const uint TextRetrieveCrystals = 415948;   // "Retrieve Crystals"
    private const uint TextAresJobComplete = 219520;    // "ARES Job Complete", title of the reward screen
    private const uint TextAresMission = 164248;        // "ARES Mission", banner when one starts
    private const uint TextMissionComplete = 10292;     // "Mission Complete"
    private const uint TextMissionFailed = 128679;      // "Mission Failed"
    private const byte MissionRewardScreen = 2;         // dbcharacter::RewardScreenType "Mission"
    private const ulong BannerDelayMs = 1500;           // the client drops a banner that comes with a frame change

    // The game's map markers (see NativeMapMarkers): their titles, and how many at most
    private const string NativeOwner = "otto";
    private const uint TextWaypoint = 10325;            // "Waypoint"
    private const uint TextAccordEngineer = 95572;      // "Accord Engineer"
    private const uint TextCrystiteCore = 183689;       // "Crystite Core"
    private const uint TextAccordDatapad = 161223;      // "Accord Datapad"
    private const uint TextBoxOfSupplies = 906133;      // "Box of Supplies"
    private const uint TextArcportingPylon = 150201;    // "Arcporting Pylon"
    private const int _maxNativeMarkers = 12;           // posted missions shown at once
    private const int _maxItemMarkers = 6;              // things to pick up shown at once

    // Accord engineers, for "Defend the Accord Engineer"
    private static readonly uint[] _engineers = [288, 316, 319, 1481];

    // When no spawn region is near: Aranhas, spitters and workers
    private static readonly uint[] _fallbackMonsters = [2342, 2343, 2345];

    // Towns and outposts (where the Supply Officers stand): no mission is posted this close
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
    private readonly Dictionary<ulong, ulong> _nextOfferAt = new();     // character id -> time
    private readonly Dictionary<ulong, string> _markersSent = new();    // character id -> markers last sent
    private readonly Dictionary<ulong, string> _nativeSent = new();     // character id -> the game's markers last placed
    private const ulong _guideMarkerId = 0x4F54544F;                   // the assistant's waypoints belong to this id
    private readonly List<OttoEvent> _events = [];
    private readonly Dictionary<ulong, ulong> _lastBusy = new();           // character id -> last time in combat or a mission
    private readonly Dictionary<ulong, (string Label, Vector3 At, ulong Until)> _guides = new();   // the assistant's waypoints
    private ulong _lastTick;

    // What each player does with the missions posted for them, by kind: offered, ignored, joined, completed. Kept for the
    // life of the server (all zones), so the kinds a player goes for come more often and the ones they leave come less.
    private static readonly Dictionary<ulong, int[,]> _preferences = new();
    private const int Offered = 0, Ignored = 1, Joined = 2, Completed = 3;
    private const int KindCount = 7;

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
            if (evt.State == OttoEventState.Posted)
            {
                UpdatePosted(evt, currentTime);
            }
            else
            {
                UpdateActive(evt, currentTime);
            }
        }

        if (Enabled)
        {
            OfferToPlayers(currentTime);
        }

        SendAllMarkers();

        // Forget the players that left
        var here = Players().Select(p => p.CharacterEntity.EntityId).ToHashSet();
        foreach (var gone in _nextOfferAt.Keys.Where(id => !here.Contains(id)).ToList())
        {
            _nextOfferAt.Remove(gone);
            _markersSent.Remove(gone);
            _nativeSent.Remove(gone);
        }
    }

    /// <summary>Why a player gets no mission now, or when the next one may come (the otto command)</summary>
    public string StatusFor(INetworkPlayer player)
    {
        var me = player.CharacterEntity;
        var now = _shard.CurrentTimeLong;
        if (!global::GameServer.Data.Zone.OpenWorldZones.Contains(_shard.ZoneId))
        {
            return "Pas de mission ARES dans cette zone (seulement New Eden, Sertao et Devil's Tusk).";
        }

        if (!Enabled)
        {
            return "Otto est désactivé (\\otto on pour le rallumer).";
        }

        if (InTown(me.Position, _townRadius))
        {
            return $"Tu es en ville ou dans un avant-poste : Otto ne propose rien à moins de {_townRadius:0} m. Sors-en pour recevoir des missions.";
        }

        if (me.IsInCombat())
        {
            return "Tu es en combat : Otto attend que ce soit fini.";
        }

        if (_events.FirstOrDefault(e => e.Players.Contains(player) || Vector3.Distance(e.Center, me.Position) < _offerVisibleRange) is { } near)
        {
            return $"Une mission t'attend déjà : {KindName(near.Kind)}, {Direction(me.Position, near.Center)} à {Vector3.Distance(me.Position, near.Center):0} m ({(near.State == OttoEventState.Posted ? "en attente" : "en cours")}).";
        }

        return _nextOfferAt.TryGetValue(me.EntityId, out var at) && at > now
            ? $"Prochaine proposition possible dans {(at - now) / 1000} s (une chance sur deux à chaque essai)."
            : "Otto peut te proposer une mission d'un instant à l'autre.";
    }

    /// <summary>Posts a mission right next to the player (the otto command), it starts as soon as they're at its site</summary>
    public string Force(INetworkPlayer player, string kind)
    {
        var which = kind switch
        {
            "allie" or "allié" or "secours" or "soutien" => OttoEventKind.Rescue,
            "defense" or "défense" or "zone" => OttoEventKind.Defense,
            "recuperation" or "récupération" or "cristaux" => OttoEventKind.Recovery,
            "donnees" or "données" or "tablette" or "datapad" => OttoEventKind.DataPad,
            "cargaison" or "caisses" or "payload" => OttoEventKind.Payload,
            "chasse" or "chef" or "manhunt" => OttoEventKind.Manhunt,
            _ => OttoEventKind.Ambush,
        };
        return Post(which, player, _shard.CurrentTimeLong, 30f, 50f) is { } evt
            ? $"Otto a posté une mission ARES {Direction(player.CharacterEntity.Position, evt.Center)}, à {Vector3.Distance(player.CharacterEntity.Position, evt.Center):0} m : va sur place pour la lancer."
            : "Otto n'a pas trouvé de place pour une mission ici : tu es en ville, ou il n'y a pas de sol praticable autour.";
    }

    public void StopAll()
    {
        foreach (var evt in _events.ToList())
        {
            Clear(evt);
            _events.Remove(evt);
        }
    }

    private IEnumerable<INetworkPlayer> Players() => _shard.Clients.Values.Where(p => p.CanReceiveGSS && p.CharacterEntity != null);

    private IEnumerable<INetworkPlayer> PlayersNear(Vector3 at, float range)
        => Players().Where(p => p.CharacterEntity.IsAlive && Vector3.Distance(p.CharacterEntity.Position, at) <= range);

    private ulong RandomMs(ulong min, ulong max) => min + (ulong)(_random.NextDouble() * (max - min));

    private bool InTown(Vector3 position, float radius)
        => _towns.TryGetValue(_shard.ZoneId, out var towns) && towns.Any(t => Vector2.Distance(t, new Vector2(position.X, position.Y)) < radius);

    // A spot for a mission, a creature or an object, never inside a town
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

    // ---- Posting ------------------------------------------------------------------------------------------------------

    private void OfferToPlayers(ulong now)
    {
        foreach (var player in Players())
        {
            var character = player.CharacterEntity;

            // Pacing: someone fighting or in a mission is busy, someone idle for a while gets one sooner and more surely
            if (character.IsInCombat() || _events.Any(e => e.State == OttoEventState.Active && e.Players.Contains(player)))
            {
                _lastBusy[character.EntityId] = now;
            }

            var idle = now - _lastBusy.GetValueOrDefault(character.EntityId, now) > _idleMs;
            if (!_nextOfferAt.TryGetValue(character.EntityId, out var at))
            {
                _nextOfferAt[character.EntityId] = now + RandomMs(_firstOfferMinMs, _firstOfferMaxMs);
                continue;
            }

            if (now < at && !(idle && now + (_nextOfferMinMs / 2) > at))
            {
                continue;
            }

            // Not in towns, not while one is already waiting for them close by
            if (!character.IsAlive || character.IsAttached || character.IsInCombat() || InTown(character.Position, _townRadius)
                || _events.Any(e => e.Players.Contains(player) || Vector3.Distance(e.Center, character.Position) < _offerVisibleRange)
                || _random.NextDouble() > (idle ? _idleOfferChance : _offerChance))
            {
                _nextOfferAt[character.EntityId] = now + _retryMs;
                continue;
            }

            var posted = Post(PickKind(character.EntityId), player, now, 80f, 160f, useSites: true) != null;
            _nextOfferAt[character.EntityId] = now + (posted ? RandomMs(_nextOfferMinMs, _nextOfferMaxMs) : _retryMs);
        }
    }

    // A mission waiting at a site some way from the player, told to everyone around
    private OttoEvent? Post(OttoEventKind kind, INetworkPlayer player, ulong now, float min, float max, bool useSites = false)
    {
        var me = player.CharacterEntity;
        var side = (float)(_random.NextDouble() * MathF.Tau);
        var site = useSites ? KnownSite(kind, me.Position) : null;
        site ??= Spot(me.Position, min, max, side, 1f);
        if (site is not { } at || _events.Any(e => Vector3.Distance(e.Center, at) < _busyRange))
        {
            return null;
        }

        var evt = new OttoEvent(kind, at, now) { OfferedTo = me.EntityId, MarkerId = _shard.GetNextGuid((byte)Controller.Encounter) };
        _events.Add(evt);
        Count(me.EntityId, kind, Offered);
        foreach (var other in PlayersNear(at, _offerVisibleRange))
        {
            var from = other.CharacterEntity.Position;
            Tell(other, $"[ARES] Nouvelle mission : {KindName(kind)}, {Direction(from, at)} à {Vector3.Distance(from, at):0} m. Elle démarre quand quelqu'un arrive sur place.");
        }

        _logger.Information("Otto: posted {Kind} at [{X:0}, {Y:0}]", kind, at.X, at.Y);
        return evt;
    }

    // ---- The 1.x mission sites -----------------------------------------------------------------------------------------

    // Props of the ARES missions recorded in 2016 games (the zone's deployables.json), where each kind of mission took place
    private static readonly (uint[] Types, OttoEventKind[] Kinds)[] _siteProps =
    [
        ([2663], [OttoEventKind.Payload, OttoEventKind.Recovery]),                                   // Stolen Accord Crate
        ([2741], [OttoEventKind.DataPad, OttoEventKind.Rescue]),                                      // NPE ARES - Dead body search
        ([1531, 1523, 3248, 3311], [OttoEventKind.Manhunt, OttoEventKind.Ambush]),                    // Bandit Cache, its torch, Bandit Cover
        ([3286, 3287, 3288, 3289, 2680], [OttoEventKind.Manhunt, OttoEventKind.Ambush, OttoEventKind.Defense]),   // Chosen Cover, Chosen terminals
        ([108, 1197], [OttoEventKind.Defense, OttoEventKind.Recovery]),                               // Supply Crate
    ];

    private const float _siteClusterRange = 40f;
    private const float _siteMinDistance = 80f;
    private const float _siteMaxDistance = 450f;
    private Dictionary<OttoEventKind, List<Vector3>>? _sites;

    // The recorded props, merged into sites (a camp's dozen covers make one site), by the kinds of mission they suit
    private Dictionary<OttoEventKind, List<Vector3>> Sites()
    {
        if (_sites != null)
        {
            return _sites;
        }

        _sites = new Dictionary<OttoEventKind, List<Vector3>>();
        foreach (var (types, kinds) in _siteProps)
        {
            var clusters = new List<(Vector3 Sum, int Count)>();
            foreach (var prop in _shard.Content.Deployables.Where(d => types.Contains(d.Type)))
            {
                var i = clusters.FindIndex(c => Vector3.Distance(c.Sum / c.Count, prop.Position) < _siteClusterRange);
                if (i >= 0)
                {
                    clusters[i] = (clusters[i].Sum + prop.Position, clusters[i].Count + 1);
                }
                else
                {
                    clusters.Add((prop.Position, 1));
                }
            }

            foreach (var kind in kinds)
            {
                if (!_sites.TryGetValue(kind, out var list))
                {
                    list = [];
                    _sites[kind] = list;
                }

                list.AddRange(clusters.Select(c => c.Sum / c.Count));
            }
        }

        _logger.Information("Otto: {Count} mission sites from the recorded props of zone {Zone}", _sites.Values.SelectMany(l => l).Distinct().Count(), _shard.ZoneId);
        return _sites;
    }

    // One of the nearest recorded sites for this kind, some way from the player, free and outside towns
    private Vector3? KnownSite(OttoEventKind kind, Vector3 from)
    {
        if (!Sites().TryGetValue(kind, out var sites))
        {
            return null;
        }

        var near = sites
            .Select(p => (At: p, Distance: Vector3.Distance(p, from)))
            .Where(p => p.Distance is >= _siteMinDistance and <= _siteMaxDistance && !InTown(p.At, _townRadius) && !_events.Any(e => Vector3.Distance(e.Center, p.At) < _busyRange))
            .OrderBy(p => p.Distance)
            .Take(3)
            .ToList();
        if (near.Count == 0)
        {
            return null;
        }

        var pick = near[_random.Next(near.Count)].At;
        return Spot(pick, 0f, 10f, (float)(_random.NextDouble() * MathF.Tau), 1f);
    }

    private static string KindName(OttoEventKind kind) => kind switch
    {
        OttoEventKind.Ambush => "Élimination de menace",
        OttoEventKind.Rescue => "Défendre l'ingénieur de l'Accord",
        OttoEventKind.Defense => "Défendre la zone",
        OttoEventKind.DataPad => "Récupération de données",
        OttoEventKind.Payload => "Récupération de cargaison",
        OttoEventKind.Manhunt => "Chasse à l'homme",
        _ => "Récupérer les cristaux",
    };

    // How close someone has to be for it to start
    private static float StartRange(OttoEventKind kind) => kind switch
    {
        OttoEventKind.Defense => _zoneRadius,
        OttoEventKind.Rescue => 60f,
        _ => 40f,
    };

    private void UpdatePosted(OttoEvent evt, ulong now)
    {
        var arrived = PlayersNear(evt.Center, StartRange(evt.Kind)).Where(p => !p.CharacterEntity.IsAttached).ToList();
        if (arrived.Count > 0)
        {
            Activate(evt, arrived, now);
            return;
        }

        if (now - evt.PostedAt > _offerLifetimeMs)
        {
            _events.Remove(evt);
            if (!evt.EverJoined)
            {
                Count(evt.OfferedTo, evt.Kind, Ignored);
            }
        }
    }

    // ---- Starting -----------------------------------------------------------------------------------------------------

    private void Activate(OttoEvent evt, List<INetworkPlayer> arrived, ulong now)
    {
        evt.Players.Clear();
        foreach (var player in PlayersNear(evt.Center, _joinRange).Concat(arrived))
        {
            evt.Players.Add(player);
        }

        var first = arrived[0].CharacterEntity;
        var (monsters, level) = AreaMonsters(first);
        var ok = evt.Kind switch
        {
            OttoEventKind.Rescue => ActivateRescue(evt, monsters, level),
            OttoEventKind.Defense => ActivateDefense(evt, now),
            OttoEventKind.Recovery => ActivateRecovery(evt, monsters, level),
            OttoEventKind.DataPad => ActivateDelivery(evt, monsters, level, DatapadCarryable, 1),
            OttoEventKind.Payload => ActivateDelivery(evt, monsters, level, SuppliesCarryable, _payloadNeeded),
            OttoEventKind.Manhunt => ActivateManhunt(evt, monsters, level),
            _ => ActivateAmbush(evt, monsters, level, first),
        };
        if (!ok)
        {
            Clear(evt);
            _events.Remove(evt);
            return;
        }

        // Now and then an extra boss joins, after the players
        if (evt.Kind is OttoEventKind.Ambush or OttoEventKind.Defense or OttoEventKind.Manhunt && _random.NextDouble() < _surpriseBossChance)
        {
            if (SpawnPack(evt, _surpriseBosses, (byte)Math.Min(50, level + 2), 1, evt.Center, 30f, 45f, (float)(_random.NextDouble() * MathF.Tau), first, evt.Center, false) > 0)
            {
                evt.SurpriseBoss = true;
            }
        }

        evt.State = OttoEventState.Active;
        evt.EverJoined = true;
        foreach (var player in evt.Players)
        {
            Count(player.CharacterEntity.EntityId, evt.Kind, Joined);
        }

        evt.ActivatedAt = now;
        evt.LastPresence = now;
        ShowFrame(evt);
        Started++;
        foreach (var player in evt.Players)
        {
            Tell(player, Briefing(evt));
        }

        _logger.Information("Otto: {Kind} started at [{X:0}, {Y:0}] for {Count} player(s), {Hostiles} creatures", evt.Kind, evt.Center.X, evt.Center.Y, evt.Players.Count, evt.Hostiles.Count);
    }

    private string Briefing(OttoEvent evt) => evt.Kind switch
    {
        OttoEventKind.Ambush => "[ARES] Embuscade ! Élimine toutes les créatures.",
        OttoEventKind.Rescue => "[ARES] L'ingénieur de l'Accord est attaqué : garde-le en vie et élimine les assaillants.",
        OttoEventKind.Defense => $"[ARES] Tiens la zone {_defendMs / 60000.0:0.#} minutes, reste à moins de {_zoneRadius:0} m du centre.",
        OttoEventKind.DataPad => "[ARES] Récupère la tablette de données (touche E) et apporte-la au pylône d'arcportage.",
        OttoEventKind.Payload => $"[ARES] Apporte les {_payloadNeeded} caisses de ravitaillement au pylône d'arcportage (touche E pour les porter).",
        OttoEventKind.Manhunt => "[ARES] Un chef de meute est repéré : traverse sa garde et élimine-le.",
        _ => $"[ARES] Des créatures ont avalé des noyaux de crystite : élimine-les et ramasse les {_coresNeeded} noyaux qu'elles lâchent (touche E).",
    } + (evt.SurpriseBoss ? " Attention : une créature géante approche !" : string.Empty);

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

    private bool ActivateAmbush(OttoEvent evt, uint[] monsters, byte level, CharacterEntity target)
    {
        var side = (float)(_random.NextDouble() * MathF.Tau);
        return SpawnPack(evt, monsters, level, 3 + _random.Next(0, 3) + (evt.Players.Count - 1), evt.Center, 30f, 45f, side, target, evt.Center, false) > 0;
    }

    private bool ActivateRescue(OttoEvent evt, uint[] monsters, byte level)
    {
        var engineer = _engineers[_random.Next(_engineers.Length)];
        var ally = _shard.EntityMan.SpawnCharacter(engineer, evt.Center, level: level);
        if (ally == null)
        {
            return false;
        }

        // Holds on a while, the players are close already
        ally.FightsNpcs = true;
        ally.SetMaxHealth((int)(ally.MaxHealth.Value * 3), true);
        _shard.AI.SetHome(ally, evt.Center);
        evt.Ally = ally;
        var side = (float)(_random.NextDouble() * MathF.Tau);
        return SpawnPack(evt, monsters, level, 3 + _random.Next(0, 2) + (evt.Players.Count - 1), evt.Center, 15f, 25f, side, ally, evt.Center, true) > 0;
    }

    private bool ActivateDefense(OttoEvent evt, ulong now)
    {
        evt.HoldStart = now;
        evt.LastInZone = now;
        evt.NextWave = now + 5_000;
        return true;
    }

    // The creatures of the site carry the cores: each one killed drops one, until there are enough
    private bool ActivateRecovery(OttoEvent evt, uint[] monsters, byte level)
    {
        var count = _coresNeeded + 1 + _random.Next(0, 2) + (evt.Players.Count - 1);
        return SpawnPack(evt, monsters, level, count, evt.Center, 8f, 25f, (float)(_random.NextDouble() * MathF.Tau), null, evt.Center, false) >= _coresNeeded;
    }

    // A creature of the mission just killed drops a crystite core where it fell, while more are needed
    private void DropCores(OttoEvent evt)
    {
        foreach (var dead in evt.Hostiles.Where(n => !n.IsAlive && _shard.Entities.ContainsKey(n.EntityId)))
        {
            if (evt.Cores.Count + evt.Collected >= _coresNeeded)
            {
                return;
            }

            evt.Cores.Add(_shard.EntityMan.SpawnCarryable(CrystiteCoreCarryable, dead.Position + new Vector3(0, 0, 0.5f)));
        }
    }

    // The mission frame for the participants, the "ARES Mission" banner a moment later. Called again when someone joins.
    private void ShowFrame(OttoEvent evt, IEnumerable<INetworkPlayer>? bannerFor = null)
    {
        if (evt.Arc != null)
        {
            _shard.EncounterMan.Remove(evt.Arc);
        }

        var guid = _shard.GetNextGuid((byte)Controller.Encounter);
        var activity = ObjectiveText(evt.Kind);
        evt.Arc = new OttoArc(_shard, guid, evt.Players, activity, (evt.Ally ?? evt.Chief) is { } shown ? new CharacterEntityHealth(shown.AeroEntityId) : null);
        _shard.EncounterMan.Add(guid, evt.Arc);

        var banner = (bannerFor ?? evt.Players).ToList();
        _shard.Post(() =>
        {
            foreach (var player in banner.Where(p => p.CharacterEntity != null))
            {
                RewardHud.Banner(_shard, player, TextAresMission, 5);
            }
        }, BannerDelayMs);
    }

    // ---- Running ------------------------------------------------------------------------------------------------------

    private void UpdateActive(OttoEvent evt, ulong now)
    {
        if (evt.Kind == OttoEventKind.Recovery)
        {
            DropCores(evt);
        }

        evt.Hostiles.RemoveAll(n => !n.IsAlive || !_shard.Entities.ContainsKey(n.EntityId));
        evt.Players.RemoveWhere(p => p.CharacterEntity == null || !_shard.Clients.Values.Contains(p));

        // Whoever comes along joins
        var newcomers = PlayersNear(evt.Center, _joinRange).Where(p => !evt.Players.Contains(p)).ToList();
        if (newcomers.Count > 0)
        {
            foreach (var player in newcomers)
            {
                evt.Players.Add(player);
                Count(player.CharacterEntity.EntityId, evt.Kind, Joined);
                Tell(player, "[ARES] Tu rejoins la mission en cours. " + Briefing(evt).Replace("[ARES] ", string.Empty));
            }

            ShowFrame(evt, newcomers);
        }

        // Nobody around any more: it goes back to waiting, for them or someone else
        if (evt.Players.Any(p => Vector3.Distance(p.CharacterEntity.Position, evt.Center) <= _presenceRange))
        {
            evt.LastPresence = now;
        }
        else if (now - evt.LastPresence > _absenceMs)
        {
            foreach (var player in evt.Players)
            {
                Tell(player, "[ARES] Tu t'es éloigné : la mission est remise en attente, elle redémarrera quand quelqu'un reviendra sur place.");
            }

            Clear(evt);
            evt.State = OttoEventState.Posted;
            evt.PostedAt = now;
            evt.Players.Clear();
            return;
        }

        if (now - evt.ActivatedAt > _activeLifetimeMs)
        {
            Fail(evt, "[ARES] Temps écoulé. Mission échouée.");
            return;
        }

        switch (evt.Kind)
        {
            case OttoEventKind.Ambush:
                if (evt.Hostiles.Count == 0)
                {
                    Succeed(evt);
                }

                break;

            case OttoEventKind.Rescue:
                if (evt.Ally == null || !evt.Ally.IsAlive || !_shard.Entities.ContainsKey(evt.Ally.EntityId))
                {
                    Fail(evt, "[ARES] L'ingénieur de l'Accord est tombé. Mission échouée.");
                }
                else if (evt.Hostiles.Count == 0)
                {
                    Succeed(evt);
                }

                break;

            case OttoEventKind.Defense:
                UpdateDefense(evt, now);
                break;

            case OttoEventKind.DataPad:
            case OttoEventKind.Payload:
                UpdateDelivery(evt);
                if (evt.Delivered >= evt.Needed)
                {
                    Succeed(evt);
                }
                else if (evt.Cores.Count + evt.Delivered < evt.Needed)
                {
                    Fail(evt, "[ARES] La cargaison est perdue. Mission échouée.");
                }

                break;

            case OttoEventKind.Manhunt:
                if (evt.Chief == null || !evt.Chief.IsAlive || !_shard.Entities.ContainsKey(evt.Chief.EntityId))
                {
                    Succeed(evt);
                }

                break;

            case OttoEventKind.Recovery:
                UpdateRecovery(evt);
                if (evt.Collected >= _coresNeeded)
                {
                    Succeed(evt);
                }
                else if (evt.Hostiles.Count == 0 && evt.Cores.Count + evt.Collected < _coresNeeded && now >= evt.NextWave)
                {
                    // Not enough cores left to drop: more creatures come
                    evt.NextWave = now + _recoveryWaveMs;
                    var anyone = evt.Players.First().CharacterEntity;
                    var (monsters, level) = AreaMonsters(anyone);
                    var missing = _coresNeeded - evt.Cores.Count - evt.Collected;
                    SpawnPack(evt, monsters, level, missing + 1, evt.Center, 25f, 40f, (float)(_random.NextDouble() * MathF.Tau), anyone, evt.Center, false);
                    TellParty(evt, "[ARES] D'autres créatures arrivent avec des noyaux.");
                }

                break;
        }
    }

    private void UpdateDefense(OttoEvent evt, ulong now)
    {
        var inZone = evt.Players.Where(p => Vector3.Distance(p.CharacterEntity.Position, evt.Center) <= _zoneRadius).ToList();
        if (inZone.Count > 0)
        {
            evt.LastInZone = now;
        }
        else if (now - evt.LastInZone > _emptyZoneMs)
        {
            Fail(evt, "[ARES] La zone a été abandonnée. Mission échouée.");
            return;
        }

        var held = now - evt.HoldStart;
        if (held >= _defendMs)
        {
            Succeed(evt);
            return;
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
            var anyone = inZone.Count > 0 ? inZone[_random.Next(inZone.Count)].CharacterEntity : evt.Players.First().CharacterEntity;
            var (monsters, level) = AreaMonsters(anyone);
            SpawnPack(evt, monsters, level, 2 + _random.Next(0, 2) + (evt.Players.Count - 1), evt.Center, 35f, 45f, (float)(_random.NextDouble() * MathF.Tau), anyone, evt.Center, false);
        }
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

    // Something to carry (a data pad, supply boxes) near the site, guarded, and an arcporting pylon farther off to bring it to
    private bool ActivateDelivery(OttoEvent evt, uint[] monsters, byte level, uint carryable, int needed)
    {
        var side = (float)(_random.NextDouble() * MathF.Tau);
        if (Spot(evt.Center, 45f, 70f, side, 1.5f) is not { } pylonAt)
        {
            return false;
        }

        for (var i = 0; i < needed; i++)
        {
            if (Spot(evt.Center, 2f, 10f, side + MathF.PI + (i * 1.3f), 0.5f) is { } spot)
            {
                evt.Cores.Add(_shard.EntityMan.SpawnCarryable(carryable, spot + new Vector3(0, 0, 0.3f)));
            }
        }

        if (evt.Cores.Count < needed)
        {
            return false;
        }

        evt.Pylon = _shard.EntityMan.SpawnDeployable(ArcportingPylon, pylonAt, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, side));
        evt.Needed = needed;
        SpawnPack(evt, monsters, level, 3 + _random.Next(0, 2) + (evt.Players.Count - 1), evt.Center, 6f, 15f, side + MathF.PI, null, evt.Center, false);
        return true;
    }

    // A carried item brought to the pylon counts and goes away
    private void UpdateDelivery(OttoEvent evt)
    {
        foreach (var item in evt.Cores.ToList())
        {
            if (!_shard.Entities.ContainsKey(item.EntityId))
            {
                evt.Cores.Remove(item);
                continue;
            }

            if (item.Carrier is not CharacterEntity carrier || evt.Pylon == null || Vector3.Distance(carrier.Position, evt.Pylon.Position) > _deliverRadius)
            {
                continue;
            }

            _shard.Carryables.Drop(carrier);
            evt.Cores.Remove(item);
            _shard.EntityMan.Remove(item);
            evt.Delivered++;
            if (evt.Needed > 1)
            {
                TellParty(evt, $"[ARES] Caisses livrées : {evt.Delivered}/{evt.Needed}");
            }
        }
    }

    // A chief of the area's creatures, tougher and a few levels up, with its guards around
    private bool ActivateManhunt(OttoEvent evt, uint[] monsters, byte level)
    {
        var chiefType = monsters[_random.Next(monsters.Length)];
        if (Spot(evt.Center, 0f, 6f, 0f, BodySize.ForMonster(chiefType).Radius) is not { } at)
        {
            return false;
        }

        var chief = _shard.EntityMan.SpawnCharacter(chiefType, at, level: (byte)Math.Min(50, level + _chiefExtraLevels));
        if (chief == null)
        {
            return false;
        }

        chief.SetMaxHealth((int)(chief.MaxHealth.Value * _chiefHealthFactor), true);
        _shard.AI.SetHome(chief, evt.Center);
        evt.Chief = chief;
        evt.Hostiles.Add(chief);
        SpawnPack(evt, monsters, level, 4 + _random.Next(0, 2) + (evt.Players.Count - 1), evt.Center, 8f, 18f, (float)(_random.NextDouble() * MathF.Tau), null, evt.Center, false);
        return true;
    }

    // ---- Ending -------------------------------------------------------------------------------------------------------

    // Takes away the frame, the creatures, the cores and the engineer
    private void Clear(OttoEvent evt)
    {
        if (evt.Arc != null)
        {
            _shard.EncounterMan.Remove(evt.Arc);
            evt.Arc = null;
        }

        foreach (var npc in evt.Hostiles.Where(n => _shard.Entities.ContainsKey(n.EntityId)))
        {
            _shard.EntityMan.Remove(npc);
        }

        evt.Hostiles.Clear();
        foreach (var core in evt.Cores.Where(c => _shard.Entities.ContainsKey(c.EntityId)))
        {
            _shard.EntityMan.Remove(core);
        }

        evt.Cores.Clear();
        evt.Collected = 0;
        evt.Delivered = 0;
        evt.Chief = null;
        evt.SurpriseBoss = false;
        if (evt.Pylon != null && _shard.Entities.ContainsKey(evt.Pylon.EntityId))
        {
            _shard.EntityMan.Remove(evt.Pylon);
        }

        evt.Pylon = null;
        if (evt.Ally is { } ally && _shard.Entities.ContainsKey(ally.EntityId))
        {
            _shard.EntityMan.Remove(ally);
        }

        evt.Ally = null;
    }

    private void Fail(OttoEvent evt, string why)
    {
        TellParty(evt, why);
        var failed = evt.Players.ToList();
        Clear(evt);
        _events.Remove(evt);
        _shard.Post(() =>
        {
            foreach (var player in failed.Where(p => p.CharacterEntity != null))
            {
                RewardHud.Banner(_shard, player, TextMissionFailed);
            }
        }, BannerDelayMs);
    }

    private void Succeed(OttoEvent evt)
    {
        Cleared++;
        var winners = evt.Players.Where(p => p.CharacterEntity != null && Vector3.Distance(p.CharacterEntity.Position, evt.Center) <= _rewardRange).ToList();
        var squad = winners.Count > 1;
        var (ores, _, _) = Resources.ResourceMap.At(_shard, evt.Center);
        var seconds = MathF.Floor((_shard.CurrentTimeLong - evt.ActivatedAt) / 1000f);

        // The rescued engineer stays a moment before going
        var ally = evt.Ally;
        evt.Ally = null;
        Clear(evt);
        _events.Remove(evt);
        if (ally != null)
        {
            _shard.Post(() =>
            {
                if (_shard.Entities.ContainsKey(ally.EntityId))
                {
                    _shard.EntityMan.Remove(ally);
                }
            }, 20_000UL);
        }

        foreach (var player in winners)
        {
            Count(player.CharacterEntity.EntityId, evt.Kind, Completed);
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

    // ---- Preferences --------------------------------------------------------------------------------------------------

    private static void Count(ulong characterId, OttoEventKind kind, int stat)
    {
        lock (_preferences)
        {
            if (!_preferences.TryGetValue(characterId, out var stats))
            {
                stats = new int[KindCount, 4];
                _preferences[characterId] = stats;
            }

            stats[(int)kind, stat]++;
        }
    }

    // The kinds a player joins and finishes weigh more, the ones they leave waiting weigh less, none ever disappears
    private OttoEventKind PickKind(ulong characterId)
    {
        var weights = new float[KindCount];
        lock (_preferences)
        {
            _preferences.TryGetValue(characterId, out var stats);
            for (var k = 0; k < KindCount; k++)
            {
                weights[k] = stats == null ? 1f : MathF.Max(0.25f, (1f + stats[k, Joined] + (2f * stats[k, Completed])) / (1f + (1.5f * stats[k, Ignored])));
            }
        }

        var roll = (float)_random.NextDouble() * weights.Sum();
        for (var k = 0; k < KindCount; k++)
        {
            roll -= weights[k];
            if (roll <= 0f)
            {
                return (OttoEventKind)k;
            }
        }

        return OttoEventKind.Ambush;
    }

    /// <summary>What a player did with the missions, for the otto command</summary>
    public static string PreferencesOf(ulong characterId)
    {
        lock (_preferences)
        {
            if (!_preferences.TryGetValue(characterId, out var stats))
            {
                return "Otto ne te connaît pas encore : aucune mission proposée.";
            }

            return string.Join(" | ", Enumerable.Range(0, KindCount).Select(k =>
                $"{KindName((OttoEventKind)k)} : {stats[k, Offered]} proposée(s), {stats[k, Ignored]} ignorée(s), {stats[k, Joined]} rejointe(s), {stats[k, Completed]} réussie(s)"));
        }
    }

    // ---- Assistant ----------------------------------------------------------------------------------------------------

    // What a player can ask for: the words, the label of the waypoint and how to tell such a place
    private static readonly (string[] Words, string Label, Func<IEntity, bool> Is)[] _places =
    [
        (["garage"], "Garage de battleframe", e => e is DeployableEntity { Type: 44 }),
        (["station", "battleframe"], "Station de battleframe", e => e is DeployableEntity { Type: 1 or 167 or 395 }),
        (["planeur", "glider", "pad"], "Glider Pad", e => e is DeployableEntity { Type: 372 or 3677 }),
        (["imprimante", "printer", "fabrication", "craft"], "Imprimante moléculaire", e => e is DeployableEntity { Type: 446 }),
        (["marche", "marché", "market"], "Terminal du marché", e => e is DeployableEntity { Type: 1249 }),
        (["teleportal", "teleporteur", "téléporteur"], "Téléportail", e => e is DeployableEntity { Type: 3689 }),
        (["apparence", "newyou", "coiffeur"], "New You", e => e is DeployableEntity { Type: 676 }),
        (["tour", "watchtower"], "Tour de guet", e => e is DeployableEntity { Type: 799 }),
        (["marchand", "vendeur", "boutique", "shop"], "Marchand", e => e is CharacterEntity { Interaction.Type: InteractionType.Vendor }),
    ];

    public static string PlaceWords => string.Join(", ", _places.Select(p => p.Words[0])) + ", mission";

    /// <summary>The nearest place of a kind: a waypoint on the map and its direction in the chat (the otto command)</summary>
    public string Find(INetworkPlayer player, string what)
    {
        var me = player.CharacterEntity;
        var word = what.ToLowerInvariant();
        if (word is "mission" or "missions")
        {
            var mission = _events.Where(e => e.State == OttoEventState.Posted || e.Players.Contains(player)).OrderBy(e => Vector3.Distance(e.Center, me.Position)).FirstOrDefault();
            return mission == null ? "Aucune mission ARES dans le coin pour l'instant." : Guide(player, $"Mission ARES : {KindName(mission.Kind)}", mission.Center);
        }

        var place = _places.FirstOrDefault(p => p.Words.Any(w => word.StartsWith(w, StringComparison.Ordinal)));
        if (place.Words == null)
        {
            return $"Je ne connais pas « {what} ». Essaie : {PlaceWords}.";
        }

        var nearest = _shard.Entities.Values.Where(e => e != me && place.Is(e)).OrderBy(e => Vector3.DistanceSquared(e.Position, me.Position)).FirstOrDefault();
        return nearest == null ? $"Pas de {place.Label.ToLowerInvariant()} dans cette zone." : Guide(player, place.Label, nearest.Position);
    }

    private string Guide(INetworkPlayer player, string label, Vector3 at)
    {
        var me = player.CharacterEntity;
        _guides[me.EntityId] = (label, at, _shard.CurrentTimeLong + _guideMs);
        return $"{label} : {Direction(me.Position, at)}, à {Vector3.Distance(me.Position, at):0} m. Un point est posé sur ta carte.";
    }

    // The objective of a kind of mission, as the game words it
    private static uint ObjectiveText(OttoEventKind kind) => kind switch
    {
        OttoEventKind.Rescue => TextProtectEngineer,
        OttoEventKind.Defense => TextDefendZone,
        OttoEventKind.Recovery => TextRetrieveCrystals,
        OttoEventKind.DataPad => TextRetrieveDatapads,
        OttoEventKind.Payload => TextRetrieveShipment,
        OttoEventKind.Manhunt => TextEliminateTarget,
        _ => TextAmbush,
    };

    // ---- Map markers --------------------------------------------------------------------------------------------------

    // The game's own map markers (no client mod): the posted ARES missions around the player, the objectives of the one
    // they take part in, the story step and the assistant's waypoint. Sent again when they changed.
    private void SendNativeMarkers(INetworkPlayer player)
    {
        var me = player.CharacterEntity;
        var markers = new List<AeroMessages.GSS.Character.Controller.PersonalMapMarkerData>();
        if (_shard.Story != null)
        {
            markers.AddRange(_shard.Story.NativeMarkersFor(player));
        }

        if (_guides.TryGetValue(me.EntityId, out var guide))
        {
            markers.Add(NativeMapMarkers.Make(NativeMapMarkers.Waypoint, TextWaypoint, 0, guide.At, _guideMarkerId, me.EntityId));
        }

        foreach (var evt in _events)
        {
            if (evt.State == OttoEventState.Posted)
            {
                if (Vector3.Distance(evt.Center, me.Position) <= _offerVisibleRange && markers.Count < _maxNativeMarkers)
                {
                    markers.Add(NativeMapMarkers.Make(NativeMapMarkers.AresMission, TextAresMission, ObjectiveText(evt.Kind), evt.Center, evt.MarkerId, evt.MarkerId));
                }

                continue;
            }

            if (!evt.Players.Contains(player))
            {
                continue;
            }

            var arc = evt.Arc?.EntityId ?? evt.MarkerId;
            var objective = ObjectiveText(evt.Kind);
            switch (evt.Kind)
            {
                case OttoEventKind.Ambush:
                    markers.AddRange(evt.Hostiles.Take(1).Select(h => NativeMapMarkers.Make(NativeMapMarkers.Eliminate, objective, 0, h.Position, arc, h.EntityId)));
                    break;
                case OttoEventKind.Rescue when evt.Ally != null:
                    markers.Add(NativeMapMarkers.Make(NativeMapMarkers.Defend, TextAccordEngineer, objective, evt.Ally.Position, arc, evt.Ally.EntityId));
                    break;
                case OttoEventKind.Defense:
                    markers.Add(NativeMapMarkers.Make(NativeMapMarkers.Defend, objective, 0, evt.Center, arc, evt.MarkerId));
                    break;
                case OttoEventKind.Recovery:
                    markers.AddRange(evt.Cores.Take(_maxItemMarkers).Select(c => NativeMapMarkers.Make(NativeMapMarkers.SupplyCache, TextCrystiteCore, objective, c.Position, arc, c.EntityId)));
                    break;
                case OttoEventKind.DataPad or OttoEventKind.Payload:
                    var item = evt.Kind == OttoEventKind.DataPad ? TextAccordDatapad : TextBoxOfSupplies;
                    markers.AddRange(evt.Cores.Where(c => c.Carrier == null).Take(_maxItemMarkers).Select(c => NativeMapMarkers.Make(NativeMapMarkers.SupplyCache, item, objective, c.Position, arc, c.EntityId)));
                    if (evt.Pylon != null)
                    {
                        markers.Add(NativeMapMarkers.Make(NativeMapMarkers.Reach, TextArcportingPylon, objective, evt.Pylon.Position, arc, evt.Pylon.EntityId));
                    }

                    break;
                case OttoEventKind.Manhunt when evt.Chief != null:
                    markers.Add(NativeMapMarkers.Make(NativeMapMarkers.BountyTarget, objective, 0, evt.Chief.Position, arc, evt.Chief.EntityId));
                    break;
            }
        }

        var key = string.Join(";", markers.Select(m => $"{m.MarkerType}|{m.TitleId}|{m.DescriptionId}|{m.EncounterId.Backing}|{m.EncounterMarkerId.Backing}|{MathF.Round(m.Position.X / 5f)}|{MathF.Round(m.Position.Y / 5f)}"));
        if (_nativeSent.TryGetValue(me.EntityId, out var sent) ? sent == key : markers.Count == 0)
        {
            return;
        }

        _nativeSent[me.EntityId] = key;
        me.SetOwnedMapMarkers(NativeOwner, markers);
    }


    // Each player's points on the map (the client component that shows Crash Down's markers): the posted missions around
    // them and the details of the one they take part in, sent when they changed
    private void SendAllMarkers()
    {
        foreach (var player in Players())
        {
            SendNativeMarkers(player);
            var me = player.CharacterEntity;
            var markers = new List<(string Label, Vector3 At)>();
            if (_shard.Story != null)
            {
                markers.AddRange(_shard.Story.MarkersFor(player));
            }

            if (_guides.TryGetValue(me.EntityId, out var guide))
            {
                if (_shard.CurrentTimeLong > guide.Until || Vector3.Distance(me.Position, guide.At) < 12f)
                {
                    _guides.Remove(me.EntityId);
                }
                else
                {
                    markers.Add((guide.Label, guide.At));
                }
            }

            foreach (var evt in _events)
            {
                if (evt.State == OttoEventState.Posted)
                {
                    if (Vector3.Distance(evt.Center, me.Position) <= _offerVisibleRange)
                    {
                        markers.Add(($"Mission ARES : {KindName(evt.Kind)}", evt.Center));
                    }

                    continue;
                }

                if (!evt.Players.Contains(player))
                {
                    continue;
                }

                switch (evt.Kind)
                {
                    case OttoEventKind.Ambush:
                        markers.AddRange(evt.Hostiles.Take(1).Select(h => ("Embuscade", h.Position)));
                        break;
                    case OttoEventKind.Rescue when evt.Ally != null:
                        markers.Add(("Ingénieur de l'Accord", evt.Ally.Position));
                        break;
                    case OttoEventKind.Defense:
                        markers.Add(("Zone à défendre", evt.Center));
                        break;
                    case OttoEventKind.Recovery:
                        markers.AddRange(evt.Cores.Select(c => ("Noyau de crystite", c.Position)));
                        break;
                    case OttoEventKind.DataPad or OttoEventKind.Payload:
                        markers.AddRange(evt.Cores.Where(c => c.Carrier == null).Select(c => (evt.Kind == OttoEventKind.DataPad ? "Tablette de données" : "Caisse de ravitaillement", c.Position)));
                        if (evt.Pylon != null)
                        {
                            markers.Add(("Pylône d'arcportage", evt.Pylon.Position));
                        }

                        break;
                    case OttoEventKind.Manhunt when evt.Chief != null:
                        markers.Add(("Chef de meute", evt.Chief.Position));
                        break;
                }
            }

            var key = string.Join(";", markers.Select(m => $"{m.Label}|{MathF.Round(m.At.X / 5f)}|{MathF.Round(m.At.Y / 5f)}"));
            if (_markersSent.TryGetValue(me.EntityId, out var sent) && sent == key)
            {
                continue;
            }

            // Nothing sent yet and nothing to show: leave the client's markers alone (Crash Down's, in its own zone)
            if (!_markersSent.ContainsKey(me.EntityId) && markers.Count == 0)
            {
                continue;
            }

            _markersSent[me.EntityId] = key;
            var list = markers.Select(m => new { label = m.Label, x = MathF.Round(m.At.X, 1), y = MathF.Round(m.At.Y, 1), z = MathF.Round(m.At.Z, 1) }).ToArray();
            CraftingService.SendUi(_shard, player, new { r = "markers", list });
        }
    }

    // ---- Helpers ------------------------------------------------------------------------------------------------------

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
    DataPad,
    Payload,
    Manhunt,
}

public enum OttoEventState
{
    /// <summary>Waiting at its site for someone to come</summary>
    Posted,

    /// <summary>Running</summary>
    Active,
}

public sealed class OttoEvent(OttoEventKind kind, Vector3 center, ulong postedAt)
{
    public OttoEventKind Kind { get; } = kind;

    public Vector3 Center { get; } = center;

    public OttoEventState State { get; set; } = OttoEventState.Posted;

    public ulong PostedAt { get; set; } = postedAt;

    public ulong ActivatedAt { get; set; }

    /// <summary>The player it was posted for</summary>
    public ulong OfferedTo { get; init; }

    /// <summary>Its markers on the map belong to this id while it waits (then to its mission frame)</summary>
    public ulong MarkerId { get; init; }

    /// <summary>Somebody started it at least once</summary>
    public bool EverJoined { get; set; }

    public ulong LastPresence { get; set; }

    /// <summary>Who takes part: those at the site when it started and those who came along</summary>
    public HashSet<INetworkPlayer> Players { get; } = [];

    public OttoArc? Arc { get; set; }

    public List<CharacterEntity> Hostiles { get; } = [];

    public CharacterEntity? Ally { get; set; }

    public List<CarryableEntity> Cores { get; } = [];

    public int Collected { get; set; }

    public int Delivered { get; set; }

    public int Needed { get; set; }

    public DeployableEntity? Pylon { get; set; }

    public CharacterEntity? Chief { get; set; }

    public bool SurpriseBoss { get; set; }

    public ulong HoldStart { get; set; }

    public ulong LastInZone { get; set; }

    public ulong NextWave { get; set; }

    public ulong LastAnnounce { get; set; } = ulong.MaxValue;
}
