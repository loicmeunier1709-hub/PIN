using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Aero.Gen;
using AeroMessages.GSS.Generic;
using AeroMessages.GSS.Generic.Event.EncounterView;
using GameServer.Entities;
using GameServer.Entities.Carryable;
using GameServer.Entities.Character;
using GameServer.Entities.Deployable;
using GameServer.Entities.Vehicle;
using AeroMessages.GSS;
using AeroMessages.GSS.Character.Event;
using GameServer.Enums;
using GameServer.Extensions;
using GameServer.Protocol;
using GameServer.Systems.Crafting;
using GameServer.Systems.Dialog;

namespace GameServer.Systems.Encounters.Encounters;

/// <summary>
///     Campaign chapter 1, Crash Down (zone 1003, Harvester Island), rebuilt from a recording of the mission: Slingshot
///     flies the player in, Aero finds Oilspill and Rivers at their crashed dropship, the player holds off waves of
///     Melded creatures, brings parts for the repair, clears the debris off the stabilizer and the dropship leaves.
///     The objects, NPCs, texts and voiced lines are the mission's own from the SDB; where things stand on the island
///     is this server's guess, <c>crashdown here</c> moves the crash site to the player and starts over.
/// </summary>
public class CrashDown : BaseEncounter, IInteractionHandler
{
    public const uint ZoneId = 1003;

    // The mission's own SDB records
    public static uint DropshipType = 1042;      // Oilspill's Dropship (Mission03CrashShip 3087 is invisible in this client); crashdown modele <id> to compare
    private const uint CrateType = 2192;         // Mining Crates, where the explosives are
    private const uint ExplosivesType = 38;      // Explosives (carryable)
    private const uint WallType = 4261;          // _Wall: invisible, solid for the client (8 x 0.6 x 10 m, x1.25), the wreck's hitbox
    private const uint BlastType = 1782;         // Research Station Dummy Explosion, the blast of the charge (effect only)
    private const uint ChargeType = 1586;        // _Explosive, the charge planted on the door
    private const uint PlantSpotType = 3362;     // Plant Explosive, an invisible spot on the door (E with the explosives)
    private const uint PartType = 141;           // Harvester Part (carryable)
    private const uint OilspillMonster = 1059;
    private const uint RiversMonster = 1221;
    private const uint HarvesterType = 439;      // _Harvester Drill, the parts come from them
    private const uint BossMonster = 2840;       // Melding Ultra Culex
    private static readonly uint[] Bugs = [528, 554, 554, 326, 327]; // Melded Aranha and Culex, Chosen troopers

    // The objectives of the 1.6 version of the mission, the one of this client
    private const uint ArcName = 211629;         // Accord Mission: Crash Down
    private const uint TextWaitLand = 735719;    // Wait to Land
    private const uint TextInvestigate = 218244; // Locate the Distress Signal
    private const uint TextDefend = 748403;      // Defend Oilspill's Dropship
    private const uint TextPickExplosives = 346590; // Pick up Explosive from Cache (as in the 1.6 mission)
    private const uint TextPlant = 217325;       // Plant Explosives on the Dropship
    private const uint TextMeet = 212547;        // Meet Oilspill
    private const uint TextParts = 748407;       // Pick up Part from Harvester
    private const uint TextTakePart = 748408;    // Take Part to Oilspill's Location
    private const uint TextBoss = 748410;        // Defeat the Melded Ultra Culex
    private const uint TextEscape = 748412;      // Escape into Oilspill's Dropship
    private const uint TextRepair = 218431;      // Repair the dropship

    // Voiced lines of the mission (dbdialogdata::DialogScript)
    private const uint LineFlight = 20168;       // Slingshot: Melding transit complete... (5 lines)
    private const uint LineApproach = 20174;     // Slingshot: putting her down on the roof, 5 seconds until touchdown
    private const uint LineTouchdown = 20176;    // Slingshot: Touchdown, go, go, go!
    private const uint LineSignal = 20178;       // Aero: the signal comes from the crashed dropship
    private const uint LineRivers = 20180;       // Rivers: get us out! Oilspill: the door's jammed. Aero: mining crates nearby
    private const uint LineTryCharges = 20079;   // Aero: those charges might work, try them on the dropship door
    private const uint LineCharges = 20184;      // Aero: 4 minutes safety delay, creatures converging
    private const uint LineAlmost = 20196;       // Aero: almost there...
    private const uint LineFreed = 20197;        // Rivers: about time! ... Oilspill explains the repair, the parts
    private const uint LineWave = 20223;         // Aero: another wave
    private static readonly uint[] LinesPraise = [20219, 20220];
    private const uint LineShoot = 20221;        // Rivers: shoot the bugs
    private static readonly uint[] LinesPart = [20212, 20213, 20214, 20215, 20216, 20217];
    private const uint LineShipRunning = 20218;
    private const uint LineStabilizerOilspill = 20231;
    private const uint LineStabilizerAero = 20232;
    private const uint LineLeave = 20236;          // Aero: Punch it, Oilspill!

    // Slingshot's flight in: the players ride an Accord dropship from far over the Melding down to the landing spot
    public static ushort ShipType = 13;          // vcs::VehicleInfo 13, Accord Dropship (6 passengers)
    // Voice clip lengths (from the banks): Slingshot's chat 20168-20172 ~ 33 s, then 20174 (4 s) + 20175 (5 s,
    // "5 seconds until touchdown. 4, 3, 2, 1...") ends exactly when the ship touches down, then 20176 "Touchdown!"
    // Timed on the 1.7 recording: Slingshot's chat starts 2 s in, "I'm going to put her down on the roof" 51 s in,
    // "5 seconds until touchdown" 66 s in and "Touchdown, go, go, go!" when the ship sets down, 74 s in
    private const ulong FlightMs = 74_000;
    private const ulong ApproachLeadMs = 23_000;
    private const ulong ShipTickMs = 100;
    private const float FlightDistance = 650f;
    private const float FlightHeight = 110f;
    private const float HoverHeight = 30f;
    private const float ShipHover = 3f;          // stays above the trees' roots instead of sinking into them

    // How the crashed dropship lies, adjustable in game with crashdown tilt / rot / lift
    public static float SiteYawDeg = 35f;
    public static float SiteTiltDeg = 0f;
    public static float SiteLift = 0f;
    // The tunable numbers come from the crash-down entry of zones/1003/encounters.json (settings), defaults in CrashDownSettings
    private int MaxBugsAlive => (int)_layout.Settings.MaxAlive;
    private const float GuardRadius = 25f;       // a wave point this close to a part guards it instead
    private int GuardsPerPoint => (int)_layout.Settings.GuardsPerPoint;
    private const float EscapeRadius = 7f;

    private int PartsNeeded => (int)Math.Max(1u, _layout.Settings.PartsNeeded);   // 1.7: "0/10 Repair Parts Collected"
    private ulong DarkslipMs => _layout.Settings.DarkslipSeconds * 1000UL;   // "Darkslip Arrival Time", 7 minutes for the parts
    private ulong LeaveMs => _layout.Settings.LeaveSeconds * 1000UL;   // "Dropship Leaves in", 2 minutes to get on board
    private const uint LineBossArrives = 22383;  // Aero: Oh, my God- What the hell is that? (then: new plan, don't get eaten)
    private const uint LineGetOnBoard = 20235;   // Oilspill: C'mon, get on board! We don't have much time!
    private const uint LineLastPart = 20217;     // Oilspill: Almost there! We just need one last part!
    private static readonly uint[] Chosen = [326, 327]; // the Chosen platoon of the repair
    private const ulong BossFallbackMs = 360_000;
    private ulong DefendFullMs => _layout.Settings.DefendSeconds * 1000UL;
    public static bool Fast;

    // Squad and difficulty scaling (the 1.7 instance adapted to the squad, and had a Hardcore mode at max level).
    // Not the original numbers, which only lived on the live server: tune them with tests.
    public static bool Hardcore;                 // crashdown hardcore: monsters at level 40, more of them, faster waves
    private byte HardcoreLevel => _layout.Settings.HardcoreLevel;
    private int ExtraAlivePerPlayer => (int)_layout.Settings.ExtraAlivePerPlayer;
    private float HealthPerExtraPlayer => _layout.Settings.HealthPerExtraPlayer;   // +50 % health per extra squad member
    private ulong DefendMs => Fast ? 30_000 : DefendFullMs;   // crashdown vite: 30 s of defence instead of 4 min, for testing
    private ulong WaveMs => _layout.Settings.WaveSeconds * 1000UL;
    private ulong RepairWaveMs => _layout.Settings.RepairWaveSeconds * 1000UL;
    private const float SiteRadius = 15f;
    private const float DeliverRadius = 8f;
    private const float AttackRange = 12f;
    private const float DamagePerBugPerSecond = 0.6f; // percent of the dropship's health

    private static readonly Random Rng = new();

