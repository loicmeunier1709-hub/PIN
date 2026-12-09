using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using GameServer.Entities;
using GameServer.Entities.Character;
using GameServer.Entities.Thumper;
using GameServer.Enums;
using GameServer.Protocol;
using GameServer.Systems.Dialog;
using AeroMessages.GSS;
using AeroMessages.GSS.Character.Event;

namespace GameServer.Systems.Encounters.Encounters;

/// <summary>
///     A thumper someone called down. It lands, warms up and thumps for five minutes while the noise draws waves of
///     creatures to it, then it closes and leaves. Whoever stands near it when it's sent back, or when it finishes,
///     gets what it dug: crystite and ore, more for a bigger thumper, less for one sent back early.
///     The live servers decided both from resource maps of every zone that never reached the client, so the waves and
///     the yield here are this server's own design.
/// </summary>
public class Thumper : BaseEncounter, IInteractionHandler
{
    private const uint CrystiteId = 10;
    private const float RewardRange = 60f;
    private const ulong FirstWaveDelayMs = 20_000;
    private const ulong WaveIntervalMs = 50_000;

    // Creatures this close to the thumper hit it, each for a share of its health per second
    private const float AttackRange = 12f;
    private const float DamageSharePerSecond = 0.001f;

    // What the noise draws in New Eden and anywhere else for now: Aranhas, spitting Aranhas and workers.
    // No crabs, the plain crab (587) neither attacks nor does anything.
    private static readonly uint[] _waveMonsters = [2342, 2343, 2345];

    private static readonly uint _updateFrequency = ThumperState.THUMPING.CountdownTime() / 100;
    private readonly ThumperEntity _thumper;
    private readonly List<CharacterEntity> _waveNpcs = [];
    private ulong _lastUpdate;
    private ulong _nextWaveAt;
    private int _wave;
    private bool _rewarded;
    private ulong _lastDamageTick;
    private bool _warnedHalfHealth;

    public Thumper(IShard shard, ulong entityId, HashSet<INetworkPlayer> participants, ThumperEntity thumperEntity)
        : base(shard, entityId, participants)
    {
        _thumper = thumperEntity;

        Shard.EncounterMan.StartUpdatingEncounter(this);
    }

    public void OnInteraction(BaseEntity actingEntity, BaseEntity target)
    {
        switch ((ThumperState)_thumper.StateInfo.State)
        {
            case ThumperState.THUMPING:
                // Sent back early: it keeps what it dug so far
                Reward(_thumper.Progress);
                Shard.Abilities.HandleActivateAbility(Shard, _thumper, 34216);

                _thumper.TransitionToState(ThumperState.LEAVING);
                break;
            case ThumperState.COMPLETED:
                _thumper.StateInfo = _thumper.StateInfo with { CountdownTime = Shard.CurrentTime };
                break;
        }
    }

    public override void OnUpdate(ulong currentTime)
    {
        if (Shard.CurrentTime >= _thumper.StateInfo.CountdownTime)
        {
            switch ((ThumperState)_thumper.StateInfo.State)
            {
                case ThumperState.LANDING:
                    Shard.Abilities.HandleActivateAbility(Shard, _thumper, _thumper.LandedAbility);
                    DialogLines.PlayAll(Shard, Participants, DialogLines.Pick(DialogLines.ThumperLanded));
                    break;
                case ThumperState.WARMINGUP:
                    Shard.Abilities.HandleActivateAbility(Shard, _thumper, 34579);
                    _nextWaveAt = currentTime + FirstWaveDelayMs;
                    break;
                case ThumperState.THUMPING:
                    _thumper.SetProgress(1);
                    Shard.Abilities.HandleActivateAbility(Shard, _thumper, 34215);
                    Reward(1f);
                    break;
                case ThumperState.CLOSING:
                    break;
                case ThumperState.COMPLETED:
                    Shard.Abilities.HandleActivateAbility(Shard, _thumper, 34216);
                    break;
                case ThumperState.LEAVING:
                    OnSuccess();
                    break;
            }

            if (_thumper.StateInfo.State < (byte)ThumperState.LEAVING)
            {
                _thumper.TransitionToState((ThumperState)(_thumper.StateInfo.State + 1));
            }
        }
        else if (_thumper.StateInfo.State == (byte)ThumperState.THUMPING)
        {
            if (currentTime > _lastUpdate + _updateFrequency)
            {
                _thumper.SetProgress((float)(Shard.CurrentTime - _thumper.StateInfo.Time)
                                    / (_thumper.StateInfo.CountdownTime - _thumper.StateInfo.Time));

                _lastUpdate = currentTime;
            }

            if (_nextWaveAt != 0 && currentTime >= _nextWaveAt)
            {
                SpawnWave();
                _nextWaveAt = currentTime + WaveIntervalMs;
            }

            if (AttackThumper(currentTime))
            {
                return;
            }
        }
    }

