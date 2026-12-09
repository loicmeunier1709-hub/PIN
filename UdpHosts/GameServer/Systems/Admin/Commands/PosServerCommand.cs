using System.Globalization;

namespace GameServer.Systems.Admin.Commands;

[ServerCommand("Print your position and zone, ready to paste into a content file", "pos", "pos", "loc", "where", "position")]
public class PosServerCommand : ServerCommand
{
    public override void Execute(string[] parameters, ServerCommandContext context)
    {
        var character = context.SourcePlayer?.CharacterEntity;
        if (character == null)
        {
            SourceFeedback("No player character", context);
            return;
        }

        var p = character.Position;
        SourceFeedback(string.Create(CultureInfo.InvariantCulture, $"Zone {context.Shard.ZoneId} : [{p.X:0}, {p.Y:0}, {p.Z:0}]"), context);
    }
}
