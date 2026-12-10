#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using System.Threading;
using AeroMessages.Common;
using GameServer.Entities;
using GameServer.Entities.Character;
using GameServer.Entities.Deployable;
using GameServer.Enums;
using GameServer.Systems.Dialog;
using GameServer.Systems.Encounters;
using GameServer.Systems.Otto;
using GameServer.Systems.Rewards;

namespace GameServer.Systems.Story;

/// <summary>
///     The 1.7 story steps after Crash Down in Copacabana, after the game's own missions (clientmissions):
///     469 "SIN Uplink: Copacabana" (head towards the SIN tower, interface with it, E for 2 s on the Copacabana SIN Uplink)
///     and 849 "Reputation Reward: Your First Vehicle!" (claim the LGV from Supply Officer Cross). Aero's line at the
///     tower, the "OS synced to SIN feed" chain with Fuller sending the player to Cross, the "SIN tower uplink complete"
///     reward (8,917 XP in a 1.7 recording) and the Rental Cobra P-1 LGV. Each step shows the game's mission name and
///     objective in the mission frame and a point on the map. Who did it is kept per character in
///     %LocalAppData%\PIN\story_progress.json.
/// </summary>
public sealed class SinTowerMission : BaseEncounter, IInteractionHandler
{
    public const uint ZoneId = 448;

    private const uint SinUplinkType = 291;                 // "Copacabana SIN Uplink"
    private static readonly Vector3 TowerSpot = new(-312.56f, -416.05f, 417.76f);
    private static readonly Vector3 CrossSpot = new(-369f, -455f, 428.4f);   // Supply Officer Cross (the mission waypoint 778)
    private const float StartRadius = 250f;                 // entering Copacabana starts it
    private const float TowerReach = 15f;
    private const float CrossReach = 5f;

    // Mission names and objectives (dblocalization::LocalizedText of clientmissions 469 and 849)
    private const uint NameSinUplink = 202281;              // "SIN Uplink: Copacabana"
    private const uint TextHeadToTower = 438316;            // "Head towards the SIN tower"
    private const uint TextInterface = 202287;              // "Interface with the SIN tower"
    private const uint NameFirstVehicle = 562175;           // "Reputation Reward: Your First Vehicle!"
    private const uint TextClaimLgv = 562178;               // "Claim your LGV from Supply Officer Cross"
    private const uint TextEnjoyRide = 563389;              // "Enjoy Your New Ride!"
    private const uint TextUplinkComplete = 860567;         // "SIN tower uplink complete", title of the reward
    private const uint TextMissionComplete = 10292;         // "Mission Complete"

    // Dialogs (dbdialogdata::DialogScript)
    private const uint DialogAeroAtTower = 43638;           // Aero: here's the SIN tower, link up...
    private const uint DialogUplinked = 43771;              // OS synced to SIN feed, Aero, then Fuller: go see the quartermaster
    private const ulong UplinkedTalkMs = 22_000;

    private const uint UplinkXp = 8917;
    private const uint RentalCobra = 141541;                // "Rental Cobra P-1 LGV"

    public const string MissionId = "sin-uplink-copacabana";

    private static readonly string ProgressFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PIN", "story_progress.json");
    private static readonly object FileLock = new();

    private readonly Dictionary<ulong, Run> _runs = new();      // character entity id -> progress
    private readonly HashSet<ulong> _checked = new();           // character entity ids whose progress was read
    private DeployableEntity? _tower;
    private ulong _lastTick;

    private enum Step
    {
        HeadToTower,
        Interface,
        Uplinked,
        ClaimLgv,
        Done,
    }

    private sealed class Run(INetworkPlayer player)
    {
        public INetworkPlayer Player { get; } = player;

        public Step Step { get; set; } = Step.HeadToTower;

        public ulong StepAt { get; set; }

        public HudArc? Arc { get; set; }
    }

    public SinTowerMission(IShard shard, ulong entityId)
        : base(shard, entityId, new HashSet<INetworkPlayer>())
    {
    }

    /// <summary>The game's map marker of the step the player is at: the mission's name, the objective under it</summary>
    public IEnumerable<AeroMessages.GSS.Character.Controller.PersonalMapMarkerData> NativeMarkersFor(INetworkPlayer player)
    {
        if (player.CharacterEntity == null || !_runs.TryGetValue(player.CharacterEntity.EntityId, out var run))
        {
            yield break;
        }

        var encounter = run.Arc?.EntityId ?? EntityId;
        switch (run.Step)
        {
            case Step.HeadToTower:
                yield return NativeMapMarkers.Make(NativeMapMarkers.CoreMission, NameSinUplink, TextHeadToTower, _tower?.Position ?? TowerSpot, encounter, 1);
                break;
            case Step.Interface:
                yield return NativeMapMarkers.Make(NativeMapMarkers.CoreMission, NameSinUplink, TextInterface, _tower?.Position ?? TowerSpot, encounter, 1);
                break;
            case Step.ClaimLgv:
                yield return NativeMapMarkers.Make(NativeMapMarkers.CoreMission, NameFirstVehicle, TextClaimLgv, CrossSpot, encounter, 2);
                break;
        }
    }