    public override void OnSuccess()
    {
        Shard.EncounterMan.StopUpdatingEncounter(this);

        // The creatures it drew go with it
        foreach (var npc in _waveNpcs.Where(npc => npc.IsAlive && Shard.Entities.ContainsKey(npc.EntityId)))
        {
            Shard.EntityMan.Remove(npc);
        }

        _waveNpcs.Clear();
        Shard.EntityMan.Remove(_thumper);

        base.OnSuccess();
    }

    private void SpawnWave()
    {
        _wave++;
        var count = 2 + _thumper.Tier + (_wave / 2);
        var level = (byte)Math.Clamp((int)(_thumper.Owner?.Level ?? 10), 1, 50);
        var center = _thumper.Position;

        for (var i = 0; i < count; i++)
        {
            var angle = (float)(Rng.NextDouble() * MathF.Tau);
            var distance = 30f + ((float)Rng.NextDouble() * 15f);
            var spot = center + new Vector3(MathF.Cos(angle) * distance, MathF.Sin(angle) * distance, 2f);
            var monster = _waveMonsters[Rng.Next(_waveMonsters.Length)];
            var npc = Shard.EntityMan.SpawnCharacter(monster, spot, level: level);
            _waveNpcs.Add(npc);
            Shard.AI.MoveTo(npc, center);
        }

        Shard.Logger.Information("Thumper {Id} drew wave {Wave}: {Count} creatures at level {Level}", EntityId, _wave, count, level);
    }

    private void Reward(float progress)
    {
        if (_rewarded)
        {
            return;
        }

        _rewarded = true;
        progress = Math.Clamp(progress, 0f, 1f);

        // What the ground holds where it stands, the same the scan hammer reads there. A thumper only digs the ores
        // its tier can handle, like the live game: a stock thumper iron, mark I tungsten too, II titanium, III uranium.
        // Its capacity goes to the ground's ores by their share, what it can't dig is lost.
        var (ores, richness, _) = Resources.ResourceMap.At(Shard, _thumper.Position);
        var diggable = Math.Min(_thumper.Tier + 1, Resources.ResourceMap.Ores.Count);
        var capacity = (250f + (25f * _thumper.Tier)) * progress * richness;
        var crystite = (uint)MathF.Round(800f * (_thumper.Tier + 1) * progress * richness);
        var dug = ores
            .Where(ore => Resources.ResourceMap.Ores.ToList().IndexOf(ore.Ore) < diggable)
            .Select(ore => (ore.Ore, Amount: (uint)MathF.Round(capacity * ore.Share)))
            .Where(ore => ore.Amount > 0)
            .ToList();
        var missed = ores
            .Where(ore => Resources.ResourceMap.Ores.ToList().IndexOf(ore.Ore) >= diggable)
            .Select(ore => Resources.ResourceMap.OreNames[ore.Ore])
            .ToList();

        // The owner and everyone helping near the thumper
        var players = Shard.Clients.Values
            .Where(player => player.CharacterEntity != null
                             && (player.CharacterEntity == _thumper.Owner || Vector3.Distance(player.CharacterEntity.Position, _thumper.Position) <= RewardRange))
            .ToList();

        var details = string.Join(", ", dug.Select(ore => $"{ore.Amount} {Resources.ResourceMap.OreNames[ore.Ore]}"));
        var total = (uint)dug.Sum(ore => (long)ore.Amount);
        var quality = (ushort)Math.Clamp((int)MathF.Round(richness * 500f), 1, 1000);
        var composition = dug
            .Select(ore => new ResourceCompositionData { ItemTypeId = ore.Ore, ResourceQuality = quality, Percent = total > 0 ? ore.Amount * 100f / total : 0f })
            .ToArray();
        foreach (var player in players)
        {
            SendCompleted(player, progress, destroyed: false, total, composition);

            if (crystite > 0)
            {
                player.Inventory.AddResource(CrystiteId, crystite);
            }

            foreach (var (ore, amount) in dug)
            {
                player.Inventory.AddResource(ore, amount);
            }

            Shard.Chat.SendToPlayer(
                $"Thumper ({progress * 100f:0} % du forage, richesse {richness * 100f:0} %) : {crystite} crystite{(dug.Count > 0 ? ", " + details : string.Empty)}."
                + (missed.Count > 0 ? $" Ce thumper ne peut pas extraire : {string.Join(", ", missed)}." : string.Empty),
                ChatChannel.Zone,
                player);
        }

        Shard.Logger.Information("Thumper {Id} paid {Crystite} crystite and {Ores} to {Count} players at {Progress:P0}", EntityId, crystite, details, players.Count, progress);
    }

