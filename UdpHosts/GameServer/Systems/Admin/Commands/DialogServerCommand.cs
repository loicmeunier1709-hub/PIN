using AeroMessages.GSS.Generic;
using GameServer.Protocol;

namespace GameServer.Systems.Admin.Commands;

/// <summary>
///     Plays a voiced dialog script of the SDB (dbdialogdata::DialogScript) to yourself, to find the lines worth
///     hooking to events: <c>dialog 17648</c> is one of Aero's greetings.
/// </summary>
[ServerCommand("Play a dialog script (dbdialogdata::DialogScript id) to yourself, e.g. dialog 17648", "dialog <id>", "dialog", "vo")]
public class DialogServerCommand : ServerCommand
{
    public override void Execute(string[] parameters, ServerCommandContext context)
    {
        var player = context.SourcePlayer;
        if (player?.CharacterEntity == null || parameters.Length == 0)
        {
            SourceFeedback("Utilisation : dialog <id>, par exemple dialog 17648", context);
            return;
        }

        var id = ParseUIntParameter(parameters[0]);
        var sent = player.NetChannels[ChannelType.ReliableGss].SendMessage(
            new PlayDialogScriptMessage { DialogId = id, Speakers = [] },
            context.Shard.InstanceId);
        SourceFeedback(sent ? $"Dialogue {id} envoyé." : $"Dialogue {id} : envoi impossible.", context);
    }
}
