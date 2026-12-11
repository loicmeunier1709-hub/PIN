#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using AeroMessages.GSS.Character;
using GameServer.Entities.Character;
using GameServer.Physics;
using GameServer.Systems.Ai.Behavior;
using GameServer.Systems.Ai.Brain;
using GameServer.Systems.Aptitude;
using GameServer.Systems.Combat;
using GameServer.Systems.SystemEvents;
using GameServer.Systems.WeaponSim;
using Serilog;

namespace GameServer.Systems.Ai;

/// <summary>
///     Outer behavior system: decides each NPC's high-level state (which behavior is active, aggro) and sets movement
///     goals. Runs before <see cref="NpcMovementSystem" /> (steering) and the WeaponSim (which reads the aim the
///     movement system leaves on the NPC).
///     - Aggro: a combat-capable NPC acquires the nearest live player it is hostile to within its perception/aggro
///       radius and enters the Offensive behavior (or Base if it has none), setting a combat standoff goal
///       (combatDist / minDist) on the component.
    ///     - Ranged fire: while in combat, within weapon range, and with line of sight, drives the WeaponSim fire state
    ///       machine with single-shot 1ms trigger presses spaced by the behavior/weapon cadence. Projectile abilities
    ///       (am1/am2 and weapon BurstAbility) queue pending projectiles that WeaponSim fires for NPCs.
///     - Idle: wanderer behaviors drive the Wander mode; idle/stand behaviors hold in place.
/// </summary>
public sealed class NpcBehaviorSystem
{
    // Aggro radius when a behavior declares no perceptionDist/aggroDistance (world units, horizontal).
    private const float _defaultAggroRadius = 30f;

    private const ulong _provokedDurationMs = 15000;

    private const float _provokedLeashDistance = 250f;

    // Burst/rest fallbacks when the behavior declares no triggerPullTime (burst length) / fireRestDuration (rest).
    private const uint _defaultBurstMs = 1000;
    private const float _defaultRestSeconds = 1f;
    private const float _defaultAbilityCooldownSeconds = 5f;

    // Fallback gap between discrete shots for bolt-action/semi weapons when the weapon profile declares no MsPerBurst.
    private const float _defaultShotIntervalSeconds = 0.5f;
    private const float _escortLeash = 2.5f;
    private const float _escortSearchRadius = 40f;

    // A weapon reads as ranged (worth firing via the projectile sim) at/above this reach; below it is melee (future).
    private const float _rangedWeaponMinRange = 10f;

    // Muzzle/chest heights (Z-up) for the line-of-sight ray, matching NpcMovementSystem's combat aim.
    private const float _losMuzzleHeight = 1.2f;
    private const float _losChestHeight = 1.0f;

    // triggerPullTime / fireRestDuration / am1Cooldown are stored in milliseconds in the SDB.
    private const float _msToSeconds = 0.001f;
    private const uint _chargedShotReleaseMs = 400;
    private const uint _scopeInLeadMs = 1330;

    // ---- IA v2 (brain: threat table, leash, spatial grid) ----
    private const float _minLeashRadius = 60f;
    private const float _leashAggroFactor = 3f;
    private const float _minForgetDistance = 80f;
    private const float _closeNoticeFraction = 0.6f;   // closer than this part of the aggro radius: noticed without LOS
    private const float _noticeThreat = 10f;
    private const float _damageThreat = 1f;             // threat per point of damage
    private const float _healThreat = 0.5f;             // threat per point healed on someone the NPC fights
    private const float _proximityThreatPerSecond = 2f;
    private const float _meleeSwitchFactor = 1.1f;
    private const float _rangedSwitchFactor = 1.3f;
    private const ulong _giveUpMs = 15000;             // no hit given or taken for this long: go home
    private const float _giveUpMinHomeDistance = 10f;
    private const float _homeArriveRadius = 3f;
    private const ulong _returnTimeoutMs = 30000;
    private const int _losBudgetPerTick = 48;
    private const float _packAlertRadius = 25f;       // allies this close join the fight
    private const float _firstShotDelay = 0.4f;
    private const float _shortAbilityRange = 8f;        // abilities reaching no farther than this are close-range attacks
    private const ulong _castLockMs = 900;
    private const int _thinkBuckets = 4;               // each NPC decides every 4th AI tick (200 ms), spread evenly
    private const ulong _losCacheMs = 250;
    private const ulong _chaseDelayMs = 400;           // hidden this long: go to where it was last seen
    private const ulong _chaseTimeoutMs = 10000;
    private const float _chaseArriveRadius = 2.5f;
    private const int _formationEveryTicks = 20;        // pack ring recomputed once a second
    private const float _meleeRingSpreadDeg = 60f;
    private const float _rangedRingSpreadDeg = 35f;              // no gunfire nor other ability while an ability plays       // reaction time before the first shot once the target is in range

    private readonly TargetGrid _grid = new();
    private readonly List<CharacterEntity> _candidates = [];
    private readonly List<ulong> _scratchIds = [];
    private readonly List<CharacterEntity> _packScratch = [];
    private readonly Dictionary<ulong, ulong> _castLock = [];   // npc -> shard time until which its ability plays out
    private int _losBudget;
    private int _tickIndex;
    private int _nextSlot;
    private readonly Dictionary<(ulong Target, bool Melee), List<CharacterEntity>> _packs = [];
    private readonly Stack<List<CharacterEntity>> _packPool = new();
    private readonly List<(float Angle, CharacterEntity Npc)> _ring = [];
    private readonly Dictionary<ulong, int> _aggroCounts = [];

    /// <summary>Perf counters of this shard for <c>ia stats</c>: last tick duration, rolling average and peak (ms), NPC counts.</summary>
    public double LastTickMs { get; private set; }

    public double AvgTickMs { get; private set; }

    public double PeakTickMs { get; set; }

    public int LastNpcCount { get; private set; }

    public int LastThinkCount { get; private set; }

    public int LastRaycasts { get; private set; }

    /// <summary>IA v2 on/off (admin command <c>ia v2 on|off</c>). Off = the previous nearest-target AI.</summary>
    public static bool IaV2 { get; set; } = true;

    private readonly IShard _shard;
    private readonly ILogger _logger;
    private readonly HostilityResolver _hostility;
    private readonly HashSet<ulong> _logged = [];

    // Per-NPC ranged fire state: countdown to the next single-shot trigger press. NPC attacks are modelled as 1ms
    // press/release bursts, matching the original monster attack shadowfields (WeaponBurstEnded = Fired + 1ms).
    private readonly Dictionary<ulong, float> _fireRest = [];
    private readonly Dictionary<ulong, BurstFireState> _burstFire = [];
    private readonly Dictionary<ulong, float[]> _abilityTimers = [];