    private readonly HashSet<INetworkPlayer> _viewers = [];
    private readonly ArcView _arcView = new();
    private readonly List<CharacterEntity> _bugs = [];
    private readonly List<CarryableEntity> _parts = [];
    private readonly List<DeployableEntity> _walls = [];
    private Vector3 _spawn;
    private Vector3 _drop;
    private CrashDownLayout _layout = new();
    private Vector3 _door;
    private CarryableEntity _explosives;
    private DeployableEntity _crate;
    private DeployableEntity _charge;
    private DeployableEntity _plantSpot;
    private ulong _explosivesLost;
    private bool _almostSaid;
    private bool _chargesSaid;
    private ulong _darkslipAt;
    private ulong _now;
    private ulong _nextLayoutCheck;
    private DateTime _layoutWrite;
    private int _lastTimerSaid = -1;
    private readonly List<CharacterEntity> _guards = [];
    private readonly HashSet<string> _guardsSpawned = [];
    private Vector3 _site;
    private DeployableEntity _dropship;
    private CharacterEntity _oilspill;
    private CharacterEntity _rivers;
    private CharacterEntity _boss;
    private Phase _phase = Phase.Waiting;
    private ulong _phaseStart;
    private ulong _nextWave;
    private int _wave;
    private int _delivered;
    private uint _arcActivity;
    private bool _arcShown;
    private int _lastCountdown = -1;
    private ulong _lastDelivery;
    private float _dropshipHealth = 100f;
    private int _healthWarned = 100;
    private ulong _lastDamageTick;
    private string _markersSent = string.Empty;
    private VehicleEntity _ship;
    private readonly List<CharacterEntity> _riders = [];
    private Vector3 _shipStart;
    private Vector3 _shipLand;
    private Quaternion _shipFacing;
    private ulong _flightStart;
    private ulong _lastShipTick;
    private bool _landed;
    private int _landingCountdown = -1;

    public CrashDown(IShard shard, ulong entityId, Vector3 spawn)
        : base(shard, entityId, [])
    {
        _spawn = spawn;
        ApplyLayout();
    }

    // Reads the positions placed in Blender, the guesses of this server where nothing is placed
    private void ApplyLayout()
    {
        _layout = CrashDownLayout.Load(Shard, ZoneId);
        _layoutWrite = CrashDownLayout.LastWrite(Shard, ZoneId);
        if (_layout.First("epave") is { Model: > 0 } chosen)
        {
            DropshipType = chosen.Model; // the wreck model picked in Blender
        }
        _site = _layout.First("epave")?.Position ?? Walkable(_spawn + new Vector3(-8f, 60f, 0f));
    }

    private enum Phase
    {
        Waiting,
        Arrival,
        Investigate,
        Explosives,
        Defend,
        Repair,
        Meet,
        Boss,
        Escape,
        Done,
    }

    // Length of the story lines, measured in the game's own voice files (sum of every line of the dialog script, + 0.5 s).
    // While one of them plays, the new objective, its banner and its map markers wait, like in 1.7: Slingshot asks for
    // the explosives first, then the objective and the cache marker show up.
    private static readonly Dictionary<uint, ulong> StoryLineMs = new()
    {
        [20168] = 27_100, [20174] = 9_500, [20176] = 8_900, [20178] = 4_900, [20180] = 10_300, [20079] = 3_700,
        [20184] = 8_900, [20197] = 56_300, [22383] = 3_000, [20234] = 4_200, [20235] = 3_200,
    };

    private ulong _talkUntil;
    private uint _shownActivity;
    private uint _pendingBanner;

    private bool Talking => Shard.CurrentTimeLong < _talkUntil;

    // What the arc frame shows: the current objective once the story line that introduces it is over
    private uint ShownActivity
    {
        get
        {
            if (!Talking && _shownActivity != _arcActivity)
            {
                _shownActivity = _arcActivity;
                if (_pendingBanner != 0)
                {
                    Banner(_pendingBanner);
                    _pendingBanner = 0;
                }
            }

            return _shownActivity;
        }
    }

    private IEnumerable<INetworkPlayer> Players => Shard.Clients.Values.Where(p => p.CharacterEntity != null && p.CanReceiveGSS);

    private int Squad => Math.Max(1, Players.Count());

    private int MaxAlive => MaxBugsAlive + (ExtraAlivePerPlayer * (Squad - 1)) + (Hardcore ? 3 : 0);

    private int GuardsAtPoint => Math.Min(8, GuardsPerPoint + (Squad - 1) + (Hardcore ? 2 : 0));

    // Every mission enemy goes through here: Hardcore level, and more health the bigger the squad
    private CharacterEntity SpawnEnemy(uint monster, Vector3 position, byte level)
    {
        var npc = Shard.EntityMan.SpawnCharacter(monster, position, level: Hardcore ? (byte)Math.Max(level, HardcoreLevel) : level);
        if (npc != null && Squad > 1)
        {
            var scaled = (int)(npc.MaxHealth.Value * (1f + (HealthPerExtraPlayer * (Squad - 1))));
            npc.SetMaxHealth(scaled, true);
        }

        return npc;
    }

    /// <summary>Starts the mission over, with the crash site at a new place when one is given</summary>
    public string Restart(Vector3? site)
    {
        Cleanup();
        ApplyLayout();
        if (site is { } at)
        {
            _site = Walkable(at);
        }

        _phase = Phase.Waiting;
        _delivered = 0;
        _wave = 0;
        _dropshipHealth = 100f;
        _healthWarned = 100;
        return $"Crash Down recommence, épave à [{_site.X:0}, {_site.Y:0}, {_site.Z:0}].";
    }

    public string Describe() => $"Crash Down : {_phase}, épave à [{_site.X:0}, {_site.Y:0}, {_site.Z:0}], pièces {_delivered}/{PartsNeeded}, vague {_wave}, escouade {Squad} joueur(s){(Hardcore ? ", HARDCORE" : string.Empty)} (max {MaxAlive} ennemis en vie, {GuardsAtPoint} gardes par pièce)";

    public override void OnUpdate(ulong currentTime)
    {
        _now = currentTime;
        if (currentTime >= _nextLayoutCheck)
        {
            // A new export from Blender (or a crashdown command): applied at once, without restarting the mission
            _nextLayoutCheck = currentTime + 2_000;
            if (CrashDownLayout.LastWrite(Shard, ZoneId) != _layoutWrite)
            {
                LiveReload();
            }
        }
        _bugs.RemoveAll(npc => !npc.IsAlive || !Shard.Entities.ContainsKey(npc.EntityId));
        foreach (var gone in _goals.Keys.Where(id => !Shard.Entities.ContainsKey(id)).ToList())
        {
            _goals.Remove(gone);
        }
        Fly(currentTime);
        switch (_phase)
        {
            case Phase.Waiting:
                if (Players.Any())
                {
                    Begin(currentTime);
                }

                break;
            case Phase.Arrival:
                LandingCountdown(currentTime);
                if (currentTime - _phaseStart >= FlightMs + 5_000 && _arcActivity == TextWaitLand)
                {
                    SetPhase(Phase.Investigate, currentTime, TextInvestigate);
                    SpawnSite();
                    Say(LineSignal);
                }

                break;
            case Phase.Investigate:
                if (Players.Any(p => Vector3.Distance(p.CharacterEntity.Position, _site) <= SiteRadius))
                {
                    // Oilspill and Rivers are stuck inside, the door is jammed: blow it open
                    Say(LineRivers);
                    SetPhase(Phase.Explosives, currentTime, TextPickExplosives);
                    SpawnExplosives();
                }

                break;
            case Phase.Explosives:
                Explosives(currentTime);
                break;
            case Phase.Defend:
                Waves(currentTime, WaveMs, 2 + (_wave / 2));
                Countdown(currentTime, DefendMs);
                if (DamageDropship(currentTime))
                {
                    break;
                }

                if (!_almostSaid && currentTime - _phaseStart >= DefendMs - 25_000)
                {
                    _almostSaid = true;
                    Say(LineAlmost);
                }

                if (currentTime - _phaseStart >= DefendMs)
                {
                    Detonate(currentTime);
                }

                break;
            case Phase.Meet:
                if (Players.Any(p => Vector3.Distance(p.CharacterEntity.Position, _oilspill?.Position ?? _site) <= DeliverRadius))
                {
                    SetPhase(Phase.Repair, currentTime, TextParts);

                    // 1.7: the Darkslip countdown starts once Oilspill has explained the repair (about 20 s)
                    _darkslipAt = currentTime + RepairBriefingMs + DarkslipMs;
                    _lastTimerSaid = -1;
                    SpawnParts();
                    _lastDelivery = currentTime;
                    _nextWave = currentTime + RepairWaveMs;
                }

                break;
            case Phase.Repair:
                Waves(currentTime, RepairWaveMs, 2);
                if (DamageDropship(currentTime))
                {
                    break;
                }

                Deliveries(currentTime);
                ReplaceLostParts(currentTime);
                TimerChat(currentTime, _darkslipAt, "Arrivée de la Darkslip");
                _arcActivity = Players.Any(p => Shard.Carryables.CarriedBy(p.CharacterEntity)?.Type == PartType) ? TextTakePart : TextParts;
                if (_delivered >= PartsNeeded)
                {
                    // 1.7: the ship is fixed, then the Melded Ultra Culex shows up while the Darkslip comes closer
                    foreach (var part in _parts.Where(p => Shard.Entities.ContainsKey(p.EntityId)).ToList())
                    {
                        Shard.EntityMan.Remove(part);
                    }

                    _parts.Clear();
                    // 1.7: Aero spots it, Oilspill changes plans, and the Culex shows up some 10 s later
                    Say(LineBossArrives);
                    SetPhase(Phase.Boss, currentTime, TextBoss);
                    _boss = null;
                    _bossDueAt = currentTime + BossDelayMs;
                }

                break;
            case Phase.Boss:
                TimerChat(currentTime, _darkslipAt, "Arrivée de la Darkslip");
                if (_boss == null && _bossDueAt != 0)
                {
                    if (currentTime < _bossDueAt)
                    {
                        break;
                    }

                    _bossDueAt = 0;
                    _boss = SpawnBoss();
                    break;
                }

                if (_boss == null || !_boss.IsAlive || !Shard.Entities.ContainsKey(_boss.EntityId) || currentTime - _phaseStart >= BossFallbackMs)
                {
                    Say(LineGetOnBoard);
                    SetPhase(Phase.Escape, currentTime, TextEscape);
                    _lastTimerSaid = -1;
                }

                break;
            case Phase.Escape:
                TimerChat(currentTime, _phaseStart + LeaveMs, "La navette part dans");
                if (Players.Any(p => Vector3.Distance(p.CharacterEntity.Position, _oilspill?.Position ?? _site) <= EscapeRadius || Vector3.Distance(p.CharacterEntity.Position, _site) <= EscapeRadius) || currentTime - _phaseStart >= LeaveMs)
                {
                    Finish(currentTime);
                }

                break;
        }

        SyncDropshipHealth();
        UpdateArcFrame();
        UpdateHudTimer(currentTime);
        UpdateMarkers();
    }

