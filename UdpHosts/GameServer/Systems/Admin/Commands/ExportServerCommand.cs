using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using GameServer.Entities.Character;
using GameServer.Entities.Deployable;

namespace GameServer.Systems.Admin.Commands;

/// <summary>
///     Writes what stands around the player to a file next to the content folder, so placements made in the game with
///     the spawn commands can be turned into content: <c>export</c> writes the deployables and NPCs, <c>mark</c> one
///     labeled spot.
/// </summary>
[ServerCommand(
    "Save what's around you to exports/: deployables and NPCs within the radius (default 150 m), or one labeled spot with mark",
    "export [radius] | mark <label>",
    "export",
    "mark")]
public class ExportServerCommand : ServerCommand
{
    public override void Execute(string[] parameters, ServerCommandContext context)
    {
        var character = context.SourcePlayer?.CharacterEntity;
        if (character == null)
        {
            SourceFeedback("No player character", context);
            return;
        }

        var shard = context.Shard;
        var folder = ExportFolder(shard);
        Directory.CreateDirectory(folder);
        var me = character.Position;

        // "mark <label>" appends one line per spot
        if (parameters.Length > 0 && !float.TryParse(parameters[0], NumberStyles.Float, CultureInfo.InvariantCulture, out _))
        {
            var label = string.Join(' ', parameters);
            var line = string.Create(CultureInfo.InvariantCulture, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}\tzone {shard.ZoneId}\t{label}\t[{me.X:0.##}, {me.Y:0.##}, {me.Z:0.##}]{Environment.NewLine}");
            File.AppendAllText(Path.Combine(folder, "marks.txt"), line, Encoding.UTF8);
            SourceFeedback($"Marked {label} at [{me.X:0}, {me.Y:0}, {me.Z:0}] in exports/marks.txt", context);
            return;
        }

        var radius = parameters.Length > 0 && float.TryParse(parameters[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var r) ? r : 150f;
        var text = new StringBuilder();
        text.AppendLine(string.Create(CultureInfo.InvariantCulture, $"# zone {shard.ZoneId}, around [{me.X:0.##}, {me.Y:0.##}, {me.Z:0.##}], {radius} m, {DateTime.Now:yyyy-MM-dd HH:mm:ss}"));
        text.AppendLine("# kind\ttype\tposition\torientation\tcontent id");

        var count = 0;
        foreach (var entity in shard.Entities.Values.Where(e => Vector3.Distance(e.Position, me) <= radius).OrderBy(e => Vector3.Distance(e.Position, me)))
        {
            switch (entity)
            {
                case DeployableEntity deployable when !deployable.IsDead:
                    text.AppendLine(Line("deployable", deployable.Type, deployable.Position, deployable.Orientation, shard.EntityMan.ContentIdOf(deployable)));
                    count++;
                    break;
                case CharacterEntity { IsNpc: true, IsAlive: true } npc:
                    text.AppendLine(Line("npc", npc.StaticInfo.CharacterTypeId, npc.Position, npc.Orientation, null));
                    count++;
                    break;
            }
        }

        var file = Path.Combine(folder, $"export-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
        File.WriteAllText(file, text.ToString(), Encoding.UTF8);
        SourceFeedback($"Exported {count} deployables and NPCs within {radius:0} m to exports/{Path.GetFileName(file)}", context);
    }

    private static string Line(string kind, uint type, Vector3 p, Quaternion o, string contentId) => string.Create(
        CultureInfo.InvariantCulture,
        $"{kind}\t{type}\t[{p.X:0.##}, {p.Y:0.##}, {p.Z:0.##}]\t[{o.X:0.####}, {o.Y:0.####}, {o.Z:0.####}, {o.W:0.####}]\t{contentId ?? "-"}");

    // exports/ next to the content folder, outside it so the content loader never sees these files
    private static string ExportFolder(IShard shard)
    {
        var content = Path.GetFullPath(shard.Settings.ContentPath);
        var parent = Directory.GetParent(content.TrimEnd(Path.DirectorySeparatorChar))?.FullName ?? content;
        return Path.Combine(parent, "exports");
    }
}
