using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Aero.Gen;
using AeroMessages.GSS.Generic;
using AeroMessages.GSS.Generic.Event.EncounterView;
using GameServer.Entities;
using GameServer.Entities.Character;
using GameServer.Entities.Deployable;
using GameServer.Entities.Outpost;
using GameServer.Enums;
using GameServer.Extensions;
using GameServer.Protocol;
using GameServer.Systems.Population;
using Shared.Content.Zones.Encounters;

namespace GameServer.Systems.Encounters.Encounters;

/// <summary>
///     A watchtower held by a hostile garrison. While the hostiles hold it, the outpost shows their faction, players can't
///     respawn there and its services don't work. Once a player near the tower has killed the whole garrison, the tower
///     goes to the friendly faction, the services work and the garrison stops spawning. After <see
///     cref="ZoneWatchtowerCapture.RetakeSeconds" /> the hostiles take it back and a fresh garrison spawns.
/// </summary>
public class WatchtowerCapture : BaseEncounter, IInteractionHandler
{
    private const ulong BannerDelayMs = 1500;

    private readonly ZoneWatchtowerCapture _def;

    private bool _heldByHostiles = true;
    private bool _garrisonSeen;
    private bool _garrisonCleared;

    // The encounter frame, shown to the players near the tower while the hostiles hold it
    private readonly HashSet<INetworkPlayer> _viewers = [];
    private readonly ArcView _arcView = new();
    private uint _arcActivity;
    private ulong _retakeAt;

    // The Chosen bomb, while it's there
    private DeployableEntity _bomb;
    private readonly List<DeployableEntity> _generators = [];
    private ulong _bombExplodesAt;
    private bool _bombDefusable;
    private DeployableEntity _disarmedBomb;

    private bool BombActive => _bomb != null;

    // The Chosen device that brings the garrison back, while the hostiles hold the tower
    private DeployableEntity _spawner;
    private bool _spawnerDestroyed;
    private ulong _garrisonGoneSince;

    private bool SpawnerAlive => _spawner != null && !IsGone(_spawner);

    // The Chosen squad attacking the tower, while the players hold it
    private readonly List<CharacterEntity> _attackers = [];
    private bool _attackActive;
    private ulong _attackStartedAt;
    private ulong _captureLeftMs;
    private ulong _lastAttackTick;
    private uint _arcName;
    private readonly List<DeployableEntity> _pods = [];
    private readonly Dictionary<ulong, Vector3> _attackerTargets = [];
    private bool _squadLanded;
    private ulong _landedAt;
    private ulong _podGoneAt;

    public WatchtowerCapture(IShard shard, ulong entityId, ZoneWatchtowerCapture def)
        : base(shard, entityId, new HashSet<INetworkPlayer>())
    {
        _def = def;
    }

    public bool HeldByHostiles => _heldByHostiles;

    public override void OnUpdate(ulong currentTime)
    {
        // Regions can be swapped out by a content reload, so they're looked up every time
        var region = Shard.Population.Regions.FirstOrDefault(state => state.Region.Id == _def.Region);

        if (_heldByHostiles)
        {
            UpdateHeld(region, currentTime);
        }
        else
        {
            if (region != null)
            {
                region.Suspended = true;
            }

            if (_def.Attack == null)
            {
                if (currentTime >= _retakeAt)
                {
                    Retake(region);
                }
            }
            else if (_attackActive)
            {
                UpdateAttack(currentTime);
            }
            else if (currentTime >= _retakeAt && PlayerNear())
            {
                StartAttack(currentTime);
            }
        }

        ApplyToWorld();
        UpdateArcFrame();
    }

    /// <summary>Hands the tower over right away, for the admin command.</summary>
    public void ForceCapture(ulong currentTime) => Capture(currentTime);

    /// <summary>Kills the garrison's turn and drops the bomb right away, for the admin command.</summary>
    public bool ForceBomb(ulong currentTime)
    {
        if (!_heldByHostiles || _def.Bomb == null || BombActive)
        {
            return false;
        }

        _garrisonSeen = true;
        _garrisonCleared = true;
        StartBomb(currentTime);
        return true;
    }

