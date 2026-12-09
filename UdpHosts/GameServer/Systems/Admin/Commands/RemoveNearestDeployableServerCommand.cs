using System.Linq;
using System.Numerics;
using GameServer.Entities.Deployable;

namespace GameServer.Systems.Admin.Commands;

/// <summary>Removes the deployable closest to you (within 30 m), optionally only of one type: rmdeployable [typeId]</summary>
[ServerCommand("Remove the deployable closest to you", "rmdeployable [typeId]", "rmdeployable", "rmdep")]
public class RemoveNearestDeployableServerCommand : ServerCommand
{
    public override void Execute(string[] parameters, ServerCommandContext context)
    {
        if (context.SourcePlayer?.CharacterEntity is not { } me)
        {
            SourceFeedback("Il faut un personnage en jeu.", context);
            return;
        }

        uint type = parameters.Length > 0 ? ParseUIntParameter(parameters[0]) : 0;
        var nearest = context.Shard.Entities.Values
            .OfType<DeployableEntity>()
            .Where(d => type == 0 || d.Type == type)
            .Select(d => (d, dist: Vector3.Distance(d.Position, me.Position)))
            .Where(x => x.dist <= 30f)
            .OrderBy(x => x.dist)
            .Select(x => x.d)
            .FirstOrDefault();
        if (nearest == null)
        {
            SourceFeedback("Aucun objet posé à moins de 30 m.", context);
            return;
        }

        context.Shard.EntityMan.Remove(nearest);
        SourceFeedback($"Objet {nearest.Type} retiré.", context);
    }
}