    // Drives the am1/am2 "chance" roll (probability the NPC actually uses a ready ability this cycle).
    private readonly Random _rng = new();

    // The shard run-loop can spin faster than the physics timestep, so gate the per-tick logic to the physics rate (20 Hz)
    // and advance the combat timers at real time. Mirrors NpcMovementSystem.Tick.
    private double _accumulator;

    public NpcBehaviorSystem(IShard shard)
    {
        _shard = shard;
        _logger = Log.Logger.ForContext<NpcBehaviorSystem>();
        _hostility = shard.Hostility;
        shard.EventBus.Subscribe<EntityDamagedEvent>(OnEntityDamaged);
        shard.EventBus.Subscribe<EntityHealedEvent>(OnEntityHealed);
    }

    public void Tick(double deltaTimeMs, ulong currentTime, CancellationToken ct)
    {
        _accumulator += deltaTimeMs;
        if (_accumulator < PhysicsEngine.TimeStepMs)
        {
            return;
        }

        _accumulator = Math.Min(_accumulator - PhysicsEngine.TimeStepMs, PhysicsEngine.TimeStepMs);
        const float dt = PhysicsEngine.TimeStepSeconds;

        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var npcCount = 0;
        var thinkCount = 0;
        _tickIndex++;
        if (IaV2)
        {
            _grid.Rebuild(_shard.Entities.Values);
            _losBudget = _losBudgetPerTick;
        }

        foreach (var entity in _shard.Entities.Values)
        {
            if (entity is not CharacterEntity { IsNpc: true } npc || npc.NpcMovement is not { } comp)
            {
                continue;
            }

            // Cleanup dead npcs
            if (!npc.IsAlive)
            {
                if (comp.HasCombat)
                {
                    comp.ClearCombat();
                    npc.SetNpcTarget(null);
                }

                StopFiring(npc);
                _abilityTimers.Remove(npc.EntityId);
                _castLock.Remove(npc.EntityId);
                comp.Brain.Threat.Clear();
                comp.Brain.SetState(NpcBrainState.Dead, _shard.CurrentTimeLong);
                continue;
            }

            if (_logged.Add(npc.EntityId))
            {
                LogBehavior(npc.EntityId, comp.Behavior);
            }

            var config = comp.Behavior;
            CharacterEntity? aggro;
            if (IaV2)
            {
                npcCount++;
                var brain = comp.Brain;
                var now = _shard.CurrentTimeLong;
                var cached = comp.CombatTargetId != 0 && _shard.Entities.TryGetValue(comp.CombatTargetId, out var cachedEnt) && cachedEnt is CharacterEntity cachedChar
                             && IsValidTarget(npc, cachedChar) ? cachedChar : null;

                // Time slicing: full decision every _thinkBuckets ticks (or right away after a hit / alert / lost target)
                if (brain.ThinkSlot < 0)
                {
                    // Entity ids share their low bits, so slots are handed out in turn instead of derived from the id
                    brain.ThinkSlot = _nextSlot++ % _thinkBuckets;
                }

                var due = brain.NeedsThink || brain.LastThink == 0 || brain.ThinkSlot == _tickIndex % _thinkBuckets
                          || (comp.CombatTargetId != 0 && cached == null);
                if (due)
                {
                    var thinkDt = brain.LastThink == 0 ? dt : Math.Clamp((now - brain.LastThink) * _msToSeconds, dt, 1f);
                    brain.LastThink = now;
                    brain.NeedsThink = false;
                    thinkCount++;
                    aggro = Think(npc, comp, config, thinkDt);
                }
                else
                {
                    aggro = brain.State == NpcBrainState.Returning ? null : cached;
                }

                if (comp.Brain.State == NpcBrainState.Returning)
                {
                    // Going home: no fighting, no idle behavior until it arrives (Think drives the walk back)
                    if (comp.HasCombat)
                    {
                        comp.ClearCombat();
                        npc.SetNpcTarget(null);
                    }

                    StopFiring(npc);
                    config.ActiveMode = NpcBehaviorMode.Base;
                    continue;
                }
            }
            else
            {
                aggro = !comp.Passive && (comp.ForceAggressive || IsCombatCapable(config)) ? FindAggroTarget(npc, comp, ResolveAggroRadius(config) * comp.AggroRangeMultiplier) : null;
            }

            if (aggro != null)
            {
                config.ActiveMode = config.OffensiveResolved != null ? NpcBehaviorMode.Offensive : NpcBehaviorMode.Base;
                var combat = config.CurrentResolved;
                var combatDist = combat.Spacing.CombatDist ?? DefaultCombatDist(combat.Style);
                var minDist = combat.Spacing.MinDist ?? 0f;

                var engaging = !comp.HasCombat;
                var targetChanged = comp.CombatTargetId != aggro.EntityId;
                comp.SetCombat(aggro.EntityId, combatDist, minDist);

                // Publish the AI's current target on the CombatView (NPCTargetObjIdProp) so clients know who the monster
                // is attacking. Only write it when the target actually changes, to avoid dirtying the shadowfield each tick.
                if (targetChanged)
                {
                    npc.SetNpcTarget(aggro);
                }

                if (engaging)
                {
                    // Force an immediate repath to the target this tick (otherwise the NPC finishes its current wander/patrol
                    // leg first, since the periodic repath only re-reads the destination once per second).
                    comp.ResetRepathTimer(0f);
                }

                // One line-of-sight raycast per engaged NPC per tick: gates firing here, and drives strafe-vs-reposition in
                // the movement system (which runs after this one) through the component.
                var los = IaV2 ? CachedLineOfSight(npc, comp, aggro) : HasLineOfSight(npc, aggro);
                comp.SetCombatLos(los);

                if (IaV2)
                {
                    UpdateChasePoint(npc, comp, aggro, los);
                    var engaged = HorizontalDistance(npc.Position, aggro.Position) <= combatDist + 1.5f;
                    comp.Brain.SetState(engaged ? NpcBrainState.Engage : NpcBrainState.Chase, _shard.CurrentTimeLong);
                }

                RunCombatFire(npc, combat, aggro, combatDist, dt, los);
            }
            else
            {
                if (comp.HasCombat)
                {
                    comp.ClearCombat();
                    npc.SetNpcTarget(null);
                }

                StopFiring(npc);
                config.ActiveMode = NpcBehaviorMode.Base;
                if (IaV2)
                {
                    comp.Brain.SetState(comp.Brain.Threat.Count > 0 ? NpcBrainState.Alert : NpcBrainState.Idle, _shard.CurrentTimeLong);
                }

                ApplyIdleBehavior(npc, comp, config.BaseResolved);
            }
        }

        UpdateAggroCounts();

        if (IaV2 && _tickIndex % _formationEveryTicks == 0)
        {
            UpdateFormations();
        }

        if (IaV2)
        {
            var ms = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            LastTickMs = ms;
            AvgTickMs = AvgTickMs == 0 ? ms : (AvgTickMs * 0.95) + (ms * 0.05);
            PeakTickMs = Math.Max(PeakTickMs, ms);
            LastNpcCount = npcCount;
            LastThinkCount = thinkCount;
            LastRaycasts = _losBudgetPerTick - _losBudget;
        }
    }