    /// <summary>Sends the Chosen squad right away, for the admin command.</summary>
    public bool ForceAttack(ulong currentTime)
    {
        if (_heldByHostiles || _def.Attack == null || _attackActive)
        {
            return false;
        }

        StartAttack(currentTime);
        return true;
    }

    /// <summary>Gives the tower back to the hostiles right away, for the admin command.</summary>
    public void ForceRetake() => Retake(Shard.Population.Regions.FirstOrDefault(state => state.Region.Id == _def.Region));

    public string Describe(ulong currentTime) => _heldByHostiles
        ? $"{_def.Id}: held by faction {_def.HostileFaction}, {(SpawnerAlive ? "Chosen device standing, " : _def.Spawner != null ? "Chosen device destroyed, " : string.Empty)}garrison {(BombActive ? $"dead, bomb {(_bombDefusable ? "can be defused" : "shielded")}, goes off in {(_bombExplodesAt > currentTime ? (_bombExplodesAt - currentTime) / 1000 : 0)} s" : _garrisonCleared ? "dead, hack the terminal" : _garrisonSeen ? "standing" : "not seen yet")}"
        : _attackActive
            ? $"{_def.Id}: held by faction {_def.FriendlyFaction}, under attack by {_attackers.Count(npc => npc.IsAlive)} Chosen, captured in {_captureLeftMs / 1000} s"
            : $"{_def.Id}: held by faction {_def.FriendlyFaction}, next attack in {(_retakeAt > currentTime ? (_retakeAt - currentTime) / 1000 : 0)} s{(_def.Attack != null ? " (needs a player near)" : string.Empty)}";

    private void UpdateHeld(RegionState region, ulong currentTime)
    {
        if (region == null)
        {
            return;
        }

        // Nobody near: the region despawned its garrison and the Chosen fortify the tower again, it all comes back with the next player
        if (!region.IsActive)
        {
            region.Suspended = false;
            _garrisonSeen = false;
            _garrisonCleared = false;
            _garrisonGoneSince = 0;
            RemoveBomb();
            if (_spawner != null && IsGone(_spawner))
            {
                _spawner = null;
            }

            _spawnerDestroyed = false;

            return;
        }

        EnsureSpawner();
        if (_spawner != null && !_spawnerDestroyed && IsGone(_spawner))
        {
            _spawnerDestroyed = true;
            Shard.Logger.Information("Chosen device of watchtower {Id} was destroyed", _def.Id);
            Announce(_def.Spawner.DestroyedMessage);
        }

        // Without its device, the garrison doesn't come back
        region.Suspended = _def.Spawner != null && _spawnerDestroyed;

        if (BombActive)
        {
            UpdateBomb(currentTime);
            return;
        }

        var alive = region.Groups.SelectMany(group => group.Members).Count(npc => npc.IsAlive);
        if (alive > 0)
        {
            // A garrison that respawned before anyone hacked the terminal has to be beaten again
            _garrisonSeen = true;
            _garrisonCleared = false;
            _garrisonGoneSince = 0;
        }
        else if (_garrisonSeen && !_garrisonCleared && SpawnerAlive)
        {
            // The device brings the garrison back after a while
            if (_garrisonGoneSince == 0)
            {
                _garrisonGoneSince = currentTime;
            }
            else if (currentTime - _garrisonGoneSince >= _def.Spawner.RespawnSeconds * 1000UL)
            {
                _garrisonGoneSince = 0;
                Shard.Population.Respawn(_def.Region);
            }
        }
        else if (_garrisonSeen && !_garrisonCleared)
        {
            if (string.IsNullOrEmpty(_def.Terminal))
            {
                Capture(currentTime);
            }
            else
            {
                _garrisonCleared = true;
                if (_def.Bomb is { } bomb && Rng.NextDouble() < bomb.Chance)
                {
                    StartBomb(currentTime);
                }
                else
                {
                    Shard.Logger.Information("Garrison of watchtower {Id} is dead, its terminal can be hacked", _def.Id);
                    Announce(_def.ClearedMessage);
                }
            }
        }
    }

