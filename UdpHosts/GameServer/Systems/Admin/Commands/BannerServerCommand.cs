using AeroMessages.GSS.Generic;
using GameServer.Protocol;

namespace GameServer.Systems.Admin.Commands;

[ServerCommand(
    "Test an on-screen banner with an SDB text: mode 1 DisplayUiNotification (default), 2 the same with a money bomb banner, 3 ConductorGlobalAnnouncement",
    "banner <textId> [mode] [seconds]",
    "banner",
    "testbanner")]
public class BannerServerCommand : ServerCommand
{
    public override void Execute(string[] parameters, ServerCommandContext context)
    {
        var player = context.SourcePlayer;
        if (player == null || parameters.Length == 0)
        {
            SourceFeedback("Usage: banner <textId> [mode 1|2|3] [seconds]", context);
            return;
        }

        var textId = ParseUIntParameter(parameters[0]);
        var mode = parameters.Length > 1 ? ParseUIntParameter(parameters[1]) : 1;
        var seconds = parameters.Length > 2 ? ParseUIntParameter(parameters[2]) : 6;
        var channel = player.NetChannels[ChannelType.ReliableGss];
        bool sent;

        if (mode == 3)
        {
            var now = context.Shard.CurrentTime;
            sent = channel.SendMessage(
                new ConductorGlobalAnnouncement
                {
                    Activated = 1,
                    Data = new GlobalAnnouncementData
                    {
                        StartTime = now,
                        EndTime = now + (seconds * 1000),
                        ActionId = 0,
                        Unk4 = string.Empty,
                        Unk5 = string.Empty,
                        Unk8 = string.Empty,
                        HaveAnnouncement = 1,
                        Announcement = new GlobalAnnouncementDataType4 { ChatTextId = textId, BannerTextId = textId, BannerStyle = string.Empty },
                    },
                },
                context.Shard.InstanceId);
        }
        else
        {
            sent = channel.SendMessage(
                new DisplayUiNotification
                {
                    LocalizedTextId = textId,
                    Duration = seconds,
                    Arguments = [],
                    Banner = mode == 2 ? DisplayUiNotification.BannerType.MoneyBomb : DisplayUiNotification.BannerType.Normal,
                },
                context.Shard.InstanceId);
        }

        SourceFeedback($"Banner {textId} mode {mode} {(sent ? "sent" : "NOT sent, see the server log")}", context);
    }
}
