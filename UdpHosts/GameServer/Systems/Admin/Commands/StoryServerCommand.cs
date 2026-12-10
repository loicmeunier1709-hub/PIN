#nullable enable
namespace GameServer.Systems.Admin.Commands;

/// <summary>The story steps of Copacabana: start "SIN Uplink: Copacabana" again (then the first vehicle at Cross)</summary>
[ServerCommand("Missions d'histoire : histoire tour (relance la liaison SIN de Copacabana puis le premier véhicule)", "histoire tour", "histoire", "story")]
public class StoryServerCommand : ServerCommand
{
    public override void Execute(string[] parameters, ServerCommandContext context)
    {
        if (context.SourcePlayer is not INetworkPlayer player || player.CharacterEntity == null)
        {
            SourceFeedback("Il faut un personnage en jeu.", context);
            return;
        }

        if (((Shard)context.Shard).Story is not { } story)
        {
            SourceFeedback("La mission de la tour SIN se fait à New Eden (\\zone 448).", context);
            return;
        }

        SourceFeedback(story.Restart(player), context);
    }
}