    // Step 4 (mémoire de la cible): while the target is visible remember where it is; once it hides, go to where it
    // was last seen instead of homing on its real position through walls. Reached and still nothing: track it for real.
    private void UpdateChasePoint(CharacterEntity npc, NpcMovementComponent comp, CharacterEntity target, bool los)
    {
        var brain = comp.Brain;
        var now = _shard.CurrentTimeLong;
        if (los || brain.LastSeenTargetId != target.EntityId)
        {
            if (los)
            {
                brain.LastSeenTargetId = target.EntityId;
                brain.LastSeenPos = target.Position;
                brain.LastSeenTime = now;
                brain.ChaseDone = false;
            }

            comp.SetCombatChasePoint(null);
            return;
        }

        if (brain.ChaseDone || now - brain.LastSeenTime < _chaseDelayMs)
        {
            comp.SetCombatChasePoint(null);
            return;
        }

        if (HorizontalDistance(npc.Position, brain.LastSeenPos) <= _chaseArriveRadius || now - brain.LastSeenTime > _chaseTimeoutMs)
        {
            brain.ChaseDone = true;
            comp.SetCombatChasePoint(null);
            return;
        }

        comp.SetCombatChasePoint(brain.LastSeenPos);
    }

    // Step 4 (rôles de meute): NPCs fighting the same target share a ring around it. Melee ones close in on a tight
    // ring all around, ranged ones spread on an arc at their own standoff distance, each keeping its side (sorted by
    // angle, so nobody crosses the pack). Recomputed once a second.
    private void UpdateFormations()
    {
        foreach (var list in _packs.Values)
        {
            list.Clear();
            _packPool.Push(list);
        }

        _packs.Clear();
        foreach (var entity in _shard.Entities.Values)
        {
            if (entity is not CharacterEntity { IsNpc: true, IsAlive: true, NpcMovement: { HasCombat: true } comp } npc)
            {
                continue;
            }

            var style = comp.Behavior.CurrentResolved.Style;
            var melee = style is BehaviorStyle.Melee or BehaviorStyle.MeleeAdditive or BehaviorStyle.MeleeFullbody or BehaviorStyle.Charger or BehaviorStyle.Kamikaze;
            var key = (comp.CombatTargetId, melee);
            if (!_packs.TryGetValue(key, out var pack))
            {
                pack = _packPool.Count > 0 ? _packPool.Pop() : new List<CharacterEntity>(8);
                _packs[key] = pack;
            }

            pack.Add(npc);
        }

        foreach (var ((targetId, melee), pack) in _packs)
        {
            if (pack.Count < 2 || !_shard.Entities.TryGetValue(targetId, out var te) || te is not CharacterEntity target)
            {
                foreach (var npc in pack)
                {
                    npc.NpcMovement?.SetFormationDir(null);
                }

                continue;
            }

            // The pack's side of the target: its centroid direction
            var centroid = Vector3.Zero;
            foreach (var npc in pack)
            {
                centroid += npc.Position;
            }

            centroid /= pack.Count;
            var baseAngle = MathF.Atan2(centroid.Y - target.Position.Y, centroid.X - target.Position.X);
            if (float.IsNaN(baseAngle))
            {
                baseAngle = 0f;
            }

            _ring.Clear();
            foreach (var npc in pack)
            {
                var a = MathF.Atan2(npc.Position.Y - target.Position.Y, npc.Position.X - target.Position.X) - baseAngle;
                while (a > MathF.PI)
                {
                    a -= MathF.PI * 2f;
                }

                while (a < -MathF.PI)
                {
                    a += MathF.PI * 2f;
                }

                _ring.Add((a, npc));
            }

            _ring.Sort((x, y) => x.Angle.CompareTo(y.Angle));
            var n = _ring.Count;
            var spread = melee
                ? MathF.Min(_meleeRingSpreadDeg, 360f / n)
                : MathF.Min(_rangedRingSpreadDeg, 300f / (n - 1));
            spread *= MathF.PI / 180f;
            for (var i = 0; i < n; i++)
            {
                var angle = baseAngle + ((i - ((n - 1) * 0.5f)) * spread);
                _ring[i].Npc.NpcMovement?.SetFormationDir(new Vector3(MathF.Cos(angle), MathF.Sin(angle), 0f));
            }
        }
    }

    private bool CachedLineOfSight(CharacterEntity npc, NpcMovementComponent comp, CharacterEntity target)
    {
        var brain = comp.Brain;
        var now = _shard.CurrentTimeLong;
        if (brain.LosTargetId == target.EntityId && now < brain.LosUntil)
        {
            return brain.LosResult;
        }

        // Stagger the expiry a little per NPC so a pack doesn't raycast all on the same tick
        brain.LosResult = HasLineOfSight(npc, target);
        brain.LosTargetId = target.EntityId;
        brain.LosUntil = now + _losCacheMs + (ulong)((brain.ThinkSlot + 1) * 12);
        return brain.LosResult;
    }

    private static string Fmt(float? value) => value?.ToString("0.##") ?? "-";

    private static string DescribeAbilities(ResolvedBehavior behavior)
    {
        if (behavior.Abilities.Count == 0)
        {
            return "none";
        }

        var parts = new List<string>(behavior.Abilities.Count);
        foreach (var a in behavior.Abilities)
        {
            parts.Add($"am{a.Slot}(id={a.Id}, cd={Fmt(a.Cooldown)}, maxDist={Fmt(a.MaxDist)}, chance={Fmt(a.Chance)})");
        }

        return string.Join("; ", parts);
    }

