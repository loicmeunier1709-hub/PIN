using System;
using System.Collections.Generic;
using AeroMessages.GSS.Generic;
using GameServer.Protocol;

namespace GameServer.Systems.Dialog;

/// <summary>
///     Voiced lines of the SDB (dbdialogdata::DialogScript) the server plays on events. Only lines whose voice is in
///     the banks the Steam client installs are used: the others were streamed from dl.firefall.com and play muted.
///     StaticDB/CustomData/aero_voiced_dialogs.json lists Aero's voiced lines by topic.
/// </summary>
public static class DialogLines
{
    // A greeting at login: none for now, the only voiced one in the install is a 3D line that needs a speaker
    // entity next to the player (display mode 0) and plays muted without one
    public static readonly uint[] Greeting = [];

    // When a thumper lands, voiced in the install
    public static readonly uint[] ThumperLanded = [19382, 19383];

    // The battleframe's system at half health, then Oilspill (subtitles only: the install lacks these voices)
    public static readonly uint[] ThumperHalfHealth = [33042, 12337];

    // Oilspill when it's destroyed (subtitles only, same reason)
    public static readonly uint[] ThumperDestroyed = [11606, 12336];

    private static readonly Random Rng = new();

    public static uint Pick(uint[] lines) => lines.Length == 0 ? 0 : lines[Rng.Next(lines.Length)];

    public static void Play(IShard shard, INetworkPlayer player, uint dialogId)
    {
        if (player?.CharacterEntity == null || dialogId == 0)
        {
            return;
        }

        player.NetChannels[ChannelType.ReliableGss].SendMessage(
            new PlayDialogScriptMessage { DialogId = dialogId, Speakers = [] },
            shard.InstanceId);
    }

    public static void PlayAll(IShard shard, IEnumerable<INetworkPlayer> players, uint dialogId)
    {
        foreach (var player in players)
        {
            Play(shard, player, dialogId);
        }
    }
}
