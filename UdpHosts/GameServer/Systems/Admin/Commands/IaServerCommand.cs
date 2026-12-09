#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using GameServer.Entities.Character;
using GameServer.StaticDB;
using GameServer.Systems.Ai;

namespace GameServer.Systems.Admin.Commands;

/// <summary>
///     IA v2 debug: <c>ia</c> shows the state, target, home and threat table of the NPC closest to you,
///     <c>ia v2 on|off</c> switches between the new AI and the previous one.
/// </summary>
[ServerCommand("IA des PNJ : ia | ia v2 on|off | ia stats | ia charge <n> [monstre] [niveau] | ia charge clear", "ia [v2 on|off|stats|charge <n>|charge clear]", "ia")]
public class IaServerCommand : ServerCommand
{
    // NPCs spawned by "ia charge", so "ia charge clear" removes exactly those
    private static readonly List<CharacterEntity> _loadTest = [];

    public override void Execute(string[] parameters, ServerCommandContext context)
    {
        var action = parameters.Length > 0 ? parameters[0].ToLowerInvariant() : string.Empty;
        if (action == "stats")
        {
            var ai = context.Shard.AI;
            var b = ai.Behavior;
            SourceFeedback($"IA v2 {(NpcBehaviorSystem.IaV2 ? "on" : "off")} — {b.LastNpcCount} PNJ, {b.LastThinkCount} décisions et {b.LastRaycasts} tests de vue au dernier tick", context);
            SourceFeedback($"Décisions : {b.AvgTickMs:0.000} ms en moyenne (pic {b.PeakTickMs:0.00} ms) — Déplacements : {ai.MovementAvgMs:0.000} ms (pic {ai.MovementPeakMs:0.00} ms). Budget d'un tick : 50 ms", context);
            b.PeakTickMs = 0;
            ai.MovementPeakMs = 0;
            return;
        }

        if (action == "charge")
        {
            LoadTest(parameters, context);
            return;
        }

        if (parameters.Length >= 1 && parameters[0].ToLowerInvariant() == "v2")
        {
            if (parameters.Length >= 2)
            {
                NpcBehaviorSystem.IaV2 = parameters[1].ToLowerInvariant() is "on" or "1" or "oui";
            }

            SourceFeedback($"IA v2 : {(NpcBehaviorSystem.IaV2 ? "ACTIVÉE" : "désactivée (ancienne IA)")}", context);
            return;
        }

        if (context.SourcePlayer?.CharacterEntity is not { } me)
        {
            SourceFeedback("Il faut un personnage en jeu.", context);
            return;
        }

        var npc = context.Shard.Entities.Values
            .OfType<CharacterEntity>()
            .Where(c => c.IsNpc && c.IsAlive && c.NpcMovement != null)
            .OrderBy(c => Vector3.Distance(c.Position, me.Position))
            .FirstOrDefault();
        if (npc?.NpcMovement is not { } comp)
        {
            SourceFeedback("Aucun PNJ vivant ici.", context);
            return;
        }

        var brain = comp.Brain;
        var dist = Vector3.Distance(npc.Position, me.Position);
        var home = brain.Home is { } h ? $"{Vector3.Distance(npc.Position, h):0} m (leash {brain.LeashRadius:0} m)" : "aucun (pas de leash)";
        SourceFeedback($"PNJ {npc.EntityId} à {dist:0} m — état {brain.State}, vie {npc.CurrentHealth}/{npc.MaxHealth.Value}, maison {home}, cible {comp.CombatTargetId}", context);
        if (brain.Threat.Count == 0)
        {
            SourceFeedback("Menace : personne", context);
            return;
        }

        foreach (var (id, threat) in brain.Threat.Entries.OrderByDescending(e => e.Value).Take(5))
        {
            var who = context.Shard.Entities.TryGetValue(id, out var ent) && ent is CharacterEntity c && !c.IsNpc ? "joueur" : "PNJ";
            SourceFeedback($"  Menace {who} {id} : {threat:0}{(id == me.EntityId ? " (toi)" : string.Empty)}", context);
        }
    }

    private void LoadTest(string[] parameters, ServerCommandContext context)
    {
        if (parameters.Length >= 2 && parameters[1].ToLowerInvariant() is "clear" or "stop" or "fin")
        {
            var removed = 0;
            foreach (var npc in _loadTest)
            {
                if (context.Shard.Entities.ContainsKey(npc.EntityId))
                {
                    context.Shard.EntityMan.Remove(npc);
                    removed++;
                }
            }

            _loadTest.Clear();
            SourceFeedback($"Test de charge : {removed} PNJ retirés.", context);
            return;
        }

        if (context.SourcePlayer?.CharacterEntity is not { } me)
        {
            SourceFeedback("Il faut un personnage en jeu.", context);
            return;
        }

        var count = parameters.Length >= 2 && int.TryParse(parameters[1], out var n) ? System.Math.Clamp(n, 1, 200) : 50;
        var type = parameters.Length >= 3 && uint.TryParse(parameters[2], out var t) ? t : 2342u;   // Aranha
        var level = parameters.Length >= 4 && byte.TryParse(parameters[3], out var l) ? l : (byte)10;
        if (SDBInterface.GetMonster(type) == null)
        {
            SourceFeedback($"Monstre {type} inconnu.", context);
            return;
        }

        var rng = new System.Random();
        var spawned = 0;
        for (var i = 0; i < count; i++)
        {
            // Spread them on a ring 25..60 m around you, dropped onto the ground
            var angle = rng.NextSingle() * System.MathF.PI * 2f;
            var dist = 25f + (rng.NextSingle() * 35f);
            var probe = me.Position + new Vector3(System.MathF.Cos(angle) * dist, System.MathF.Sin(angle) * dist, 30f);
            if (!context.Shard.Physics.TryFindSurfaceSpawn(probe, -Vector3.UnitZ, 80f, 0.5f, 0.5f, 0, out var ground))
            {
                continue;
            }

            var npc = context.Shard.EntityMan.SpawnCharacter(type, ground, level: level);
            context.Shard.AI.Wander(npc, ground, 8f);
            context.Shard.AI.SetHome(npc, ground);
            _loadTest.Add(npc);
            spawned++;
        }

        SourceFeedback($"Test de charge : {spawned} PNJ ({type}, niv {level}) autour de toi. Tape \\ia stats pour les mesures, \\ia charge clear pour les retirer.", context);
    }
}
