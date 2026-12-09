using System.Linq;
using GameServer.Systems.Resources;

namespace GameServer.Systems.Admin.Commands;

[ServerCommand("Read what the ground holds where you stand, like the scan hammer", "scan", "scan", "geo")]
public class ScanServerCommand : ServerCommand
{
    public override void Execute(string[] parameters, ServerCommandContext context)
    {
        var character = context.SourcePlayer?.CharacterEntity;
        if (character == null)
        {
            SourceFeedback("No player character", context);
            return;
        }

        var (ores, richness, tier) = ResourceMap.At(context.Shard, character.Position);
        var parts = string.Join(", ", ores.Select(ore => $"{ResourceMap.OreNames[ore.Ore]} {ore.Share * 100f:0} %"));
        SourceFeedback($"Scan : {parts} - richesse {richness * 100f:0} % - minerais de rang {tier} max", context);
    }
}
