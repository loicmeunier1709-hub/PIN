using System.Linq;
using GameServer.Systems.Encounters.Encounters;

namespace GameServer.Systems.Admin.Commands;

[ServerCommand("List the watchtowers that can be captured, or capture or lose one right away", "tower | tower capture <id> | tower lose <id> | tower bomb <id> | tower attack <id>", "tower", "towers", "watchtower")]
public class TowerServerCommand : ServerCommand
{
    public override void Execute(string[] parameters, ServerCommandContext context)
    {
        var towers = context.Shard.Encounters.Values.OfType<WatchtowerCapture>().ToList();
        if (towers.Count == 0)
        {
            SourceFeedback($"Zone {context.Shard.ZoneId} has no watchtower captures", context);
            return;
        }

        var now = context.Shard.CurrentTimeLong;
        if (parameters.Length == 0)
        {
            foreach (var tower in towers)
            {
                SourceFeedback(tower.Describe(now), context);
            }

            return;
        }

        if (parameters.Length < 2)
        {
            SourceFeedback("Usage: tower | tower capture <id> | tower lose <id> | tower bomb <id> | tower attack <id>", context);
            return;
        }

        var target = towers.FirstOrDefault(tower => tower.Describe(now).StartsWith(parameters[1] + ":"));
        if (target == null)
        {
            SourceFeedback($"No watchtower capture with id {parameters[1]}", context);
            return;
        }

        switch (parameters[0].ToLowerInvariant())
        {
            case "capture":
                target.ForceCapture(now);
                break;
            case "lose":
                target.ForceRetake();
                break;
            case "attack":
                if (!target.ForceAttack(now))
                {
                    SourceFeedback("No attack: the tower has to be held by the players, have an attack in its content and none running", context);
                    return;
                }

                break;
            case "bomb":
                if (!target.ForceBomb(now))
                {
                    SourceFeedback("No bomb: the tower has to be held by the hostiles, have a bomb in its content and none running", context);
                    return;
                }

                break;
            default:
                SourceFeedback("Usage: tower | tower capture <id> | tower lose <id> | tower bomb <id> | tower attack <id>", context);
                return;
        }

        SourceFeedback(target.Describe(now), context);
    }
}