    public void OnInteraction(BaseEntity actingEntity, BaseEntity target)
    {
        if (BombActive && _bombDefusable && target == _bomb && actingEntity is CharacterEntity { IsPlayerControlled: true })
        {
            DefuseBomb();
            return;
        }

        if (!_heldByHostiles || BombActive || !_garrisonCleared
            || actingEntity is not CharacterEntity { IsPlayerControlled: true }
            || string.IsNullOrEmpty(_def.Terminal)
            || !Shard.EntityMan.TryGetContentDeployable(_def.Terminal, out var terminal)
            || target != terminal)
        {
            return;
        }

        Capture(Shard.CurrentTimeLong);
    }

    private void Capture(ulong currentTime)
    {
        _heldByHostiles = false;
        _garrisonSeen = false;
        _garrisonCleared = false;
        _garrisonGoneSince = 0;
        RemoveBomb();
        RemoveDisarmedBomb();
        RemoveSpawner();
        _retakeAt = currentTime + (_def.RetakeSeconds.Pick(Rng) * 1000UL);

        var region = Shard.Population.Regions.FirstOrDefault(state => state.Region.Id == _def.Region);
        if (region != null)
        {
            region.Suspended = true;
        }

        Shard.Logger.Information("Watchtower {Id} (outpost {Outpost}) was taken by faction {Faction}", _def.Id, _def.Outpost, _def.FriendlyFaction);
        Announce(_def.CapturedMessage);
        // The client drops a banner that arrives while it's still closing the hack of the terminal, so it waits a moment
        Shard.Post(() => ShowBanner(_def.CapturedBanner), BannerDelayMs);
        ApplyToWorld();
    }

    private void Retake(RegionState region)
    {
        _heldByHostiles = true;
        _garrisonSeen = false;
        _garrisonCleared = false;
        _garrisonGoneSince = 0;
        RemoveBomb();
        EndAttack(removeAttackers: true);
        RemoveSpawner();
        _spawnerDestroyed = false;

        if (region != null)
        {
            region.Suspended = false;
            Shard.Population.Respawn(_def.Region);
        }

        Shard.Logger.Information("Watchtower {Id} (outpost {Outpost}) was taken back by faction {Faction}", _def.Id, _def.Outpost, _def.HostileFaction);
        Announce(_def.LostMessage);
        Shard.Post(() => ShowBanner(_def.LostBanner), BannerDelayMs);
        ApplyToWorld();
    }

    private void ApplyToWorld()
    {
        var faction = _heldByHostiles ? _def.HostileFaction : _def.FriendlyFaction;

        if (FindOutpost() is { } outpost && outpost.Outpost_ObserverView.FactionIdProp != faction)
        {
            outpost.Outpost_ObserverView.FactionIdProp = faction;
        }

        ApplyToTerminal();

        foreach (var id in _def.Services)
        {
            if (!Shard.EntityMan.TryGetContentDeployable(id, out var service))
            {
                continue;
            }

            if (_heldByHostiles && service.Encounter == null)
            {
                // An encounter component that handles no events makes the deployable refuse every interaction
                service.Encounter = new EncounterComponent { EncounterId = EntityId, Instance = this, Events = 0 };
            }
            else if (!_heldByHostiles && service.Encounter?.Instance == this)
            {
                service.Encounter = null;
            }
        }
    }

    private void ApplyToTerminal()
    {
        if (string.IsNullOrEmpty(_def.Terminal) || !Shard.EntityMan.TryGetContentDeployable(_def.Terminal, out var terminal))
        {
            return;
        }

        if (_heldByHostiles)
        {
            // Locked while the garrison stands, hackable once it's dead
            var events = _garrisonCleared && !BombActive ? EncounterComponent.Event.Interaction : (EncounterComponent.Event)0;
            if (terminal.Encounter == null)
            {
                terminal.Encounter = new EncounterComponent { EncounterId = EntityId, Instance = this, Events = events };
            }
            else if (terminal.Encounter.Instance == this)
            {
                terminal.Encounter.Events = events;
            }
        }
        else if (terminal.Encounter?.Instance == this)
        {
            terminal.Encounter = null;
        }
    }

