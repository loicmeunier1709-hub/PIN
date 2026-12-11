#nullable enable
using System.Linq;
using GameServer.Systems.Terrain;

namespace GameServer.Systems.Admin.Commands;

/// <summary>What the ground is where the player stands, after the terrain map made from the world map</summary>
[ServerCommand("Terrain sous tes pieds (eau, herbe, forêt, sable, roche) d'après la carte du monde", "terrain", "terrain")]
public class TerrainServerCommand : ServerCommand
{
    public override void Execute(string[] parameters, ServerCommandContext context)
    {
        var me = context.SourcePlayer?.CharacterEntity;
        if (me == null)
        {
            SourceFeedback("Il faut un personnage en jeu.", context);
            return;
        }

        if (((Shard)context.Shard).Terrain is not { } terrain)
        {
            SourceFeedback("Pas de carte de terrain pour cette zone.", context);
            return;
        }

        string[] names = ["eau", "herbe", "forêt", "sable", "roche/ville"];
        var here = terrain.At(me.Position);
        var mix = terrain.Mix(me.Position, 40f);
        var around = string.Join(", ", mix.Select((share, i) => (share, i)).Where(t => t.share >= 0.05f).OrderByDescending(t => t.share).Select(t => $"{names[t.i]} {t.share:P0}"));
        SourceFeedback($"Ici : {(here == TerrainKind.None ? "hors carte" : names[(int)here])}. Autour (40 m) : {around}.", context);
    }
}