    private static float HorizontalDistance(Vector3 a, Vector3 b)
    {
        var dx = a.X - b.X;
        var dy = a.Y - b.Y;
        return MathF.Sqrt((dx * dx) + (dy * dy));
    }

    private static float ResolveAggroRadius(NpcBehaviorConfig config)
    {
        var b = config.BaseResolved.Perception;
        var o = config.OffensiveResolved?.Perception;
        return b.AggroDistance ?? b.PerceptionDist ?? o?.AggroDistance ?? o?.PerceptionDist ?? _defaultAggroRadius;
    }

    private static float DefaultCombatDist(BehaviorStyle style)
    {
        return style switch
        {
            BehaviorStyle.Melee or BehaviorStyle.MeleeAdditive or BehaviorStyle.MeleeFullbody or BehaviorStyle.Charger or BehaviorStyle.Kamikaze => 2f,
            BehaviorStyle.Ranged => 20f,
            _ => 10f,
        };
    }

    /// <summary>Whether this NPC ever attacks (wildlife that only grazes, vendors and the like don't)</summary>
    public static bool CanFight(CharacterEntity npc) => npc.NpcMovement is { Passive: false } comp && (comp.ForceAggressive || IsCombatCapable(comp.Behavior));

    /// <summary>Whether this NPC has a way to hurt someone: a gun that reaches, or an attack ability in its behaviors</summary>
    public static bool HasAttack(CharacterEntity npc)
    {
        if (WeaponRange(npc) >= _rangedWeaponMinRange)
        {
            return true;
        }

        if (npc.NpcMovement?.Behavior is not { } config)
        {
            return false;
        }

        foreach (var behavior in new[] { config.BaseResolved, config.OffensiveResolved, config.DefensiveResolved })
        {
            if (behavior == null)
            {
                continue;
            }

            foreach (var ability in behavior.Abilities)
            {
                if (ability.Id != 0)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool IsCombatCapable(NpcBehaviorConfig config)
    {
        if (config.OffensiveResolved != null)
        {
            return true;
        }

        return config.BaseResolved.Style switch
        {
            BehaviorStyle.Ranged or BehaviorStyle.Melee or BehaviorStyle.MeleeAdditive or BehaviorStyle.MeleeFullbody or BehaviorStyle.Charger or BehaviorStyle.Kamikaze or BehaviorStyle.Wanderer => true,
            _ => false,
        };
    }

    private static float WeaponRange(CharacterEntity npc)
    {
        var details = npc.GetActiveWeaponDetails();
        if (details?.Weapon == null)
        {
            return 0f;
        }

        return MathF.Max(details.Weapon.Range, details.Weapon.TargetingRange);
    }

    private static uint BurstMs(ResolvedBehavior combat)
    {
        var ms = combat.Cadence.TriggerPullTime ?? _defaultBurstMs;
        return ms < 100f ? 100u : (uint)ms;
    }

    private static float RestSeconds(ResolvedBehavior combat)
    {
        return combat.Cadence.FireRestDuration is float frd ? frd * _msToSeconds : _defaultRestSeconds;
    }

    private static float AttackIntervalSeconds(ResolvedBehavior combat, CharacterEntity.ActiveWeaponDetails? details)
    {
        float behaviorBurst = BurstMs(combat) * _msToSeconds;
        float behaviorRest = RestSeconds(combat);
        float weaponShot = details?.WeaponProfile != null && details.WeaponProfile.MsPerBurst > 0
            ? details.WeaponProfile.MsPerBurst * _msToSeconds
            : _defaultShotIntervalSeconds;

        return Math.Max(Math.Max(behaviorBurst, behaviorRest), weaponShot);
    }

    private static float ShotSpacingSeconds(ResolvedBehavior combat, CharacterEntity.ActiveWeaponDetails? details)
    {
        var weaponMs = details?.WeaponProfile.MsPerBurst ?? 0u;
        var spacingMs = MathF.Max(combat.Cadence.ShotInterval ?? 0f, weaponMs);
        return spacingMs > 0f ? spacingMs * _msToSeconds : _defaultShotIntervalSeconds;
    }

    // Nearest live player the NPC is allowed to attack, within the aggro radius.
    private static bool IsHiddenFromNpcs(CharacterEntity character)
    {
        return character.GetCurrentStatModifierValue(Enums.AptitudeStat.SinVulnerability) <= 0f;
    }

    private static uint HoldMs(ResolvedBehavior combat, CharacterEntity.ActiveWeaponDetails details)
    {
        var profile = details.WeaponProfile;
        var charge = Math.Max(profile.MsChargeUpMin, profile.MsChargeUp);
        return WeaponSim.WeaponSim.IsContinuousFireMode(details.Weapon) ? charge + BurstMs(combat) : charge + _chargedShotReleaseMs;
    }

    private void UpdateAggroCounts()
    {
        var counts = _aggroCounts;
        counts.Clear();
        foreach (var entity in _shard.Entities.Values)
        {
            if (entity is CharacterEntity { IsNpc: true, IsAlive: true, NpcMovement: { HasCombat: true } comp })
            {
                counts[comp.CombatTargetId] = counts.GetValueOrDefault(comp.CombatTargetId) + 1;
            }
        }

        foreach (var entity in _shard.Entities.Values)
        {
            if (entity is CharacterEntity { IsPlayerControlled: true } player)
            {
                player.SetAggroCount(counts.GetValueOrDefault(player.EntityId));
            }
        }
    }

    // A NPC can fight if it has an offensive behavior, or its calm behavior is a combat/wander archetype. Civilians
    // (idle / interaction styles) never aggro.
    // The NPC's effective weapon reach (0 when it has no usable weapon). Used to gate ranged firing.
    // Single-shot NPC attacks use the behavior cadence as the gap between trigger presses. For monster ranged behaviors
    // this is normally triggerPullTime; the weapon's MsPerBurst is kept as a lower bound so the server never asks the
    // WeaponSim to press faster than the weapon can cycle.
    private void LogBehavior(ulong entityId, NpcBehaviorConfig config)
    {
        var b = config.BaseResolved;
        _logger.Debug(
            "[Behavior] npc={EntityId} base={Base}[{Style}] inst={BaseInst}/{OffInst}/{DefInst} combatDist={CombatDist} triggerPullTime={TriggerPullTime} fireRestDuration={FireRestDuration} abilities=[{Abilities}] perception={Perception} aggro={Aggro} wanderDist={WanderDist} | offensive={Offensive} defensive={Defensive}",
            entityId,
            b.Name,
            b.Style,
            config.BaseInstanceId,
            config.OffensiveInstanceId,
            config.DefensiveInstanceId,
            Fmt(b.Spacing.CombatDist),
            Fmt(b.Cadence.TriggerPullTime),
            Fmt(b.Cadence.FireRestDuration),
            DescribeAbilities(b),
            Fmt(b.Perception.PerceptionDist),
            Fmt(b.Perception.AggroDistance),
            Fmt(b.Wander.Distance),
            config.OffensiveResolved?.Name ?? "-",
            config.DefensiveResolved?.Name ?? "-");
    }

    private void OnEntityDamaged(EntityDamagedEvent evt)
    {
        if (IaV2)
        {
            var now = _shard.CurrentTimeLong;
            if (evt.Source is CharacterEntity { NpcMovement: { } attackerComp })
            {
                attackerComp.Brain.LastCombatActivity = now;
            }

            if (evt.Target is CharacterEntity { IsNpc: true, NpcMovement: { } victimComp } victim
                && evt.Source is CharacterEntity source && source != victim
                && victimComp.Brain.State != NpcBrainState.Returning)
            {
                var first = !victimComp.Brain.Threat.Contains(source.EntityId);
                victimComp.Brain.Threat.Add(source.EntityId, (first ? _noticeThreat : 0f) + (Math.Max(0, evt.DamageAmount) * _damageThreat));
                victimComp.Brain.LastCombatActivity = now;
                victimComp.Brain.NeedsThink = true;
                if (first && IsValidTarget(victim, source))
                {
                    AlertPack(victim, source, now);
                }
            }

            return;
        }

        if (evt.Target is CharacterEntity { IsNpc: true, NpcMovement: { } comp } && evt.Source is CharacterEntity { IsNpc: false } attacker)
        {
            comp.Provoke(attacker.EntityId, _shard.CurrentTimeLong + _provokedDurationMs);
        }
    }

    // IA v2: perception through the spatial grid, threat bookkeeping, leash, then pick the target with the most threat
    // (sticky: a new target needs 110 % (melee) / 130 % (ranged) of the current one's threat to take over).
    private CharacterEntity? Think(CharacterEntity npc, NpcMovementComponent comp, NpcBehaviorConfig config, float dt)
    {
        var brain = comp.Brain;
        var now = _shard.CurrentTimeLong;
        if (brain.State == NpcBrainState.Returning)
        {
            TickReturn(npc, comp, brain, now);
            return null;
        }

        if (brain.State == NpcBrainState.Dead)
        {
            brain.SetState(NpcBrainState.Idle, now);
        }

        if (comp.Passive || !(comp.ForceAggressive || IsCombatCapable(config)))
        {
            brain.Threat.Clear();
            return null;
        }

        var radius = ResolveAggroRadius(config) * comp.AggroRangeMultiplier;
        if (brain.LeashRadius <= 0f)
        {
            brain.LeashRadius = MathF.Max(_minLeashRadius, radius * _leashAggroFactor);
        }

        // Perception: only the characters in the grid cells around the NPC
        _grid.Query(npc.Position, radius, _candidates);
        foreach (var c in _candidates)
        {
            if (!IsValidTarget(npc, c) || MathF.Abs(c.Position.Z - npc.Position.Z) > radius)
            {
                continue;
            }

            if (brain.Threat.Contains(c.EntityId))
            {
                brain.Threat.Add(c.EntityId, _proximityThreatPerSecond * dt);
                continue;
            }

            // New contact: noticed when close, otherwise only if visible (raycasts are budgeted per tick)
            if (HorizontalDistance(npc.Position, c.Position) > radius * _closeNoticeFraction)
            {
                if (_losBudget <= 0)
                {
                    continue;
                }

                _losBudget--;
                if (!HasLineOfSight(npc, c))
                {
                    continue;
                }
            }

            if (brain.Threat.Count == 0)
            {
                brain.LastCombatActivity = now;
            }

            brain.Threat.Ensure(c.EntityId, _noticeThreat);
            AlertPack(npc, c, now);
        }

        brain.Threat.Decay(dt);

        // Forget targets that died, became friendly/untargetable, or got too far away
        var forget = brain.Home.HasValue ? brain.LeashRadius + radius : MathF.Max(_minForgetDistance, radius * 2.5f);
        _scratchIds.Clear();
        foreach (var id in brain.Threat.Entries.Keys)
        {
            if (!(_shard.Entities.TryGetValue(id, out var e) && e is CharacterEntity ch && IsValidTarget(npc, ch)
                  && HorizontalDistance(npc.Position, ch.Position) <= forget))
            {
                _scratchIds.Add(id);
            }
        }

        foreach (var id in _scratchIds)
        {
            brain.Threat.Remove(id);
        }

        // Leash: chased too far from home, or nothing hit for a while away from home -> go back
        if (brain.Home is { } home && brain.Threat.Count > 0)
        {
            var away = HorizontalDistance(npc.Position, home);
            if (away > brain.LeashRadius || (away > _giveUpMinHomeDistance && now - brain.LastCombatActivity > _giveUpMs))
            {
                BeginReturn(npc, comp, brain, home, now);
                return null;
            }
        }

        if (brain.Threat.Count == 0)
        {
            return null;
        }

        var best = brain.Threat.Top(out var bestThreat);
        var current = comp.CombatTargetId;
        if (current != 0 && current != best && brain.Threat.Contains(current))
        {
            var style = (config.OffensiveResolved ?? config.BaseResolved).Style;
            var melee = style is BehaviorStyle.Melee or BehaviorStyle.MeleeAdditive or BehaviorStyle.MeleeFullbody or BehaviorStyle.Charger;
            if (bestThreat < brain.Threat.Get(current) * (melee ? _meleeSwitchFactor : _rangedSwitchFactor))
            {
                best = current;
            }
        }

        return _shard.Entities.TryGetValue(best, out var target) && target is CharacterEntity t ? t : null;
    }

    // A NPC that spots (or gets hit by) an enemy warns its allies around it: the whole pack reacts at once
    private void AlertPack(CharacterEntity npc, CharacterEntity enemy, ulong now)
    {
        _grid.Query(npc.Position, _packAlertRadius, _packScratch);
        foreach (var ally in _packScratch)
        {
            if (ally == npc || !ally.IsNpc || ally.NpcMovement is not { } allyComp || allyComp.Passive
                || allyComp.Brain.State == NpcBrainState.Returning || allyComp.Brain.Threat.Contains(enemy.EntityId)
                || _hostility.CanDamage(npc, ally) || !(allyComp.ForceAggressive || IsCombatCapable(allyComp.Behavior)) || !IsValidTarget(ally, enemy))
            {
                continue;
            }

            if (allyComp.Brain.Threat.Count == 0)
            {
                allyComp.Brain.LastCombatActivity = now;
            }

            allyComp.Brain.Threat.Ensure(enemy.EntityId, _noticeThreat * 0.5f);
            allyComp.Brain.NeedsThink = true;
        }
    }

    private void BeginReturn(CharacterEntity npc, NpcMovementComponent comp, NpcBrain brain, Vector3 home, ulong now)
    {
        brain.Threat.Clear();
        brain.SetState(NpcBrainState.Returning, now);
        comp.Provoke(0, 0);
        comp.ClearCombat();
        comp.ClearWander();
        npc.SetNpcTarget(null);
        StopFiring(npc);
        comp.SetDestination(home);
        _logger.Debug("[IA] npc={EntityId} leash: retour au spawn", npc.EntityId);
    }

    private void TickReturn(CharacterEntity npc, NpcMovementComponent comp, NpcBrain brain, ulong now)
    {
        if (brain.Home is not { } home)
        {
            brain.SetState(NpcBrainState.Idle, now);
            return;
        }

        if (HorizontalDistance(npc.Position, home) <= _homeArriveRadius || now - brain.StateSince > _returnTimeoutMs)
        {
            _shard.AI.Stop(npc);
            npc.SetCurrentHealth(npc.MaxHealth.Value);   // evade: back to full health
            brain.Threat.Clear();
            brain.SetState(NpcBrainState.Idle, now);
            if (brain.HomeWanderRadius > 0f)
            {
                comp.SetWander(home, brain.HomeWanderRadius);
            }

            return;
        }

        if (!comp.IsMoving)
        {
            comp.SetDestination(home);
        }
    }

    private bool IsValidTarget(CharacterEntity npc, CharacterEntity c)
    {
        return c != npc && c.IsAlive && (!c.IsNpc || npc.FightsNpcs) && !c.NotTargetable && !IsHiddenFromNpcs(c)
               && _hostility.CanDamage(npc, c);
    }

    // Healing someone an NPC is fighting draws that NPC's attention to the healer
    private void OnEntityHealed(EntityHealedEvent evt)
    {
        if (!IaV2 || evt.Source is not CharacterEntity healer || evt.Target is not CharacterEntity healed || healer == healed || evt.HealAmount <= 0)
        {
            return;
        }

        foreach (var entity in _shard.Entities.Values)
        {
            if (entity is CharacterEntity { IsNpc: true, IsAlive: true, NpcMovement: { } comp } && comp.Brain.Threat.Contains(healed.EntityId))
            {
                comp.Brain.Threat.Add(healer.EntityId, evt.HealAmount * _healThreat);
            }
        }
    }

    private CharacterEntity? FindAggroTarget(CharacterEntity npc, NpcMovementComponent comp, float radius)
    {
        CharacterEntity? best = null;
        var bestDist = float.MaxValue;
        foreach (var entity in _shard.Entities.Values)
        {
            if (entity is not CharacterEntity { IsAlive: true } player || player == npc)
            {
                continue;
            }

            // NPCs only fight each other when one of them is an ally of the players (FightsNpcs)
            if (player.IsNpc && !npc.FightsNpcs)
            {
                continue;
            }

            if (!_hostility.CanDamage(npc, player))
            {
                continue;
            }

            if (player.NotTargetable || IsHiddenFromNpcs(player))
            {
                continue;
            }

            var d = HorizontalDistance(npc.Position, player.Position);
            if (d <= radius && d < bestDist)
            {
                bestDist = d;
                best = player;
            }
        }

        if (best == null && comp.ProvokedBy != 0 && _shard.CurrentTimeLong < comp.ProvokedUntil
            && _shard.Entities.TryGetValue(comp.ProvokedBy, out var provoker)
            && provoker is CharacterEntity { IsNpc: false, IsAlive: true, NotTargetable: false } attacker
            && !IsHiddenFromNpcs(attacker)
            && _hostility.CanDamage(npc, attacker)
            && HorizontalDistance(npc.Position, attacker.Position) <= _provokedLeashDistance)
        {
            best = attacker;
        }

        return best;
    }

    // Ranged fire control: drives the WeaponSim fire state machine while the target is in weapon range AND visible.
    // NPC attacks are 1ms trigger presses: FireBurst at T, FireEnd at T+1. By default they repeat every shot spacing
    // for triggerPullTime and then rest for fireRestDuration; singlePress behaviors press once per attack interval.
    private void RunCombatFire(CharacterEntity npc, ResolvedBehavior combat, CharacterEntity target, float combatDist, float dt, bool los)
    {
        var dist = HorizontalDistance(npc.Position, target.Position);
        var range = WeaponRange(npc);

        // The LOS raycast is done once per tick by the caller and passed in (also consumed by the movement system).
        var inRange = (range >= _rangedWeaponMinRange || (combat.Style == BehaviorStyle.Ranged && range > 0f)) && dist <= range && los
            && !npc.HasCombatFlag(CombatFlag.RestrictWeapon)
            && !(IaV2 && _castLock.TryGetValue(npc.EntityId, out var lockUntil) && lockUntil > _shard.CurrentTimeLong);
        var details = npc.GetActiveWeaponDetails();
        if (details?.Weapon is { } weapon && (weapon.MsChargeUp > 0 || (!combat.Cadence.SinglePress && WeaponSim.WeaponSim.IsHeldNpcFireMode(weapon))))
        {
            RunHeldTrigger(npc, combat, details, inRange, dt);
            RunAbilityTimers(npc, combat, target, combatDist, dist, dt, los);
            return;
        }

        if (!combat.Cadence.SinglePress)
        {
            RunBurstFire(npc, combat, details, inRange, dt);
            RunAbilityTimers(npc, combat, target, combatDist, dist, dt, los);
            return;
        }

        var interval = AttackIntervalSeconds(combat, details);

        var restLeft = _fireRest.TryGetValue(npc.EntityId, out var s) ? s : MathF.Min(interval, _firstShotDelay);
        if (!inRange)
        {
            _fireRest[npc.EntityId] = MathF.Min(interval, _firstShotDelay);
            RunAbilityTimers(npc, combat, target, combatDist, dist, dt, los);
            return;
        }

        restLeft -= dt;
        if (restLeft <= 0f)
        {
            var time = _shard.CurrentTime;
            EnqueueFire(npc, WeaponFireEventType.FireBurst, time);
            EnqueueFire(npc, WeaponFireEventType.FireEnd, time + 1);
            restLeft = interval;
        }

        _fireRest[npc.EntityId] = restLeft;

        RunAbilityTimers(npc, combat, target, combatDist, dist, dt, los);
    }

    private void RunHeldTrigger(CharacterEntity npc, ResolvedBehavior combat, CharacterEntity.ActiveWeaponDetails details, bool inRange, float dt)
    {
        var rest = RestSeconds(combat);
        if (!_burstFire.TryGetValue(npc.EntityId, out var state))
        {
            state = new BurstFireState { RestLeft = MathF.Min(rest, _firstShotDelay) };
            _burstFire[npc.EntityId] = state;
        }

        var now = _shard.CurrentTime;
        if (state.Firing)
        {
            state.Elapsed += dt;
            if (inRange && state.Elapsed < state.NextShot)
            {
                return;
            }

            EnqueueFire(npc, WeaponFireEventType.FireEnd, now);
            SetScoped(npc, state, false, now);
            state.Firing = false;
            state.RestLeft = rest;
            return;
        }

        if (!inRange)
        {
            SetScoped(npc, state, false, now);
            state.RestLeft = rest;
            return;
        }

        state.RestLeft -= dt;
        if (combat.ScopesIn && state.RestLeft * 1000f <= _scopeInLeadMs)
        {
            SetScoped(npc, state, true, now);
        }

        if (state.RestLeft > 0f || (state.Scoped && unchecked(now - state.ScopeTime) < _scopeInLeadMs))
        {
            return;
        }

        state.Firing = true;
        state.Elapsed = 0f;
        state.NextShot = HoldMs(combat, details) * _msToSeconds;
        npc.NpcShotIntervalMs = combat.Cadence.ShotInterval is float interval and > 0f ? (uint)interval : 0u;
        EnqueueFire(npc, WeaponFireEventType.FireBurst, now);
    }

    private void SetScoped(CharacterEntity npc, BurstFireState state, bool scoped, uint time)
    {
        if (state.Scoped == scoped)
        {
            return;
        }

        var slot = npc.WeaponIndex.Index;
        if (slot is not (1 or 2) || npc.GetAltSelectingScope(slot) is not { } scope)
        {
            return;
        }

        state.Scoped = scoped;
        state.ScopeTime = time;
        npc.SetFireMode((byte)(slot - 1), new FireModeData { Mode = (byte)(scoped ? 1 : 0), Time = time });
        if (scope.Statusfx == 0)
        {
            return;
        }

        if (scoped)
        {
            _shard.Abilities.DoApplyEffect(scope.Statusfx, npc, new Context(_shard, npc) { InitTime = time });
        }
        else
        {
            _shard.Abilities.DoRemoveEffect(npc, scope.Statusfx, time);
        }
    }

    private void RunBurstFire(CharacterEntity npc, ResolvedBehavior combat, CharacterEntity.ActiveWeaponDetails? details, bool inRange, float dt)
    {
        var rest = RestSeconds(combat);
        if (!_burstFire.TryGetValue(npc.EntityId, out var state))
        {
            state = new BurstFireState { RestLeft = MathF.Min(rest, _firstShotDelay) };
            _burstFire[npc.EntityId] = state;
        }

        if (!inRange)
        {
            state.Firing = false;
            state.RestLeft = MathF.Min(rest, _firstShotDelay);
            return;
        }

        if (!state.Firing)
        {
            state.RestLeft -= dt;
            if (state.RestLeft > 0f)
            {
                return;
            }

            state.Firing = true;
            state.Elapsed = 0f;
            state.NextShot = 0f;
        }

        if (state.Elapsed >= state.NextShot)
        {
            var time = _shard.CurrentTime;
            EnqueueFire(npc, WeaponFireEventType.FireBurst, time);
            EnqueueFire(npc, WeaponFireEventType.FireEnd, time + 1);

            state.NextShot += ShotSpacingSeconds(combat, details);
            if (state.NextShot > BurstMs(combat) * _msToSeconds)
            {
                state.Firing = false;
                state.RestLeft = rest;
                return;
            }
        }

        state.Elapsed += dt;
    }

    // Clears the NPC's fire countdown when it leaves combat.
    private void StopFiring(CharacterEntity npc)
    {
        _burstFire.TryGetValue(npc.EntityId, out var state);
        if (!npc.IsAlive)
        {
            _shard.WeaponSim.StopNpcFire(npc);
        }
        else if (state is { Firing: true })
        {
            EnqueueFire(npc, WeaponFireEventType.FireEnd, _shard.CurrentTime);
        }

        if (state != null)
        {
            SetScoped(npc, state, false, _shard.CurrentTime);
        }

        _burstFire.Remove(npc.EntityId);
        _fireRest.Remove(npc.EntityId);
    }

    // Drives the WeaponSim fire state machine with a timestamped input. The CombatView burst shadowfields are stamped by
    // WeaponSim at the authoritative shot/ability-fire time, not here, so delayed BurstAbility attacks animate at the
    // time the projectile is actually fired.
    private void EnqueueFire(CharacterEntity npc, WeaponFireEventType type, uint time)
    {
        _shard.WeaponSim.EnqueueFireEvent(npc, new WeaponFireEvent { Time = time, Type = type });
    }

    // True when nothing but the target itself blocks the muzzle->chest ray. Static terrain and other entities (deployables,
    // vehicles) occlude; other NPCs are ignored so a crowd never blinds the shooter. A hit on the target counts as clear.
    private bool HasLineOfSight(CharacterEntity npc, CharacterEntity target)
    {
        var from = new Vector3(npc.Position.X, npc.Position.Y, npc.Position.Z + _losMuzzleHeight);
        var to = new Vector3(target.Position.X, target.Position.Y, target.Position.Z + _losChestHeight);
        var hit = _shard.Physics.SegmentRayCast(from, to, npc.EntityId, ignoreNpcs: true, lineOfSight: true);
        return !hit.Hit || hit.HitEntityId == target.EntityId;
    }

    // Ability (am1/am2) cadence: when a slot's cooldown has elapsed, the target is within the ability's max distance,
    // the NPC can see the target, and the behavior's chance roll passes, activate the ability (see CastAbility). The
    // cooldown is spent whether or not the chance roll succeeds, so a failed roll just skips this cycle.
    private void RunAbilityTimers(CharacterEntity npc, ResolvedBehavior combat, CharacterEntity target, float combatDist, float dist, float dt, bool los)
    {
        if (combat.Abilities.Count == 0 || npc.HasCombatFlag(CombatFlag.RestrictAbilities))
        {
            return;
        }

        if (!_abilityTimers.TryGetValue(npc.EntityId, out var timers))
        {
            timers = new float[3];
            _abilityTimers[npc.EntityId] = timers;
        }

        foreach (var a in combat.Abilities)
        {
            if (a.Slot >= 1 && a.Slot <= 2)
            {
                timers[a.Slot] -= dt;
            }
        }

        if (!IaV2)
        {
            RunAbilityTimersLegacy(npc, combat, target, combatDist, dist, los, timers);
            return;
        }

        // IA v2: only one ability per decision, the one that fits the situation best, and not while another is playing
        if (_castLock.TryGetValue(npc.EntityId, out var locked) && locked > _shard.CurrentTimeLong)
        {
            return;
        }

        var range = WeaponRange(npc);
        var weaponUsable = range > 0f && dist <= range && los && !npc.HasCombatFlag(CombatFlag.RestrictWeapon);
        AbilityMove? best = null;
        var bestScore = 0f;
        foreach (var a in combat.Abilities)
        {
            if (a.Slot < 1 || a.Slot > 2 || a.Id == 0 || timers[a.Slot] > 0f)
            {
                continue;
            }

            var maxDist = a.MaxDist ?? combatDist;
            var minDist = a.MinDist ?? 0f;
            if (dist > maxDist || dist < minDist || !los)
            {
                continue;
            }

            // Score: close-range attacks win when the target is in their face, anything wins when the gun can't fire,
            // a bit of randomness so a pack doesn't use everything in sync
            var score = 1f;
            if (maxDist <= _shortAbilityRange)
            {
                score += 2f;
            }

            if (!weaponUsable)
            {
                score += 1.5f;
            }

            score += (1f - (dist / MathF.Max(maxDist, 1f))) * 0.5f;
            score += _rng.NextSingle() * 0.3f;
            if (score > bestScore)
            {
                bestScore = score;
                best = a;
            }
        }

        if (best == null)
        {
            return;
        }

        timers[best.Slot] = best.Cooldown is float c ? c * _msToSeconds : _defaultAbilityCooldownSeconds;
        var chance = best.Chance ?? 1f;
        if (chance < 1f && _rng.NextSingle() > Math.Clamp(chance, 0f, 1f))
        {
            return;
        }

        StopFiring(npc);
        _castLock[npc.EntityId] = _shard.CurrentTimeLong + _castLockMs;
        CastAbility(npc, target, (uint)best.Id, best.Slot);
    }

    private void RunAbilityTimersLegacy(CharacterEntity npc, ResolvedBehavior combat, CharacterEntity target, float combatDist, float dist, bool los, float[] timers)
    {
        foreach (var a in combat.Abilities)
        {
            if (a.Slot < 1 || a.Slot > 2)
            {
                continue;
            }

            var cooldown = a.Cooldown is float c ? c * _msToSeconds : _defaultAbilityCooldownSeconds;
            var maxDist = a.MaxDist ?? combatDist;
            if (timers[a.Slot] > 0f || dist > maxDist || !los)
            {
                continue;
            }

            timers[a.Slot] = cooldown;

            if (a.Id == 0)
            {
                _logger.Debug("[Behavior] npc={EntityId} ability am{Slot} ready but has no ability id", npc.EntityId, a.Slot);
                continue;
            }

            var chance = a.Chance ?? 1f;
            if (chance < 1f && _rng.NextSingle() > Math.Clamp(chance, 0f, 1f))
            {
                continue;
            }

            CastAbility(npc, target, (uint)a.Id, a.Slot);
        }
    }

    // Activates an NPC ability. Projectile abilities queue a PendingAbilityProjectile on the NPC (possibly after a
    // delayed UpdateWaitAndFireOnce chain); WeaponSim then fires it for NPCs, since they have no client
    // FireWeaponProjectile to consume it. Non-projectile abilities run entirely inside the chain.
    private void CastAbility(CharacterEntity npc, CharacterEntity target, uint abilityId, int slot)
    {
        var time = _shard.CurrentTime;
        _shard.Abilities.HandleActivateAbility(_shard, npc, abilityId, time, new AptitudeTargets(target));

        _logger.Debug(
            "[Behavior] npc={EntityId} cast am{Slot}Id={AbilityId} -> target={TargetId}",
            npc.EntityId,
            slot,
            abilityId,
            target.EntityId);
    }

    // Calm/idle behavior when not in combat: wanderers roam, idle/stand behaviors hold in place.
    private void ApplyIdleBehavior(CharacterEntity npc, NpcMovementComponent comp, ResolvedBehavior baseBehavior)
    {
        switch (baseBehavior.Style)
        {
            case BehaviorStyle.Wanderer:
                if (!comp.HasWander)
                {
                    var radius = baseBehavior.Wander.Distance ?? NpcMovementSystem.WanderDefaultRadius;
                    comp.SetWander(npc.Position, radius);
                }

                break;

            case BehaviorStyle.Follower:
                if (!HasLivingTarget(comp) && FindEscortTarget(npc) is { } leader)
                {
                    _shard.AI.Follow(npc, leader.EntityId, _escortLeash);
                }

                break;

            case BehaviorStyle.Idle:
                if (comp.IsMoving && !comp.Commanded && !comp.HasPatrol && !comp.HasWander)
                {
                    comp.Stop();
                }

                break;
        }
    }

    private bool HasLivingTarget(NpcMovementComponent comp)
    {
        return comp.HasTarget && _shard.Entities.TryGetValue(comp.TargetId, out var entity) && entity is CharacterEntity { IsAlive: true };
    }

    private CharacterEntity? FindEscortTarget(CharacterEntity npc)
    {
        CharacterEntity? best = null;
        var bestDistance = _escortSearchRadius * _escortSearchRadius;
        foreach (var entity in _shard.Entities.Values)
        {
            if (entity is not CharacterEntity { IsNpc: true, IsAlive: true, IsHidden: false } candidate
                || candidate.EntityId == npc.EntityId
                || candidate.HoverHeight > 0f
                || candidate.HostilityInfo.FactionId != npc.HostilityInfo.FactionId)
            {
                continue;
            }

            var distance = Vector3.DistanceSquared(candidate.Position, npc.Position);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = candidate;
            }
        }

        return best;
    }

    private sealed class BurstFireState
    {
        public bool Firing;
        public float Elapsed;
        public float NextShot;
        public float RestLeft;
        public bool Scoped;
        public uint ScopeTime;
    }
}