    private OutpostEntity FindOutpost()
    {
        return Shard.Outposts.TryGetValue(Shard.ZoneId, out var outposts) && outposts.TryGetValue(_def.Outpost, out var outpost)
            ? outpost
            : null;
    }

    private void Announce(string message)
    {
        if (!string.IsNullOrWhiteSpace(message))
        {
            Shard.Chat.SendToAll(message, ChatChannel.Zone, null);
        }
    }

    private void ShowBanner(uint textId)
    {
        if (textId == 0)
        {
            return;
        }

        var center = FindOutpost()?.Position;
        var message = new DisplayUiNotification
        {
            LocalizedTextId = textId,
            Duration = 6,
            Arguments = [],
            Banner = DisplayUiNotification.BannerType.Normal,
        };

        foreach (var player in Shard.Clients.Values)
        {
            var character = player.CharacterEntity;
            if (character == null || !player.CanReceiveGSS)
            {
                continue;
            }

            if (center is { } position && Vector3.Distance(position, character.Position) > _def.BannerRange)
            {
                continue;
            }

            player.NetChannels[ChannelType.ReliableGss].SendMessage(message, Shard.InstanceId);
        }
    }

    private void UpdateArcFrame()
    {
        if (_def.ArcName == 0)
        {
            return;
        }

        var name = _attackActive ? _def.Attack.ArcName : _def.ArcName;
        var activity = _attackActive ? _def.Attack.ArcText
            : !_heldByHostiles ? 0
            : BombActive ? (_bombDefusable ? _def.Bomb.DefuseText : _def.Bomb.GeneratorsText)
            : SpawnerAlive ? _def.Spawner.ArcText
            : _garrisonCleared ? _def.ArcHackText : _def.ArcKillText;
        var center = FindOutpost()?.Position;

        // A new name takes a new frame
        if (name != _arcName)
        {
            if (_viewers.Count > 0)
            {
                SendTo(_viewers, new EncounterUIScopeOut { EncounterId = AeroEntityId });
                _viewers.Clear();
            }

            _arcName = name;
            _arcActivity = activity;
            _arcView.ClearViewChanges();
        }

        // Who should see the frame: players near the tower while the hostiles hold it or attack it
        var wanted = new HashSet<INetworkPlayer>();
        if ((_heldByHostiles || _attackActive) && center is { } position)
        {
            foreach (var player in Shard.Clients.Values)
            {
                if (player.CanReceiveGSS && player.CharacterEntity != null
                    && Vector3.Distance(position, player.CharacterEntity.Position) <= _def.BannerRange)
                {
                    wanted.Add(player);
                }
            }
        }

        var gone = _viewers.Where(player => !wanted.Contains(player)).ToList();
        if (gone.Count > 0)
        {
            SendTo(gone, new EncounterUIScopeOut { EncounterId = AeroEntityId });
            _viewers.ExceptWith(gone);
        }

        // The ones already watching get the change of the activity line
        if (activity != _arcActivity)
        {
            _arcActivity = activity;
            _arcView.activity_stringProp = activity;
            _arcView.activity_visibleProp = (ushort)(activity != 0 ? 1 : 0);
            var size = _arcView.GetPackedChangesSize();
            if (size > 0 && _viewers.Count > 0)
            {
                var changes = new byte[size];
                _arcView.PackChanges(changes);
                SendTo(_viewers, new EncounterUIUpdate(size) { EncounterId = AeroEntityId, ShadowFieldValues = changes, SinCardChanges = [] });
            }
            else
            {
                _arcView.ClearViewChanges();
            }
        }

        // The newcomers get the whole frame
        var added = wanted.Where(player => !_viewers.Contains(player)).ToList();
        if (added.Count > 0)
        {
            var full = new ArcView
            {
                arc_nameProp = name,
                activity_stringProp = activity,
                activity_visibleProp = (ushort)(activity != 0 ? 1 : 0),
                healthbar_1_visibleProp = 0,
            };
            var size = full.GetPackedChangesSize();
            var values = new byte[size];
            full.PackChanges(values);
            SendTo(added, new EncounterUIScopeIn(size) { EncounterId = AeroEntityId, Header = full.GetHeader(), SinCard = [], SchemaVersion = 2, ShadowFieldValues = values });
            _viewers.UnionWith(added);
        }
    }