    private void Begin(ulong currentTime)
    {
        _missionStart = currentTime;
        SetPhase(Phase.Arrival, currentTime, TextWaitLand);
        Board(currentTime);
        Say(LineFlight, 2_000);
        Say(LineApproach, FlightMs - ApproachLeadMs);
        Say(LineTouchdown, FlightMs - 500);

        Shard.Logger.Information("Crash Down starts in instance {Instance}, crash site at {Site}", Shard.InstanceId, _site);
    }

    private void SetPhase(Phase phase, ulong currentTime, uint activity)
    {
        // 1.7: each big objective done showed "Objective Complete" with its XP (+335 after the defence)
        if (_phase is Phase.Defend or Phase.Repair or Phase.Boss && phase > _phase)
        {
            ObjectiveReward();
        }

        _phase = phase;
        _phaseStart = currentTime;
        _arcActivity = activity;
        _lastCountdown = -1;
        if (activity != 0)
        {
            // Shown by ShownActivity once no story line is playing (the line that introduces it may be started just after)
            _pendingBanner = activity;
        }
    }

    private void SpawnSite()
    {
        _dropship ??= Shard.EntityMan.SpawnDeployable(DropshipType, _site + new Vector3(0, 0, SiteLift), WreckRotation());
        SpawnWalls();
        _door = _layout.First("porte")?.Position ?? Walkable(_site - (Forward() * 8f));
    }