    /// <summary>Points for Otto's map markers: where the player has to go now</summary>
    public IEnumerable<(string Label, Vector3 At)> MarkersFor(INetworkPlayer player)
    {
        if (player.CharacterEntity == null || !_runs.TryGetValue(player.CharacterEntity.EntityId, out var run))
        {
            yield break;
        }

        switch (run.Step)
        {
            case Step.HeadToTower or Step.Interface:
                yield return ("Tour SIN de Copacabana", _tower?.Position ?? TowerSpot);
                break;
            case Step.ClaimLgv:
                yield return ("Quartier-maître Cross", CrossSpot);
                break;
        }
    }

    public void Tick(ulong now)
    {
        if (now < _lastTick + 1000)
        {
            return;
        }

        _lastTick = now;
        HookTower();
        foreach (var player in Shard.Clients.Values.Where(p => p.CanReceiveGSS && p.CharacterEntity != null))
        {
            var me = player.CharacterEntity;
            if (!_runs.TryGetValue(me.EntityId, out var run))
            {
                if (Vector3.Distance(me.Position, TowerSpot) < StartRadius && _checked.Add(me.EntityId) && !IsDone(player.CharacterId))
                {
                    Begin(player, now);
                }

                continue;
            }

            Advance(run, now);
        }

        // Players that left
        var here = Shard.Clients.Values.Where(p => p.CharacterEntity != null).Select(p => p.CharacterEntity.EntityId).ToHashSet();
        foreach (var gone in _runs.Where(r => !here.Contains(r.Key)).ToList())
        {
            HideArc(gone.Value);
            _runs.Remove(gone.Key);
        }

        _checked.RemoveWhere(id => !here.Contains(id));
    }

    /// <summary>Starts it again for a player (the mission command), done or not</summary>
    public string Restart(INetworkPlayer player)
    {
        if (player.CharacterEntity == null)
        {
            return "Il faut un personnage en jeu.";
        }

        if (_runs.Remove(player.CharacterEntity.EntityId, out var old))
        {
            HideArc(old);
        }

        SetDone(player.CharacterId, false);
        Begin(player, Shard.CurrentTimeLong);
        return "Mission « Liaison SIN : Copacabana » relancée : va à la tour SIN de Copacabana.";
    }

    // The E on the SIN tower (2 s), for those at the step "Interface with the SIN tower"
    public void OnInteraction(BaseEntity actingEntity, BaseEntity target)
    {
        if (actingEntity is not CharacterEntity character || !_runs.TryGetValue(character.EntityId, out var run) || run.Step is not (Step.HeadToTower or Step.Interface))
        {
            return;
        }

        var now = Shard.CurrentTimeLong;
        run.Step = Step.Uplinked;
        run.StepAt = now;
        HideArc(run);
        DialogLines.Play(Shard, run.Player, DialogUplinked);

        // The reward of the uplink: the XP and its notice ("SIN tower uplink complete")
        Shard.Progression.AwardXp(run.Player, UplinkXp, uiType: global::GameServer.Systems.Progression.XpRewardUiType.FromMission);
        RewardHud.Screen(run.Player, TextUplinkComplete, [], [(RewardStatNames.ExperiencePoints, UplinkXp)], 2, UplinkXp);
        Tell(run.Player, $"[Mission] Liaison avec la tour SIN terminée : +{UplinkXp} XP. La carte de la zone est à jour : sers-toi-en pour trouver des activités.");
    }

    private void Begin(INetworkPlayer player, ulong now)
    {
        var run = new Run(player) { StepAt = now };
        _runs[player.CharacterEntity.EntityId] = run;
        ShowArc(run, NameSinUplink, TextHeadToTower);
        Tell(player, "[Mission] Liaison SIN : Copacabana. Rends-toi à la tour SIN de Copacabana et synchronise-toi (touche E).");
    }