    private void SendTo(IEnumerable<INetworkPlayer> players, IAero message)
    {
        if (!WireIds.TryGetGssWireIds(message.GetType(), Shard.Settings.GssProtocolVersion, out var typecode, out var messageId) || messageId == 0)
        {
            Shard.Logger.Error("Could not resolve GSS wire ids for {Type}", message.GetType().FullName);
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

    private void StartBomb(ulong currentTime)
    {
        var def = _def.Bomb;
        var anchor = FindTerminalPosition() ?? FindOutpost()?.Position ?? Vector3.Zero;
        var position = def.Position ?? anchor + new Vector3(3f, 3f, 0f);

        _bomb = Shard.EntityMan.SpawnDeployable(def.BombType, position, Quaternion.Identity);
        _bomb.Encounter = new EncounterComponent { EncounterId = EntityId, Instance = this, Events = 0 };
        _bombDefusable = false;
        _bombExplodesAt = currentTime + (def.Seconds * 1000UL);

        var spots = def.Generators.Count > 0
            ? def.Generators
            : Enumerable.Range(0, 3).Select(i => position + new Vector3(MathF.Cos(i * 2.094f) * 6f, MathF.Sin(i * 2.094f) * 6f, 0f)).ToList();
        foreach (var spot in spots)
        {
            _generators.Add(Shard.EntityMan.SpawnDeployable(def.GeneratorType, spot, Quaternion.Identity, overrideFactionId: _def.HostileFaction));
        }

        Shard.Logger.Information("Chosen bomb at watchtower {Id}, {Generators} generators, {Seconds} s", _def.Id, _generators.Count, def.Seconds);
        Announce(def.ArrivedMessage);
    }

    private void UpdateBomb(ulong currentTime)
    {
        if (!_bombDefusable && _generators.All(IsGone))
        {
            _bombDefusable = true;
            _bomb.Encounter.Events = EncounterComponent.Event.Interaction;
            Shard.Logger.Information("Shield generators of the bomb at watchtower {Id} are down", _def.Id);
        }

        if (currentTime >= _bombExplodesAt)
        {
            ExplodeBomb();
        }
    }

    private void DefuseBomb()
    {
        var position = _bomb.Position;
        RemoveBomb();

        // The disarmed bomb stays until the tower is taken, or for 30 s at most
        var disarmed = Shard.EntityMan.SpawnDeployable(_def.Bomb.DisarmedType, position, Quaternion.Identity);
        disarmed.Encounter = new EncounterComponent { EncounterId = EntityId, Instance = this, Events = 0 };
        _disarmedBomb = disarmed;
        Shard.Post(
            () =>
            {
                if (_disarmedBomb == disarmed)
                {
                    RemoveDisarmedBomb();
                }
            },
            30_000);

        Shard.Logger.Information("Bomb at watchtower {Id} was defused", _def.Id);
        Announce(_def.Bomb.DefusedMessage);
        Announce(_def.ClearedMessage);
        Shard.Post(() => ShowBanner(_def.Bomb.DefusedBanner), BannerDelayMs);
    }

    private void ExplodeBomb()
    {
        RemoveBomb();
        _garrisonSeen = false;
        _garrisonCleared = false;
        _garrisonGoneSince = 0;

        // The Chosen hold the tower as if nobody had touched it: a new arcporting beacon and the whole garrison
        RemoveSpawner();
        _spawnerDestroyed = false;
        EnsureSpawner();

        Shard.Logger.Information("Bomb at watchtower {Id} went off, the Chosen fortify the tower again", _def.Id);
        Shard.Population.Respawn(_def.Region);
        Announce(_def.Bomb.ExplodedMessage);
        ShowBanner(_def.Bomb.ExplodedBanner);
    }

    private void RemoveBomb()
    {
        if (_bomb != null && !IsGone(_bomb))
        {
            Shard.EntityMan.Remove(_bomb);
        }

        foreach (var generator in _generators.Where(generator => !IsGone(generator)))
        {
            Shard.EntityMan.Remove(generator);
        }

        _bomb = null;
        _generators.Clear();
        _bombDefusable = false;
    }

    private void RemoveDisarmedBomb()
    {
        if (_disarmedBomb != null && !IsGone(_disarmedBomb))
        {
            Shard.EntityMan.Remove(_disarmedBomb);
        }

        _disarmedBomb = null;
    }

    private bool IsGone(DeployableEntity deployable) => deployable.IsDead || !Shard.Entities.ContainsKey(deployable.EntityId);

    private Vector3? FindTerminalPosition()
    {
        return !string.IsNullOrEmpty(_def.Terminal) && Shard.EntityMan.TryGetContentDeployable(_def.Terminal, out var terminal)
            ? terminal.Position
            : null;
    }

    private void EnsureSpawner()
    {
        if (_def.Spawner == null || _spawner != null || _spawnerDestroyed)
        {
            return;
        }

        var anchor = FindTerminalPosition() ?? FindOutpost()?.Position ?? Vector3.Zero;
        var position = _def.Spawner.Position ?? anchor + new Vector3(-4f, -4f, 0f);
        _spawner = Shard.EntityMan.SpawnDeployable(_def.Spawner.Type, position, Quaternion.Identity, overrideFactionId: _def.HostileFaction);
        Shard.Logger.Information("Chosen device of watchtower {Id} placed at {Position}", _def.Id, position);
    }

    private void RemoveSpawner()
    {
        if (_spawner != null && !IsGone(_spawner))
        {
            Shard.EntityMan.Remove(_spawner);
        }

        _spawner = null;
    }

    private bool PlayerNear()
    {
        var center = FindOutpost()?.Position;
        return center is { } position && Shard.Clients.Values.Any(player => player.CanReceiveGSS && player.CharacterEntity != null
                                                                        && Vector3.Distance(position, player.CharacterEntity.Position) <= _def.BannerRange);
    }

    private void StartAttack(ulong currentTime)
    {
        var attack = _def.Attack;
        var tower = FindOutpost()?.Position ?? Vector3.Zero;

        // Pick the squads: from the configured places, else one from From
        var places = attack.Squads.Count > 0
            ? attack.Squads
            : new List<ZoneWatchtowerSquad> { new() { From = attack.From ?? tower + new Vector3(120f, 0f, 0f) } };
        var count = (int)Math.Clamp(attack.SquadCount.Pick(Rng), 1, Math.Max(1, places.Count));
        var squads = places.OrderBy(_ => Rng.Next()).Take(count).ToList();

        _attackers.Clear();
        _attackerTargets.Clear();
        _squadLanded = false;
        RemovePod();
        foreach (var squad in squads.Where(_ => attack.PodType != 0))
        {
            _pods.Add(Shard.EntityMan.SpawnDeployable(attack.PodType, squad.From, Quaternion.Identity, overrideFactionId: _def.HostileFaction));
        }

        // The squads step out once their pods have played their landing, the pod's build time in the SDB
        var buildMs = _pods.Count > 0 ? (ulong)(StaticDB.SDBInterface.GetDeployable(attack.PodType)?.BuildTimeMs ?? 0) : 0UL;
        _attackActive = true;
        _attackStartedAt = currentTime;
        _lastAttackTick = currentTime;
        _captureLeftMs = attack.CaptureSeconds * 1000UL;
        _podGoneAt = currentTime + buildMs + (attack.PodSeconds * 1000UL);

        Shard.Logger.Information("Chosen attack on watchtower {Id} with {Count} squads, they land in {Delay} ms", _def.Id, squads.Count, buildMs);
        Announce(attack.AttackMessage);
        ShowBanner(attack.AttackBanner);

        void Land()
        {
            if (!_attackActive)
            {
                return;
            }

            // Each squad takes its own side of the tower
            for (var i = 0; i < squads.Count; i++)
            {
                var angle = (i * MathF.Tau / squads.Count) + 0.4f;
                var target = squads.Count == 1 ? tower : tower + new Vector3(MathF.Cos(angle) * attack.Spread, MathF.Sin(angle) * attack.Spread, 0f);
                SpawnSquad(squads[i], target);
            }

            _squadLanded = true;
            _landedAt = Shard.CurrentTimeLong;
            Shard.Logger.Information("{Count} Chosen of the attack on watchtower {Id} landed", _attackers.Count, _def.Id);
        }

        if (buildMs == 0)
        {
            Land();
        }
        else
        {
            Shard.Post(Land, buildMs);
        }
    }

    private void SpawnSquad(ZoneWatchtowerSquad squad, Vector3 target)
    {
        var attack = _def.Attack;
        var members = squad.Members.Count > 0 ? squad.Members : attack.Members;
        var index = 0;
        foreach (var member in members)
        {
            for (var count = member.Count.Pick(Rng); count > 0; count--, index++)
            {
                var level = attack.Level is { } levels ? (byte)levels.Pick(Rng) : CharacterEntity.DefaultLevel;
                // Around the pod, out of its way
                var spot = squad.From + new Vector3(MathF.Cos(index * 1.3f) * 6f, MathF.Sin(index * 1.3f) * 6f, 0f);
                var npc = Shard.EntityMan.SpawnCharacter(member.Monster, spot, level: level);
                _attackers.Add(npc);
                _attackerTargets[npc.EntityId] = target;
                Shard.AI.MoveTo(npc, target);
            }
        }
    }

    private void UpdateAttack(ulong currentTime)
    {
        var attack = _def.Attack;
        var tower = FindOutpost()?.Position ?? Vector3.Zero;
        var elapsed = currentTime - _lastAttackTick;
        _lastAttackTick = currentTime;

        // The drop pod goes once it's destroyed or its time is up
        _pods.RemoveAll(pod => IsGone(pod));
        if (_pods.Count > 0 && _squadLanded && currentTime >= _podGoneAt)
        {
            RemovePod();
        }

        // Nothing to count before the squads stepped out of their pods and the shard added them, which takes a tick or two
        if (!_squadLanded || currentTime - _landedAt < 3000)
        {
            return;
        }

        var alive = _attackers.Where(npc => npc.IsAlive && Shard.Entities.ContainsKey(npc.EntityId)).ToList();
        if (alive.Count == 0 || currentTime - _attackStartedAt >= attack.GiveUpSeconds * 1000UL)
        {
            EndAttack(removeAttackers: alive.Count > 0);
            _retakeAt = currentTime + (_def.RetakeSeconds.Pick(Rng) * 1000UL);
            Shard.Logger.Information("Watchtower {Id} was defended", _def.Id);
            Announce(attack.DefendedMessage);
            ShowBanner(attack.DefendedBanner);
            return;
        }

        // The countdown only runs while one of them stands at the tower
        var inside = alive.Any(npc => Vector3.Distance(npc.Position, tower) <= attack.CaptureRadius);
        if (inside)
        {
            _captureLeftMs = elapsed >= _captureLeftMs ? 0 : _captureLeftMs - elapsed;
            if (_captureLeftMs == 0)
            {
                Shard.Logger.Information("Watchtower {Id} fell to the attack", _def.Id);
                EndAttack(removeAttackers: true);
                Retake(Shard.Population.Regions.FirstOrDefault(state => state.Region.Id == _def.Region));
            }
        }
        else
        {
            // Stragglers keep walking to their side of the tower
            foreach (var npc in alive.Where(npc => npc.NpcMovement != null && Vector3.Distance(npc.Position, tower) > attack.CaptureRadius))
            {
                Shard.AI.MoveTo(npc, _attackerTargets.GetValueOrDefault(npc.EntityId, tower));
            }
        }
    }

    private void EndAttack(bool removeAttackers)
    {
        if (removeAttackers)
        {
            foreach (var npc in _attackers.Where(npc => Shard.Entities.ContainsKey(npc.EntityId)))
            {
                Shard.EntityMan.Remove(npc);
            }
        }

        _attackers.Clear();
        _attackActive = false;
        _squadLanded = false;
        RemovePod();
    }

    private void RemovePod()
    {
        foreach (var pod in _pods.Where(pod => !IsGone(pod)))
        {
            Shard.EntityMan.Remove(pod);
        }

        _pods.Clear();
    }
}