    // Invisible walls placed over the wreck ("mur" objects): the wreck model itself lets the players walk through it
    private void SpawnWalls()
    {
        foreach (var wall in _walls.Where(w => Shard.Entities.ContainsKey(w.EntityId)))
        {
            Shard.EntityMan.Remove(wall);
        }

        _walls.Clear();
        foreach (var wall in _layout.All("mur"))
        {
            _walls.Add(Shard.EntityMan.SpawnDeployable(WallType, wall.Position, ToGame(wall.Rotation)));
        }

        // The hitbox generated from the wreck's own collision shape (epave_murs_<model>.json, in the wreck's space)
        var path = System.IO.Path.Combine(System.IO.Path.GetFullPath(Shard.Settings.ContentPath), "zones", ZoneId.ToString(), $"epave_murs_{DropshipType}.json");
        if (!System.IO.File.Exists(path))
        {
            return;
        }

        try
        {
            var wreckRotation = Quaternion.Normalize(_layout.First("epave")?.Rotation ?? SiteRotation());
            var origin = _site + new Vector3(0, 0, SiteLift);
            using var doc = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(path));
            foreach (var w in doc.RootElement.GetProperty("walls").EnumerateArray())
            {
                var p = w.GetProperty("pos").EnumerateArray().Select(v => v.GetSingle()).ToArray();
                var r = w.GetProperty("rot").EnumerateArray().Select(v => v.GetSingle()).ToArray();
                var local = new Quaternion(r[1], r[2], r[3], r[0]);
                var at = origin + Vector3.Transform(new Vector3(p[0], p[1], p[2]), wreckRotation);
                var type = w.TryGetProperty("type", out var t) ? t.GetUInt32() : WallType; // invisible pads of 17, 8, 6 or 1.2 m
                _walls.Add(Shard.EntityMan.SpawnDeployable(type, at, ToGame(Quaternion.Concatenate(local, wreckRotation))));
            }
        }
        catch (Exception ex)
        {
            Shard.Logger.Warning(ex, "Crash Down: could not read the wreck's walls {Path}", path);
        }
    }

    // The jammed door blows: Oilspill and Rivers come out of the rear bay
    private void SpawnCrew()
    {
        var rear = -Forward();
        var side = new Vector3(-rear.Y, rear.X, 0f);
        var oilTo = _layout.First("oilspill")?.Position ?? Walkable(_site + (rear * 9f) + (side * 1.5f));
        var riversTo = _layout.First("rivers")?.Position ?? Walkable(_site + (rear * 8f) - (side * 2f));

        // They come out at the blown door (on the walkable ground next to it, not inside the hull) and walk to their places
        var exit = Walkable(_door);
        if (_oilspill == null)
        {
            _oilspill = Shard.EntityMan.SpawnCharacter(OilspillMonster, exit, level: 5);
            Shard.Post(() => Shard.AI.MoveTo(_oilspill, oilTo), 1_500);
            Shard.Post(() => _oilspill = Unstick(_oilspill, OilspillMonster, oilTo, 5, false), 12_000);
        }

        if (_rivers == null)
        {
            // Rivers shoots the bugs with the player
            _rivers = Shard.EntityMan.SpawnCharacter(RiversMonster, exit, level: 10);
            _rivers.FightsNpcs = true;
            Shard.Post(() => Shard.AI.MoveTo(_rivers, riversTo), 3_000);
            Shard.Post(() => _rivers = Unstick(_rivers, RiversMonster, riversTo, 10, true), 14_000);
        }
    }

    // Still stuck in the wreck after the walk out: put back at its place
    private CharacterEntity Unstick(CharacterEntity npc, uint monster, Vector3 place, byte level, bool fights)
    {
        if (npc == null || !Shard.Entities.ContainsKey(npc.EntityId) || Vector3.Distance(npc.Position, place) <= 3f)
        {
            return npc;
        }

        Shard.EntityMan.Remove(npc);
        var fresh = Shard.EntityMan.SpawnCharacter(monster, place, level: level);
        fresh.FightsNpcs = fights;
        return fresh;
    }

    // A crate of explosives near the wreck, the explosives on it
    private void SpawnExplosives()
    {
        var spot = _layout.First("explosifs")?.Position ?? Around(_site, 12f, 18f, (float)(Rng.NextDouble() * Math.PI * 2));
        // The "Explosives Cache" of the mission is the explosives carryable itself (an open box of charges): E to pick it up
        if (_explosives == null || !Shard.Entities.ContainsKey(_explosives.EntityId))
        {
            _explosives = Shard.EntityMan.SpawnCarryable(ExplosivesType, spot + new Vector3(0, 0, 0.2f));
        }

        if (_plantSpot == null)
        {
            _plantSpot = Shard.EntityMan.SpawnDeployable(PlantSpotType, _door, WreckRotation());
            _plantSpot.Encounter = new EncounterComponent { EncounterId = EntityId, Instance = this, Events = EncounterComponent.Event.Interaction };
        }
    }

    /// <summary>E held on the crates: the player gets the explosives. E held on the door with them: planted.</summary>
    public void OnInteraction(BaseEntity actingEntity, BaseEntity target)
    {
        if (_phase != Phase.Explosives || actingEntity is not CharacterEntity { IsPlayerControlled: true } player)
        {
            return;
        }

        var carried = Shard.Carryables.CarriedBy(player);
        if (target == _plantSpot && carried?.Type == ExplosivesType)
        {
            Plant(player, carried, _now); // the encounter clock, not Shard.CurrentTime (a different, 32-bit clock)
        }
    }

    // Pick up the explosives, carry them to the door of the wreck, then the charge needs 4 minutes
    private void Explosives(ulong currentTime)
    {
        var carrier = Players.FirstOrDefault(p => Shard.Carryables.CarriedBy(p.CharacterEntity)?.Type == ExplosivesType);
        _arcActivity = carrier != null ? TextPlant : TextPickExplosives;
        if (carrier != null && !_chargesSaid)
        {
            _chargesSaid = true;
            Say(LineTryCharges);
        }

        if (carrier == null && (_explosives == null || !Shard.Entities.ContainsKey(_explosives.EntityId)))
        {
            SpawnExplosives(); // lost: a new cache at its place
        }
        if (carrier == null || Vector3.Distance(carrier.CharacterEntity.Position, _door) > 2.5f)
        {
            return;
        }

        Plant(carrier.CharacterEntity, Shard.Carryables.CarriedBy(carrier.CharacterEntity), currentTime);
    }

    private void Plant(CharacterEntity player, CarryableEntity carried, ulong currentTime)
    {
        if (_phase != Phase.Explosives)
        {
            return;
        }

        if (player != null)
        {
            Shard.Carryables.Drop(player);
        }

        if (carried != null)
        {
            Shard.EntityMan.Remove(carried);
        }

        _explosives = null;
        if (_plantSpot != null && Shard.Entities.ContainsKey(_plantSpot.EntityId))
        {
            Shard.EntityMan.Remove(_plantSpot);
        }

        _plantSpot = null;
        // On the outside of the door, where it can be seen: pushed out of the hull, away from the wreck's middle
        var outward = new Vector3(_door.X - _site.X, _door.Y - _site.Y, 0f);
        outward = outward.LengthSquared() < 0.01f ? -Forward() : Vector3.Normalize(outward);
        var facing = ToGame(Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.Atan2(outward.Y, outward.X) - (MathF.PI / 2f)));
        _charge = Shard.EntityMan.SpawnDeployable(ChargeType, _door + (outward * 0.8f) + new Vector3(0, 0, 1f), facing);
        Say(LineCharges);
        _almostSaid = false;
        SetPhase(Phase.Defend, currentTime, TextDefend);
        _nextWave = currentTime + 4_000;
    }

    // The charge goes off, the crew is free and the repair starts
    private void Detonate(ulong currentTime)
    {
        if (_charge != null && Shard.Entities.ContainsKey(_charge.EntityId))
        {
            Shard.EntityMan.Remove(_charge);
        }

        _charge = null;
        var blast = Shard.EntityMan.SpawnDeployable(BlastType, _door, WreckRotation());
        Shard.Post(() => { if (Shard.Entities.ContainsKey(blast.EntityId)) { Shard.EntityMan.Remove(blast); } }, 6_000);
        SpawnCrew();
        Say(LineFreed, 1_500); // "It's about time!" ... Oilspill explains the repair, Aero: Chosen platoon, Darkslip inbound
        SetPhase(Phase.Meet, currentTime, TextMeet);
    }

    // The nose of the crashed dropship, the hull's forward axis is +Y
    private Vector3 Forward()
    {
        if (_layout.First("epave") is { } wreck)
        {
            return new Vector3(wreck.Heading.X, wreck.Heading.Y, 0f);
        }

        var yaw = SiteYawDeg * MathF.PI / 180f;
        return new Vector3(-MathF.Sin(yaw), MathF.Cos(yaw), 0f);
    }

    // The game's entity rotations are the inverse of the usual (Blender) ones: the server's physics turns the
    // collision by the inverse of the entity orientation, so the model and its hitbox line up when we send the inverse
    private static Quaternion ToGame(Quaternion rotation) => Quaternion.Conjugate(Quaternion.Normalize(rotation));

    private Quaternion WreckRotation() => ToGame(_layout.First("epave")?.Rotation ?? SiteRotation());

    // Turned toward its heading and pitched nose down into the swamp so the rear bay stays reachable
    private static Quaternion SiteRotation()
    {
        var yaw = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, SiteYawDeg * MathF.PI / 180f);
        var pitch = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -SiteTiltDeg * MathF.PI / 180f);
        return Quaternion.Concatenate(pitch, yaw);
    }

    /// <summary>Jumps straight to a step of the mission, to test it without playing everything before</summary>
    public string JumpTo(string step, Vector3 player)
    {
        var now = _now;
        if (_phase is Phase.Waiting or Phase.Arrival)
        {
            // Skip the flight: the players are put down at the landing spot
            Unload();
            RemoveShip();
        }

        foreach (var npc in _bugs.ToList())
        {
            Shard.EntityMan.Remove(npc);
        }

        _bugs.Clear();
        SpawnSite();
        switch (step)
        {
            case "signal":
                SetPhase(Phase.Investigate, now, TextInvestigate);
                break;
            case "explosifs":
                SetPhase(Phase.Explosives, now, TextPickExplosives);
                SpawnExplosives();
                break;
            case "defense":
                SpawnExplosives();
                if (_explosives != null && Shard.Entities.ContainsKey(_explosives.EntityId))
                {
                    Shard.EntityMan.Remove(_explosives);
                }

                _explosives = null;
                _phase = Phase.Explosives;
                Plant(null, null, now);
                break;
            case "sortie":
                SetPhase(Phase.Defend, now, TextDefend);
                Detonate(now);
                break;
            case "pieces":
                SpawnCrew();
                SetPhase(Phase.Repair, now, TextParts);
                _darkslipAt = now + DarkslipMs;
                _lastDelivery = now;
                _nextWave = now + RepairWaveMs;
                SpawnParts();
                break;
            case "boss":
                SpawnCrew();
                _delivered = PartsNeeded;
                SetPhase(Phase.Repair, now, TextParts);
                break;
            case "fin":
                SpawnCrew();
                Say(LineGetOnBoard);
                SetPhase(Phase.Escape, now, TextEscape);
                break;
            default:
                return "Étapes : signal, explosifs, defense, sortie, pieces, boss, fin";
        }

        return $"Crash Down : saut à l'étape {step}.";
    }

    /// <summary>Moves what is already out in the mission to the positions of the layout file, the mission goes on</summary>
    public string LiveReload()
    {
        ApplyLayout();
        if (_dropship != null)
        {
            ReplaceDropship();
            SpawnWalls();
            _door = _layout.First("porte")?.Position ?? _door;
        }

        if (_plantSpot != null && Shard.Entities.ContainsKey(_plantSpot.EntityId))
        {
            Shard.EntityMan.Remove(_plantSpot);
            _plantSpot = Shard.EntityMan.SpawnDeployable(PlantSpotType, _door, WreckRotation());
            _plantSpot.Encounter = new EncounterComponent { EncounterId = EntityId, Instance = this, Events = EncounterComponent.Event.Interaction };
        }

        if (_explosives != null && _explosives.Carrier == null && Shard.Entities.ContainsKey(_explosives.EntityId) && _layout.First("explosifs") is { } cache)
        {
            Shard.EntityMan.Remove(_explosives);
            _explosives = Shard.EntityMan.SpawnCarryable(ExplosivesType, cache.Position + new Vector3(0, 0, 0.2f));
        }

        if (_oilspill != null && _layout.First("oilspill") is { } oil)
        {
            Shard.EntityMan.Remove(_oilspill);
            _oilspill = Shard.EntityMan.SpawnCharacter(OilspillMonster, oil.Position, level: 5);
        }

        if (_rivers != null && _layout.First("rivers") is { } riv)
        {
            Shard.EntityMan.Remove(_rivers);
            _rivers = Shard.EntityMan.SpawnCharacter(RiversMonster, riv.Position, level: 10);
            _rivers.FightsNpcs = true;
        }

        // Parts lying around come back at the new part spots (the repair puts them out again)
        foreach (var part in _parts.Where(p => p.Carrier == null && Shard.Entities.ContainsKey(p.EntityId)).ToList())
        {
            Shard.EntityMan.Remove(part);
            _parts.Remove(part);
        }

        if (_phase == Phase.Repair)
        {
            SpawnParts();
        }

        UpdateMarkers();
        foreach (var player in Players)
        {
            Shard.Chat.SendToPlayer("Placement mis à jour, la mission continue.", ChatChannel.Zone, player);
        }

        return "Placement appliqué sans relancer la mission.";
    }

    /// <summary>
    ///     Nudges one placed object (porte, explosifs, oilspill, rivers, boss, atterrissage, epave): lift/rot/tilt/roll,
    ///     or avance/recule/gauche/droite along where the player looks, saved and applied at once
    /// </summary>
    public string AdjustObject(string kind, string what, float value, Vector3 look)
    {
        if (kind == "epave" && what is "rot" or "tilt" or "roll" or "lift")
        {
            return AdjustWreck(what, value);
        }

        var placed = _layout.First(kind);
        if (placed == null)
        {
            return $"{kind} n'est pas encore placé : mets-toi à l'endroit voulu et tape \\crashdown {kind}";
        }

        var rotation = placed.Value.Rotation;
        var position = placed.Value.Position;
        var flat = new Vector3(look.X, look.Y, 0f);
        flat = flat.LengthSquared() < 1e-4f ? Vector3.UnitY : Vector3.Normalize(flat);
        var right = new Vector3(flat.Y, -flat.X, 0f);
        switch (what)
        {
            case "lift": position += new Vector3(0, 0, value); break;
            case "avance": position += flat * value; break;
            case "recule": position -= flat * value; break;
            case "droite": position += right * value; break;
            case "gauche": position -= right * value; break;
            case "rot": rotation = Quaternion.Concatenate(rotation, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, value * MathF.PI / 180f)); break;
            case "tilt": rotation = Quaternion.Concatenate(Quaternion.CreateFromAxisAngle(Vector3.UnitX, -value * MathF.PI / 180f), rotation); break;
            case "roll": rotation = Quaternion.Concatenate(Quaternion.CreateFromAxisAngle(Vector3.UnitY, value * MathF.PI / 180f), rotation); break;
            default:
                return "Actions : lift, rot, tilt, roll, avance, recule, gauche, droite (ex. \\crashdown porte lift 0.5)";
        }

        CrashDownLayout.SaveOneBlender(Shard, ZoneId, kind, position, rotation, placed.Value.Model);
        LiveReload();
        return $"{kind} : [{position.X:0.0}, {position.Y:0.0}, {position.Z:0.0}]";
    }

    /// <summary>Turns, tilts or lifts the wreck where it lies, saved in the layout file like a Blender placement</summary>
    public string AdjustWreck(string what, float value)
    {
        var placed = _layout.First("epave");
        var rotation = placed?.Rotation ?? SiteRotation();
        var position = placed?.Position ?? _site;
        switch (what)
        {
            case "rot":   // degrees around the vertical, added to the current heading
                rotation = Quaternion.Concatenate(rotation, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, value * MathF.PI / 180f));
                break;
            case "tilt":  // degrees nose down, added (negative: nose up)
                rotation = Quaternion.Concatenate(Quaternion.CreateFromAxisAngle(Vector3.UnitX, -value * MathF.PI / 180f), rotation);
                break;
            case "roll":  // degrees around its length
                rotation = Quaternion.Concatenate(Quaternion.CreateFromAxisAngle(Vector3.UnitY, value * MathF.PI / 180f), rotation);
                break;
            case "lift":  // meters up (negative: down)
                position += new Vector3(0, 0, value);
                break;
        }

        CrashDownLayout.SaveOneBlender(Shard, ZoneId, "epave", position, rotation, placed?.Model ?? 0);
        ApplyLayout();
        var said = ReplaceDropship();
        _door = _layout.First("porte")?.Position ?? _door;
        return said;
    }

    /// <summary>Lays the crashed dropship again with the current tilt, heading and height</summary>
    public string ReplaceDropship()
    {
        if (_dropship == null)
        {
            return "La navette écrasée n'est pas encore là (elle apparaît après l'atterrissage).";
        }

        Shard.EntityMan.Remove(_dropship);
        _dropship = Shard.EntityMan.SpawnDeployable(DropshipType, _site + new Vector3(0, 0, SiteLift), WreckRotation());
        return $"Épave (modèle {DropshipType}) replacée à [{_site.X:0.0}, {_site.Y:0.0}, {_site.Z:0.0}], enregistrée pour les prochaines missions.";
    }

    private void Waves(ulong currentTime, ulong interval, int count)
    {
        if (currentTime < _nextWave)
        {
            return;
        }

        // Bigger squad or Hardcore: more per wave, and the waves come a bit sooner
        count = (int)MathF.Round(count * (1f + (0.5f * (Squad - 1)))) + (Hardcore ? 1 : 0);
        var pace = (Squad > 1 ? 0.85f : 1f) * (Hardcore ? 0.8f : 1f);
        _nextWave = currentTime + (ulong)(interval * pace);
        _wave++;
        if (_wave > 1)
        {
            Say(LineWave);
        }
        else
        {
            Say(LineShoot, 8_000);
        }

        var angle = (float)(Rng.NextDouble() * Math.PI * 2);
        var room = Math.Max(0, MaxAlive - _bugs.Count);
        for (var i = 0; i < Math.Min(count, room); i++)
        {
            var gates = Gates();
            var kinds = _phase == Phase.Repair ? Chosen : Bugs;
            var monster = kinds[Rng.Next(kinds.Length)];
            var radius = BodySize.ForMonster(monster).Radius;
            var from = gates.Count > 0 ? gates[(_wave + i) % gates.Count].Position : Around(_site, 35f, 55f, angle + (i * 0.6f));
            var goal = ApproachPoint(from, radius);
            var spot = gates.Count > 0 ? SpawnSpot(from, 0.5f, 4f, angle + (i * 1.7f), radius, goal) : SpawnSpot(from, 0f, 6f, angle, radius, goal);
            var npc = SpawnEnemy(monster, spot, 3);
            if (npc == null)
            {
                continue;
            }

            _bugs.Add(npc);
            _goals[npc.EntityId] = goal;
            Shard.AI.SetHome(npc, goal);    // after a fight it comes back to the dropship, not to its gate
            Shard.AI.MoveTo(npc, goal);
        }
    }

    // The mission's top timers ("Darkslip Arrival Time", "Dropship Leaves in"), told in the chat each minute then at 30 and 10 s
    // The countdown at the top middle of the screen, as in 1.7: "Defend the Dropship" while defending, "Time Remaining"
    // until the Darkslip arrives, "Dropship Leaves in:" for the escape
    private const uint TimerDefend = 210670;      // "Defend the Dropship"
    private const uint TextObjectiveComplete = 10293;   // "Objective Complete"
    private const uint TextMissionComplete = 10292;     // "Mission Complete"
    private const uint ObjectiveXp = 335;
    private const uint MissionXp = 2500;
    private ulong _missionStart;
    private ulong _bossDueAt;
    private const ulong RepairBriefingMs = 20_000;
    private const ulong BossDelayMs = 10_000;

    // The XP of a finished objective, with the game's "Objective Complete" notice (its reward screen)
    private void ObjectiveReward()
    {
        foreach (var player in Players)
        {
            Shard.Progression.AwardXp(player, ObjectiveXp, uiType: global::GameServer.Systems.Progression.XpRewardUiType.FromMission);
            Rewards.RewardHud.Screen(player, TextObjectiveComplete, [], [(RewardStatNames.ExperiencePoints, ObjectiveXp)], 2, ObjectiveXp);
        }
    }
    private const uint TimerRemaining = 180519;   // "Time Remaining"
    private const uint TimerLeaves = 210671;      // "Dropship Leaves in:"
    private HudTimerEncounter _hudTimer;

    private void UpdateHudTimer(ulong currentTime)
    {
        var (label, endsAt) = _phase switch
        {
            Phase.Defend => (TimerDefend, _phaseStart + DefendMs),
            Phase.Repair or Phase.Boss when _darkslipAt > currentTime && _darkslipAt - currentTime <= DarkslipMs => (TimerRemaining, _darkslipAt),
            Phase.Escape => (TimerLeaves, _phaseStart + LeaveMs),
            _ => (0u, 0UL),
        };

        // A new player in the mission gets it too: shown again to everyone
        var viewers = Players.ToHashSet();
        if (_hudTimer != null && _hudTimer.Label == label && _hudTimer.EndsAtMs == endsAt && _hudTimer.Participants.SetEquals(viewers))
        {
            return;
        }

        ShowHudTimer(label, endsAt);
    }

    private void ShowHudTimer(uint label, ulong endsAt)
    {
        if (_hudTimer != null)
        {
            Shard.EncounterMan.Remove(_hudTimer);
            _hudTimer = null;
        }

        var viewers = Players.ToHashSet();
        if (label == 0 || viewers.Count == 0)
        {
            return;
        }

        var guid = Shard.GetNextGuid((byte)AeroMessages.Common.Controller.Encounter);
        _hudTimer = new HudTimerEncounter(Shard, guid, viewers, label, endsAt);
        Shard.EncounterMan.Add(guid, _hudTimer);
    }

    private void TimerChat(ulong currentTime, ulong at, string label)
    {
        var left = (int)Math.Ceiling(((long)at - (long)currentTime) / 1000.0);
        if (left <= 0 || left == _lastTimerSaid || !(left % 60 == 0 || left == 30 || left == 10))
        {
            return;
        }

        _lastTimerSaid = left;
        foreach (var player in Players)
        {
            Shard.Chat.SendToPlayer($"{label} : {left / 60}:{left % 60:00}", ChatChannel.Zone, player);
        }
    }

    private void Countdown(ulong currentTime, ulong total)
    {
        var left = (int)((total - Math.Min(total, currentTime - _phaseStart)) / 1000);
        var step = left > 60 ? 60 : left > 10 ? 30 : 5;
        if (left % step == 0 && left != _lastCountdown && left > 0)
        {
            _lastCountdown = left;
            foreach (var player in Players)
            {
                Shard.Chat.SendToPlayer($"Défendez la navette : encore {left / 60}:{left % 60:00}", ChatChannel.Zone, player);
            }
        }
    }

    // The parts come from the harvester drills of the island, one at a time, a different drill each time
    private void SpawnParts()
    {
        _parts.RemoveAll(part => !Shard.Entities.ContainsKey(part.EntityId));
        if (_delivered >= PartsNeeded)
        {
            return;
        }

        var pieces = _layout.All("piece");
        if (pieces.Count > 0)
        {
            // 1.7: every harvester has a part waiting, a new one comes back once it was taken
            foreach (var piece in pieces.Select(p => p.Position))
            {
                if (_parts.Count >= PartsNeeded - _delivered)
                {
                    break;
                }

                if (_parts.Any(p => p.Carrier == null && Vector3.Distance(p.Position, piece) < 4f))
                {
                    continue;
                }

                _parts.Add(Shard.EntityMan.SpawnCarryable(PartType, piece + new Vector3(0, 0, 0.5f)));
                SpawnGuards(piece);
            }

            return;
        }

        if (_parts.Count > 0)
        {
            return;
        }

        var drills = Harvesters();
        var at = drills.Count > 0 ? drills[_delivered % drills.Count] : _site;
        _parts.Add(Shard.EntityMan.SpawnCarryable(PartType, Around(at, 4f, 9f, (float)(Rng.NextDouble() * Math.PI * 2)) + new Vector3(0, 0, 0.5f)));
    }

    // Wave points: where the creatures come from to attack the dropship
    private List<CrashDownLayout.Placed> Gates()
    {
        var pieces = _layout.All("piece");
        return _layout.All("vague").Where(g => !pieces.Any(p => Vector3.Distance(p.Position, g.Position) <= GuardRadius)).ToList();
    }

    // Guard points: the "garde" objects and the wave points placed next to a part, they hold the part
    private List<CrashDownLayout.Placed> GuardPoints()
    {
        var pieces = _layout.All("piece");
        return _layout.All("garde")
            .Concat(_layout.All("vague").Where(g => pieces.Any(p => Vector3.Distance(p.Position, g.Position) <= GuardRadius)))
            .ToList();
    }

    // Creatures that appear once around a part and stay there to defend it, they never go to the dropship
    private void SpawnGuards(Vector3 piece)
    {
        foreach (var point in GuardPoints().Where(g => Vector3.Distance(g.Position, piece) <= GuardRadius))
        {
            if (!_guardsSpawned.Add(point.Name))
            {
                continue;
            }

            for (var i = 0; i < GuardsAtPoint; i++)
            {
                var monster = Bugs[Rng.Next(Bugs.Length)];
                var radius = BodySize.ForMonster(monster).Radius;
                var npc = SpawnEnemy(monster, SpawnSpot(point.Position, 0.5f, 3f, (float)(Rng.NextDouble() * Math.PI * 2), radius, point.Position), 3);
                _guards.Add(npc);
                Shard.AI.Wander(npc, point.Position, 6f);
                Shard.AI.SetHome(npc, point.Position);
            }
        }
    }

    // The middle of each group of harvester drills, the farthest from the crash site first
    private List<Vector3> Harvesters()
    {
        var groups = new List<List<Vector3>>();
        foreach (var drill in Shard.Entities.Values.OfType<DeployableEntity>().Where(d => d.Type == HarvesterType))
        {
            var group = groups.FirstOrDefault(g => Vector3.Distance(g[0], drill.Position) < 40f);
            if (group == null)
            {
                groups.Add([drill.Position]);
            }
            else
            {
                group.Add(drill.Position);
            }
        }

        return groups
            .Select(g => g.Aggregate(Vector3.Zero, (sum, p) => sum + p) / g.Count)
            .OrderByDescending(center => Vector3.Distance(center, _site))
            .ToList();
    }

    private void Deliveries(ulong currentTime)
    {
        var at = _oilspill?.Position ?? _site;
        foreach (var player in Players)
        {
            var carried = Shard.Carryables.CarriedBy(player.CharacterEntity);
            if (carried == null || carried.Type != PartType || Vector3.Distance(player.CharacterEntity.Position, at) > DeliverRadius)
            {
                continue;
            }

            Shard.Carryables.Drop(player.CharacterEntity);
            _parts.Remove(carried);
            Shard.EntityMan.Remove(carried);
            Say(_delivered == PartsNeeded - 2 ? LineLastPart : LinesPart[Rng.Next(LinesPart.Length - 1)]);
            _delivered++;
            _lastDelivery = currentTime;
            SpawnParts();
            Shard.Chat.SendToPlayer($"Pièces pour la navette : {_delivered}/{PartsNeeded}", ChatChannel.Zone, player);
        }
    }

    // A part that fell out of reach or sank in the ground: after 90 s without a delivery a fresh one lands close to
    // Oilspill, and there are always at least as many parts out as still needed
    private void ReplaceLostParts(ulong currentTime)
    {
        _parts.RemoveAll(part => !Shard.Entities.ContainsKey(part.EntityId));
        var stale = currentTime - _lastDelivery >= 150_000 && _parts.All(p => p.Carrier == null);

        if (!stale)
        {
            SpawnParts();
            return;
        }

        _lastDelivery = currentTime;
        if (stale)
        {
            // Out of reach: a fresh one next to Oilspill
            foreach (var part in _parts.Where(p => p.Carrier == null).ToList())
            {
                Shard.EntityMan.Remove(part);
                _parts.Remove(part);
            }

            _parts.Add(Shard.EntityMan.SpawnCarryable(PartType, Around(_oilspill?.Position ?? _site, 5f, 9f, (float)(Rng.NextDouble() * Math.PI * 2)) + new Vector3(0, 0, 0.5f)));
            foreach (var player in Players)
            {
                Shard.Chat.SendToPlayer("Une pièce de rechange est tombée près d'Oilspill.", ChatChannel.Zone, player);
            }

            return;
        }

        SpawnParts();
    }

    /// <summary>Where the parts still lying around are, from a position</summary>
    public string DescribeParts(Vector3 from)
    {
        _parts.RemoveAll(part => !Shard.Entities.ContainsKey(part.EntityId));
        if (_parts.Count == 0)
        {
            return "Aucune pièce au sol.";
        }

        return "Pièces : " + string.Join(", ", _parts.Select(part =>
        {
            var d = part.Position - from;
            var dir = MathF.Abs(d.X) > MathF.Abs(d.Y) ? (d.X > 0 ? "est" : "ouest") : (d.Y > 0 ? "nord" : "sud");
            return $"{d.Length():0} m {dir} (z {part.Position.Z:0})";
        }));
    }

    /// <summary>Drops a part right next to a position</summary>
    public string DropPart(Vector3 at)
    {
        if (_phase != Phase.Repair)
        {
            return "Ce n'est pas le moment de ramasser des pièces.";
        }

        _parts.Add(Shard.EntityMan.SpawnCarryable(PartType, Ground(at + new Vector3(2f, 0f, 0f)) + new Vector3(0, 0, 0.5f)));
        return "Une pièce est apparue à côté de toi.";
    }

    private void Finish(ulong currentTime)
    {
        _phase = Phase.Done;
        _arcActivity = TextEscape;
        foreach (var npc in _bugs.Concat(_guards.Where(g => Shard.Entities.ContainsKey(g.EntityId))).ToList())
        {
            Shard.EntityMan.Remove(npc);
        }

        var seconds = MathF.Floor((currentTime - _missionStart) / 1000f);
        foreach (var player in Players)
        {
            Shard.Chat.SendToPlayer("Mission accomplie : vous êtes à bord, la navette d'Oilspill décolle vers New Eden.", ChatChannel.Zone, player);

            // "Mission Complete", the mission XP and the mission reward screen
            var winner = player;
            Shard.Progression.AwardXp(player, MissionXp, uiType: global::GameServer.Systems.Progression.XpRewardUiType.FromMission);
            Shard.Post(() => Rewards.RewardHud.Banner(Shard, winner, TextMissionComplete), 1_500);
            Shard.Post(() => Rewards.RewardHud.Screen(winner, ArcName, [], [(RewardStatNames.Time, seconds), (RewardStatNames.ExperiencePoints, MissionXp)], 2, MissionXp), 5_500);
        }

        // Everyone back to the open world once the dropship is gone
        Shard.Post(
            () =>
            {
                foreach (var player in Players.ToList())
                {
                    InstanceTransfer.TryReturnToOpenWorld(player);
                }
            },
            8_000);
        Shard.Logger.Information("Crash Down done in instance {Instance}", Shard.InstanceId);
    }

    private void Cleanup()
    {
        ShowHudTimer(0, 0);
        _bossDueAt = 0;
        Unload();
        RemoveShip();
        foreach (var npc in _bugs)
        {
            Shard.EntityMan.Remove(npc);
        }

        foreach (var part in _parts)
        {
            Shard.EntityMan.Remove(part);
        }

        if (_dropship != null)
        {
            Shard.EntityMan.Remove(_dropship);
        }

        if (_oilspill != null)
        {
            Shard.EntityMan.Remove(_oilspill);
        }

        if (_rivers != null)
        {
            Shard.EntityMan.Remove(_rivers);
        }

        if (_boss != null)
        {
            Shard.EntityMan.Remove(_boss);
        }

        foreach (var npc in _guards.Where(g => Shard.Entities.ContainsKey(g.EntityId)))
        {
            Shard.EntityMan.Remove(npc);
        }

        foreach (var thing in new IEntity[] { _explosives, _crate, _charge, _plantSpot })
        {
            if (thing != null && Shard.Entities.ContainsKey(thing.EntityId))
            {
                Shard.EntityMan.Remove(thing);
            }
        }

        _explosives = null;
        _crate = null;
        _charge = null;
        _plantSpot = null;
        _chargesSaid = false;
        _explosivesLost = 0;
        foreach (var wall in _walls.Where(w => Shard.Entities.ContainsKey(w.EntityId)))
        {
            Shard.EntityMan.Remove(wall);
        }

        _walls.Clear();
        _guards.Clear();
        _guardsSpawned.Clear();
        _bugs.Clear();
        _goals.Clear();
        _parts.Clear();
        _dropship = null;
        _oilspill = null;
        _rivers = null;
        _boss = null;
    }

    // Puts every player in the passenger seats of Slingshot's dropship, far out and high up
    private void Board(ulong currentTime)
    {
        _landed = false;
        _riders.Clear();
        var landing = _layout.First("atterrissage");
        _drop = landing?.Position ?? _spawn;
        _shipLand = _drop + new Vector3(0, 0, ShipHover);
        _landingCountdown = -1;
        var away = new Vector2(_drop.X - _site.X, _drop.Y - _site.Y);
        away = away.LengthSquared() < 1f ? new Vector2(0, -1) : Vector2.Normalize(away);
        _shipStart = _layout.First("depart_vol")?.Position ?? _shipLand + new Vector3(away.X * FlightDistance, away.Y * FlightDistance, FlightHeight);

        // Nose toward the landing spot (the hull's forward axis is +Y), or the way the landing marker points in Blender
        var toLand = new Vector2(_shipLand.X - _shipStart.X, _shipLand.Y - _shipStart.Y);
        var heading = landing is { } placed ? placed.Heading : (toLand.LengthSquared() < 1f ? -away : Vector2.Normalize(toLand));
        _shipFacing = ToGame(Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.Atan2(heading.Y, heading.X) - (MathF.PI / 2f)));
        try
        {
            _ship = Shard.EntityMan.SpawnVehicle(ShipType, _shipStart, _shipFacing, null);
        }
        catch (Exception ex)
        {
            Shard.Logger.Warning(ex, "Crash Down: no dropship {Type} for the flight in", ShipType);
            _ship = null;
            return;
        }

        _flightStart = currentTime;
        _lastShipTick = 0;
        foreach (var player in Players.ToList())
        {
            var character = player.CharacterEntity;
            if (_ship.GetNumberOfFreeSeats() == 0)
            {
                break;
            }

            Teleport(player, _shipStart);
            _ship.AddOccupant(character);
            _riders.Add(character);
        }

        Shard.Logger.Information("Crash Down: dropship {Type} flies {Count} players from {From} to {To}", ShipType, _riders.Count, _shipStart, _shipLand);
    }

    // Moves the dropship along its path: a long glide down to above the landing spot, then the vertical descent
    private void Fly(ulong currentTime)
    {
        if (_ship == null || currentTime - _lastShipTick < ShipTickMs)
        {
            return;
        }

        _lastShipTick = currentTime;
        var elapsed = currentTime - _flightStart;
        var hover = _shipLand + new Vector3(0, 0, HoverHeight);
        Vector3 at;
        var leaving = false;
        if (elapsed < FlightMs * 3 / 4)
        {
            at = Vector3.Lerp(_shipStart, hover, Smooth(elapsed / (FlightMs * 0.75f)));
        }
        else if (elapsed < FlightMs)
        {
            at = Vector3.Lerp(hover, _shipLand, Smooth((elapsed - (FlightMs * 0.75f)) / (FlightMs * 0.25f)));
        }
        else if (elapsed < FlightMs + 3_000)
        {
            at = _shipLand;
            if (!_landed)
            {
                _landed = true;
                Unload();
            }
        }
        else if (elapsed < FlightMs + 9_000)
        {
            // Slingshot lifts straight up out of the trees
            at = _shipLand + new Vector3(0, 0, Smooth((elapsed - FlightMs - 3_000) / 6_000f) * 45f);
        }
        else
        {
            // ...then turns around and goes back the way he came
            leaving = true;
            var t = Math.Min(1f, (elapsed - FlightMs - 9_000) / 15_000f);
            var top = _shipLand + new Vector3(0, 0, 45f);
            at = Vector3.Lerp(top, _shipStart, t * t);
            if (t >= 1f)
            {
                RemoveShip();
                return;
            }
        }

        _ship.SetOrientation(leaving ? Quaternion.Concatenate(_shipFacing, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI)) : _shipFacing);
        _ship.SetPosition(at);
        Shard.Physics.UpdateEntity(_ship);
        foreach (var rider in _riders)
        {
            rider.Position = at;
        }
    }

    // Tells the riders how long until touchdown, the objective says "Wait to Land"
    private void LandingCountdown(ulong currentTime)
    {
        if (_ship == null || _landed)
        {
            return;
        }

        var left = (int)Math.Ceiling(((long)FlightMs - (long)(currentTime - _flightStart)) / 1000.0);
        if (left <= 0 || left == _landingCountdown)
        {
            return;
        }

        if (left == 30 || left == 10 || left <= 5)
        {
            foreach (var player in Players)
            {
                Shard.Chat.SendToPlayer($"Atterrissage dans {left} s", ChatChannel.Zone, player);
            }
        }

        _landingCountdown = left;
    }

    // Lets the players off at the landing spot
    private void Unload()
    {
        foreach (var rider in _riders.ToList())
        {
            if (_ship != null)
            {
                _ship.RemoveOccupant(rider);
            }

            rider.ClearAttachedTo();
            if (rider.Player is { } player && player.CanReceiveGSS)
            {
                player.NetChannels[ChannelType.ReliableGss].SendMessage(new ExitingAttachment() { ExitPosition = new Vector3(-0.5f, -0.5f, -0.47f) }, rider.EntityId);
                Teleport(player, _drop);
            }
        }

        _riders.Clear();
    }

    private void RemoveShip()
    {
        if (_ship != null && Shard.Entities.ContainsKey(_ship.EntityId))
        {
            Shard.EntityMan.Remove(_ship);
        }

        _ship = null;
    }

    private void Teleport(INetworkPlayer player, Vector3 destination)
    {
        var character = player.CharacterEntity;
        character.SetPosition(destination);
        var effectiveTime = character.BeginTeleport(destination, false);
        player.NetChannels[ChannelType.ReliableGss].SendMessage(
            new ForcedMovement
            {
                Data = new ForcedMovementData
                {
                    Type = 1,
                    CommandId = 0,
                    HaveRelativeTo = 0,
                    Params1 = new ForcedMovementType1Params { Position = destination, Direction = character.AimDirection, Velocity = Vector3.Zero, Time = effectiveTime },
                },
                ShortTime = Shard.CurrentShortTime,
            },
            character.EntityId);
    }

    private static float Smooth(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return t * t * (3f - (2f * t));
    }

    // Where each wave monster heads: a clear spot next to the dropship, kept so it comes back to the same one
    private readonly Dictionary<ulong, Vector3> _goals = new();

    private CharacterEntity SpawnBoss()
    {
        var radius = BodySize.ForMonster(BossMonster).Radius;
        var placed = _layout.First("boss")?.Position;
        var from = placed ?? Around(_site, 25f, 35f, (float)(Rng.NextDouble() * Math.PI * 2));
        var goal = ApproachPoint(from, radius);
        var boss = SpawnEnemy(BossMonster, SpawnSpot(from, 0f, placed != null ? 4f : 6f, (float)(Rng.NextDouble() * Math.PI * 2), radius, goal), 8);
        if (boss != null)
        {
            _goals[boss.EntityId] = goal;
            Shard.AI.SetHome(boss, goal);
            Shard.AI.MoveTo(boss, goal);
        }

        return boss;
    }

    // Where a monster may appear: on the navmesh baked for its size, put down on the real ground (no more floating), with no
    // wall, rock or wreck inside its body, and with a navmesh path to where it has to go, so not on top of a rock or in a
    // closed pocket it can't get out of. The navmesh only knows the terrain, the rays see the mission's own objects too.
    private Vector3 SpawnSpot(Vector3 center, float min, float max, float angle, float radius, Vector3 goal)
    {
        var mesh = Shard.Navigation?.For(radius).Mesh;
        if (mesh is not { IsLoaded: true })
        {
            return Around(center, min, max, angle);
        }

        var goalOnMesh = mesh.FindNearestPoly(goal, 8f, out _, out var g) ? g : goal;
        Vector3? best = null;
        var bestBlocked = int.MaxValue;
        for (var attempt = 0; attempt < 16 && bestBlocked > 0; attempt++)
        {
            // Widens the search a little each time it fails
            var a = angle + (float)((Rng.NextDouble() - 0.5) * 0.6 * attempt);
            var d = min + (float)(Rng.NextDouble() * (max - min + (attempt * 0.5f)));
            var wanted = center + new Vector3(MathF.Cos(a) * d, MathF.Sin(a) * d, 0f);
            if (!mesh.FindNearestPoly(wanted, 6f, out _, out var onMesh) || !Reachable(mesh, onMesh, goalOnMesh))
            {
                continue;
            }

            var spot = OnGround(onMesh);
            var blocked = Blocked(spot, radius);
            if (blocked < bestBlocked)
            {
                best = spot;
                bestBlocked = blocked;
            }
        }

        return best ?? OnGround(Around(center, min, max, angle));
    }

    // A clear spot next to the dropship (within its attack range), on the side the monster comes from, so the navmesh,
    // which doesn't know the wreck, doesn't send it through the hull
    private Vector3 ApproachPoint(Vector3 from, float radius)
    {
        var mesh = Shard.Navigation?.For(radius).Mesh;
        var side = MathF.Atan2(from.Y - _site.Y, from.X - _site.X);
        if (mesh is { IsLoaded: true })
        {
            foreach (var ring in new[] { 9f, 10.5f, 7.5f, 11.5f })
            {
                foreach (var turn in new[] { 0f, 0.35f, -0.35f, 0.7f, -0.7f, 1.1f, -1.1f })
                {
                    var wanted = _site + new Vector3(MathF.Cos(side + turn) * ring, MathF.Sin(side + turn) * ring, 0f);
                    if (mesh.FindNearestPoly(wanted, 2.5f, out _, out var onMesh) && Vector3.Distance(onMesh, _site) <= AttackRange - 0.5f)
                    {
                        var spot = OnGround(onMesh);
                        if (Blocked(spot, radius) == 0)
                        {
                            return spot;
                        }
                    }
                }
            }
        }

        return Walkable(_site);
    }

    // The navmesh path from a spot really ends at the goal (a spot on a rock or in a pocket only gets part of the way)
    private static bool Reachable(global::GameServer.Navigation.NavMeshService mesh, Vector3 from, Vector3 goal)
    {
        if (Vector3.Distance(from, goal) < 2f)
        {
            return true;
        }

        var path = mesh.FindPath(from, goal);
        return path is { Count: > 0 } && Vector2.Distance(new Vector2(path[^1].X, path[^1].Y), new Vector2(goal.X, goal.Y)) < 3f && MathF.Abs(path[^1].Z - goal.Z) < 3f;
    }

    // Put down on the surface under a navmesh point (the navmesh is only roughly at ground height)
    private Vector3 OnGround(Vector3 point)
    {
        return Shard.Physics.TryFindSurfaceSpawn(point + (Vector3.UnitZ * 1.5f), -Vector3.UnitZ, 3f, 0.5f, 0.5f, 0, out var grounded)
            ? grounded
            : point + (Vector3.UnitZ * 0.3f);
    }

    // How many rays around a body standing there hit something (0 = room all around): walls, rocks, the wreck
    private int Blocked(Vector3 ground, float radius)
    {
        var blocked = 0;
        var reach = radius + 0.4f;
        foreach (var height in new[] { 0.6f, 1.4f })
        {
            var from = ground + (Vector3.UnitZ * height);
            for (var k = 0; k < 8; k++)
            {
                var a = k * MathF.PI / 4f;
                if (Shard.Physics.SegmentRayCast(from, from + (new Vector3(MathF.Cos(a), MathF.Sin(a), 0f) * reach), 0, ignoreNpcs: true).Hit)
                {
                    blocked++;
                }
            }
        }

        var up = ground + (Vector3.UnitZ * 0.3f);
        if (Shard.Physics.SegmentRayCast(up, up + (Vector3.UnitZ * (2.2f + radius)), 0, ignoreNpcs: true).Hit)
        {
            blocked += 4;
        }

        return blocked;
    }

    // A walkable spot of the navmesh close to the position, else the ground under it
    private Vector3 Walkable(Vector3 position)
    {
        var mesh = Shard.Navigation?.Default.Mesh;
        if (mesh is { IsLoaded: true } && mesh.FindNearestPoly(position, 12f, out _, out var closest))
        {
            return closest + new Vector3(0, 0, 0.2f);
        }

        return Ground(position);
    }

    // A walkable spot between min and max from the center, around the given angle, out of walls and rocks
    private Vector3 Around(Vector3 center, float min, float max, float angle)
    {
        var mesh = Shard.Navigation?.Default.Mesh;
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var a = angle + (float)((Rng.NextDouble() - 0.5) * 0.8 * attempt);
            var d = min + (float)(Rng.NextDouble() * (max - min));
            var wanted = center + new Vector3(MathF.Cos(a) * d, MathF.Sin(a) * d, 0f);
            if (mesh is { IsLoaded: true })
            {
                if (mesh.FindNearestPoly(wanted, 6f, out _, out var closest) && Vector3.Distance(closest, center) >= min * 0.6f)
                {
                    return closest + new Vector3(0, 0, 0.2f);
                }

                continue;
            }

            return Ground(wanted);
        }

        return mesh is { IsLoaded: true } && mesh.TryFindRandomPointWithinCircle(center, max, out var point) ? point : Ground(center);
    }

    // The creatures near the dropship wear it down; at nothing the defence starts over
    // The dropship's health as the game shows it: its own health bar, under the objective (ArcView healthbar_1)
    private void SyncDropshipHealth()
    {
        if (_dropship == null || !Shard.Entities.ContainsKey(_dropship.EntityId))
        {
            return;
        }

        if (_dropship.MaxHealth <= 0)
        {
            _dropship.SetMaxHealth(10_000);
        }

        var wanted = (int)Math.Clamp(_dropship.MaxHealth * _dropshipHealth / 100f, 1, _dropship.MaxHealth);
        if (_dropship.CurrentHealth != wanted)
        {
            _dropship.SetCurrentHealth(wanted);
        }
    }

    private bool DamageDropship(ulong currentTime)
    {
        if (_lastDamageTick == 0 || currentTime < _lastDamageTick)
        {
            _lastDamageTick = currentTime;
            return false;
        }

        var seconds = (currentTime - _lastDamageTick) / 1000f;
        if (seconds < 1f)
        {
            return false;
        }

        _lastDamageTick = currentTime;
        var attackers = _bugs.Count(npc => Vector3.Distance(npc.Position, _site) <= AttackRange);
        foreach (var npc in _bugs)
        {
            // Those that wandered off come back to the dropship
            if (Vector3.Distance(npc.Position, _site) > AttackRange * 2)
            {
                Shard.AI.MoveTo(npc, _goals.TryGetValue(npc.EntityId, out var goal) ? goal : ApproachPoint(npc.Position, npc.BodySize.Radius));
            }
        }

        if (attackers == 0)
        {
            return false;
        }

        _dropshipHealth -= attackers * DamagePerBugPerSecond * seconds;
        var step = (int)(Math.Ceiling(_dropshipHealth / 25f) * 25);
        if (step < _healthWarned && _dropshipHealth > 0)
        {
            _healthWarned = step;
            foreach (var player in Players)
            {
                Shard.Chat.SendToPlayer($"La navette est attaquée : {Math.Max(0, (int)_dropshipHealth)} % d'intégrité !", ChatChannel.Zone, player);
            }
        }

        if (_dropshipHealth > 0)
        {
            return false;
        }

        // Lost: the creatures go and the defence starts again from a repaired hull
        foreach (var npc in _bugs.ToList())
        {
            Shard.EntityMan.Remove(npc);
        }

        _bugs.Clear();
        _dropshipHealth = 100f;
        _healthWarned = 100;
        _wave = 0;
        foreach (var player in Players)
        {
            Shard.Chat.SendToPlayer("La navette a été détruite par les créatures ! Oilspill la rafistole : défendez-la à nouveau.", ChatChannel.Zone, player);
        }

        SetPhase(Phase.Defend, currentTime, TextDefend);
        _nextWave = currentTime + 8_000;
        return true;
    }

    // Map, radar and HUD markers on what matters now, drawn by the client's MissionMarkers component
    private void UpdateMarkers()
    {
        // The new markers wait for the story line too (the previous ones stay)
        if (Talking)
        {
            return;
        }

        var markers = new List<object>();
        void Add(string label, Vector3 at) => markers.Add(new { label, x = MathF.Round(at.X, 1), y = MathF.Round(at.Y, 1), z = MathF.Round(at.Z, 1) });
        switch (_phase)
        {
            case Phase.Investigate:
            case Phase.Defend:
                Add("Navette écrasée", _site);
                break;
            case Phase.Explosives:
                if (_arcActivity == TextPlant)
                {
                    Add("Poser les explosifs (E)", _door);
                }
                else if (_explosives != null && _explosives.Carrier == null && Shard.Entities.ContainsKey(_explosives.EntityId))
                {
                    Add("Cache d'explosifs (E)", _explosives.Position);
                }


                break;
            case Phase.Repair:
                foreach (var part in _parts.Where(p => Shard.Entities.ContainsKey(p.EntityId) && p.Carrier == null))
                {
                    Add("Pièce de récolteuse", part.Position);
                }

                Add("Livraison : Oilspill", _oilspill?.Position ?? _site);
                break;
            case Phase.Meet:
                Add("Oilspill", _oilspill?.Position ?? _site);
                break;
            case Phase.Boss:
                if (_boss is { IsAlive: true })
                {
                    Add("Ultra Culex amalgamé", _boss.Position);
                }

                break;
            case Phase.Escape:
                Add("Monter dans la navette", _site);
                break;
            case Phase.Arrival:
                if (_ship != null && !_landed)
                {
                    Add("Atterrissage", _shipLand);
                }

                break;
        }

        var key = string.Join(";", markers.Select(m => m.ToString()));
        if (key == _markersSent)
        {
            return;
        }

        _markersSent = key;
        foreach (var player in Players)
        {
            CraftingService.SendUi(Shard, player, new { r = "markers", list = markers });
        }
    }

    private Vector3 Ground(Vector3 position)
    {
        var height = Shard.Physics.SampleGroundHeight(position + new Vector3(0, 0, 30f), 60f, 120f);
        return height is { } z ? new Vector3(position.X, position.Y, z + 0.2f) : position;
    }

    private void Say(uint dialogId, ulong delayMs = 0)
    {
        if (StoryLineMs.TryGetValue(dialogId, out var lengthMs))
        {
            _talkUntil = Math.Max(_talkUntil, Shard.CurrentTimeLong + delayMs + lengthMs);
        }

        if (delayMs == 0)
        {
            DialogLines.PlayAll(Shard, Players, dialogId);
            return;
        }

        Shard.Post(() => DialogLines.PlayAll(Shard, Players, dialogId), delayMs);
    }

    private void Banner(uint textId)
    {
        var message = new DisplayUiNotification { LocalizedTextId = textId, Duration = 6, Arguments = [], Banner = DisplayUiNotification.BannerType.Normal };
        foreach (var player in Players)
        {
            player.NetChannels[ChannelType.ReliableGss].SendMessage(message, Shard.InstanceId);
        }
    }

    // The frame at the top of the screen: the mission name and what to do now
    private void UpdateArcFrame()
    {
        var wanted = _phase == Phase.Waiting ? new HashSet<INetworkPlayer>() : Players.ToHashSet();
        var gone = _viewers.Where(p => !wanted.Contains(p)).ToList();
        if (gone.Count > 0)
        {
            SendTo(gone, new EncounterUIScopeOut { EncounterId = AeroEntityId });
            _viewers.ExceptWith(gone);
        }

        var showBar = (ushort)(_dropship != null && _phase is Phase.Defend or Phase.Repair or Phase.Boss ? 1 : 0);
        var shown = ShownActivity;
        if (_arcShown && _viewers.Count > 0 && (_arcView.activity_stringProp != shown || _arcView.healthbar_1_visibleProp != showBar))
        {
            _arcView.activity_stringProp = shown;
            _arcView.activity_visibleProp = 1;
            _arcView.healthbar_1_visibleProp = showBar;
            if (showBar == 1)
            {
                _arcView.healthbar_1Prop = _dropship.AeroEntityId;
            }

            var size = _arcView.GetPackedChangesSize();
            if (size > 0)
            {
                var changes = new byte[size];
                _arcView.PackChanges(changes);
                SendTo(_viewers, new EncounterUIUpdate(size) { EncounterId = AeroEntityId, ShadowFieldValues = changes, SinCardChanges = [] });
            }
        }

        var added = wanted.Where(p => !_viewers.Contains(p)).ToList();
        if (added.Count > 0)
        {
            _arcView.ClearViewChanges();
            var full = new ArcView { arc_nameProp = ArcName, activity_stringProp = shown, activity_visibleProp = 1, healthbar_1_visibleProp = 0 };
            _arcView.activity_stringProp = shown;
            _arcView.ClearViewChanges();
            var size = full.GetPackedChangesSize();
            var values = new byte[size];
            full.PackChanges(values);
            SendTo(added, new EncounterUIScopeIn(size) { EncounterId = AeroEntityId, Header = full.GetHeader(), SinCard = [], SchemaVersion = 2, ShadowFieldValues = values });
            _viewers.UnionWith(added);
            _arcShown = true;
        }
    }

    private void SendTo(IEnumerable<INetworkPlayer> players, IAero message)
    {
        if (!WireIds.TryGetGssWireIds(message.GetType(), Shard.Settings.GssProtocolVersion, out var typecode, out var messageId) || messageId == 0)
        {
            return;
        }

        message.SerializeToMemory(out var data);
        foreach (var player in players)
        {
            if (player.CharacterEntity != null)
            {
                player.NetChannels[ChannelType.ReliableGss].SendGssMessage(player.CharacterEntity.EntityId, messageId, typecode, data.Span);
            }
        }
    }
}