    private void Advance(Run run, ulong now)
    {
        var me = run.Player.CharacterEntity;
        switch (run.Step)
        {
            case Step.HeadToTower:
                if (Vector3.Distance(me.Position, _tower?.Position ?? TowerSpot) <= TowerReach)
                {
                    run.Step = Step.Interface;
                    run.StepAt = now;
                    DialogLines.Play(Shard, run.Player, DialogAeroAtTower);
                    ShowArc(run, NameSinUplink, TextInterface);
                }

                break;

            case Step.Uplinked:
                // Fuller sends the player to Cross once the lines are over
                if (now - run.StepAt >= UplinkedTalkMs)
                {
                    run.Step = Step.ClaimLgv;
                    run.StepAt = now;
                    ShowArc(run, NameFirstVehicle, TextClaimLgv);
                    Tell(run.Player, "[Mission] Récompense de réputation : votre premier véhicule ! Va le récupérer auprès du quartier-maître Cross.");
                }

                break;

            case Step.ClaimLgv:
                if (Vector3.Distance(me.Position, CrossSpot) <= CrossReach)
                {
                    run.Step = Step.Done;
                    run.StepAt = now;
                    run.Player.Inventory.CreateItem(RentalCobra);
                    RewardHud.Pickup(run.Player, RentalCobra, 1, AeroMessages.GSS.Character.Event.SimulateLootPickup.Type.MissionReward);
                    ShowArc(run, NameFirstVehicle, TextEnjoyRide);
                    var player = run.Player;
                    Shard.Post(() => RewardHud.Banner(Shard, player, TextMissionComplete), 1_500);
                    Tell(run.Player, "[Mission] Voici ta Cobra P-1 de location : elle est dans tes consommables. Profite de ton nouveau joujou !");
                    SetDone(run.Player.CharacterId, true);
                }

                break;

            case Step.Done:
                if (now - run.StepAt >= 8_000)
                {
                    HideArc(run);
                }

                break;
        }
    }

    // The game's SIN tower of Copacabana, told to come to us when someone interfaces with it
    private void HookTower()
    {
        if (_tower != null && Shard.Entities.ContainsKey(_tower.EntityId))
        {
            return;
        }

        _tower = Shard.Entities.Values.OfType<DeployableEntity>()
            .Where(d => d.Type == SinUplinkType)
            .OrderBy(d => Vector3.Distance(d.Position, TowerSpot))
            .FirstOrDefault();
        if (_tower != null)
        {
            _tower.Encounter = new EncounterComponent { EncounterId = EntityId, Instance = this, Events = EncounterComponent.Event.Interaction };
        }
    }

    private void ShowArc(Run run, uint name, uint activity)
    {
        HideArc(run);
        var guid = Shard.GetNextGuid((byte)Controller.Encounter);
        run.Arc = new HudArc(Shard, guid, run.Player, name, activity);
        Shard.EncounterMan.Add(guid, run.Arc);
    }

    private void HideArc(Run run)
    {
        if (run.Arc != null)
        {
            Shard.EncounterMan.Remove(run.Arc);
            run.Arc = null;
        }
    }

    private void Tell(INetworkPlayer player, string message) => Shard.Chat.SendToPlayer(message, ChatChannel.Zone, player);

    private static Dictionary<string, List<string>> ReadProgress()
    {
        try
        {
            return File.Exists(ProgressFile)
                ? JsonSerializer.Deserialize<Dictionary<string, List<string>>>(File.ReadAllText(ProgressFile)) ?? new()
                : new();
        }
        catch (Exception)
        {
            return new();
        }
    }

    public static bool IsDone(ulong characterId)
    {
        lock (FileLock)
        {
            return ReadProgress().TryGetValue(characterId.ToString(), out var done) && done.Contains(MissionId);
        }
    }

    private static void SetDone(ulong characterId, bool done)
    {
        lock (FileLock)
        {
            var all = ReadProgress();
            var key = characterId.ToString();
            var list = all.TryGetValue(key, out var l) ? l : new List<string>();
            list.Remove(MissionId);
            if (done)
            {
                list.Add(MissionId);
            }

            all[key] = list;
            Directory.CreateDirectory(Path.GetDirectoryName(ProgressFile)!);
            File.WriteAllText(ProgressFile, JsonSerializer.Serialize(all, new JsonSerializerOptions { WriteIndented = true }));
        }
    }

    /// <summary>The mission frame of one player: the game's mission name and the current objective</summary>
    private sealed class HudArc : BaseEncounter
    {
        public HudArc(IShard shard, ulong entityId, INetworkPlayer player, uint name, uint activity)
            : base(shard, entityId, player)
        {
            View = new AeroMessages.GSS.Generic.Event.EncounterView.ArcView
            {
                arc_nameProp = name,
                activity_stringProp = activity,
                activity_visibleProp = 1,
                healthbar_1_visibleProp = 0,
            };
        }

        public override AeroMessages.GSS.Generic.Event.EncounterView.ArcView View { get; }
    }
}