    // The creatures standing at the thumper wear it down, returns true once it's destroyed
    private bool AttackThumper(ulong currentTime)
    {
        if (_lastDamageTick == 0)
        {
            _lastDamageTick = currentTime;
            return false;
        }

        var seconds = (currentTime - _lastDamageTick) / 1000f;
        if (seconds < 0.5f)
        {
            return false;
        }

        _lastDamageTick = currentTime;
        if (_thumper.MaxHealth == 0)
        {
            return false;
        }

        var attackers = _waveNpcs.Count(npc => npc.IsAlive && Shard.Entities.ContainsKey(npc.EntityId)
                                               && Vector3.Distance(npc.Position, _thumper.Position) <= AttackRange);
        if (attackers == 0)
        {
            return false;
        }

        var damage = (uint)Math.Max(1f, MathF.Round(_thumper.MaxHealth * DamageSharePerSecond * attackers * seconds));
        _thumper.TakeDamage(damage);
        if (!_thumper.IsDestroyed)
        {
            if (!_warnedHalfHealth && _thumper.CurrentHealth * 2 <= _thumper.MaxHealth)
            {
                _warnedHalfHealth = true;
                DialogLines.PlayAll(Shard, Participants, DialogLines.ThumperHalfHealth[0]);
                var participants = Participants;
                Shard.Post(() => DialogLines.PlayAll(Shard, participants, DialogLines.ThumperHalfHealth[1]), 4000);
            }

            return false;
        }

        DialogLines.PlayAll(Shard, Participants, DialogLines.Pick(DialogLines.ThumperDestroyed));

        // Destroyed: nothing dug, the creatures and the thumper go
        _rewarded = true;
        if (_thumper.DeathAbility != 0)
        {
            Shard.Abilities.HandleActivateAbility(Shard, _thumper, _thumper.DeathAbility);
        }

        foreach (var player in Participants.Where(player => player.CharacterEntity != null))
        {
            SendCompleted(player, _thumper.Progress, destroyed: true, 0, []);
            Shard.Chat.SendToPlayer("Le thumper a été détruit par les créatures : rien n'a été récolté.", ChatChannel.Zone, player);
        }

        Shard.Logger.Information("Thumper {Id} was destroyed by wave {Wave}", EntityId, _wave);
        OnSuccess();
        return true;
    }

    // The game's own end of thumping screen: how far it got, how much it dug and of what
    private void SendCompleted(INetworkPlayer player, float progress, bool destroyed, uint quantity, ResourceCompositionData[] composition)
    {
        var owner = _thumper.Owner;
        var message = new ResourceNodeCompletedEvent
        {
            ResourceNodeId = _thumper.AeroEntityId,
            ThumpingCharacterInfo = new ThumpingCharacterInfoStruct
            {
                OwnerId1 = owner?.AeroEntityId ?? default,
                OwnerId2 = owner?.AeroEntityId ?? default,
                Owner = owner?.StaticInfo.DisplayName ?? string.Empty,
                Unk = 0f,
            },
            Completion = progress,
            Destroyed = (byte)(destroyed ? 1 : 0),
            ScanId = 0,
            Unk9 = 0,
            Quantity = quantity,
            Composition = composition,
        };

        player.NetChannels[ChannelType.ReliableGss].SendMessage(message, player.CharacterEntity.EntityId);
    }
}
