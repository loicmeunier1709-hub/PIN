using System.Linq;
using AeroMessages.Common;
using AeroMessages.GSS.Character.Controller;
using AeroMessages.GSS.Generic;
using GameServer.Entities.Character;
using GameServer.Protocol;
using GameServer.Systems.Encounters.Encounters;

namespace GameServer.Systems.Admin.Commands;

[ServerCommand(
    "Test how the client shows missions: status, objective, map marker and arc frame",
    "mtest status <missionId> <status> | mtest obj <missionId> <index> <status> <percent> | mtest marker <markerType> [titleTextId] | mtest arc <nameTextId> [activityTextId] | mtest clear",
    "mtest",
    "missiontest")]
public class MissionTestServerCommand : ServerCommand
{
    public override void Execute(string[] parameters, ServerCommandContext context)
    {
        var player = context.SourcePlayer;
        var character = player?.CharacterEntity;
        if (character == null || parameters.Length == 0)
        {
            SourceFeedback("Usage: mtest status|obj|marker|arc|clear ...", context);
            return;
        }

        var shard = context.Shard;
        var channel = player.NetChannels[ChannelType.ReliableGss];
        uint P(int i, uint fallback = 0) => parameters.Length > i ? ParseUIntParameter(parameters[i]) : fallback;
        bool sent = true;

        switch (parameters[0].ToLowerInvariant())
        {
            case "status":
                sent = channel.SendMessage(new MissionStatusChanged { MissionId = P(1, 161), Status = (byte)P(2, 1) }, shard.InstanceId);
                break;

            case "obj":
                var percent = parameters.Length > 4 && float.TryParse(parameters[4], out var pct) ? pct : 0.6f;
                sent = channel.SendMessage(
                    new MissionObjectiveUpdated
                    {
                        MissionId = P(1, 161),
                        ObjectiveIdx = P(2, 0),
                        TextObjectiveTitle = "Éliminer la garnison des Élus",
                        TextObjectiveProgress = "3 / 5",
                        Status = (byte)P(3, 1),
                        ProgressPct = percent,
                    },
                    shard.InstanceId);
                break;

            case "marker":
                // Tied to the test arc when there is one, the client may only draw markers that belong to an encounter
                var arc = shard.Encounters.Values.OfType<TestArcEncounter>().FirstOrDefault(e => e.Participants.Contains(player));
                var marker = new PersonalMapMarkerData
                {
                    MarkerType = (ushort)P(1, 40),
                    TitleId = P(2, 0),
                    DescriptionId = 0,
                    EncounterId = arc?.AeroEntityId ?? new EntityId(),
                    EncounterMarkerId = arc?.AeroEntityId ?? new EntityId(),
                    HasDuration = 0,
                    Position = character.Position,
                };
                SetMarker(character, marker);
                SourceFeedback(arc != null ? "Marker tied to the test arc" : "Marker without an encounter, try mtest arc first", context);
                break;

            case "arc":
                RemoveTestArcs(shard, player);
                var guid = shard.GetNextGuid((byte)Controller.Encounter);
                shard.EncounterMan.Add(guid, new TestArcEncounter(shard, guid, player, P(1, 452040), P(2, 0)));
                break;

            case "clear":
                SetMarker(character, null);
                RemoveTestArcs(shard, player);
                break;

            default:
                SourceFeedback("Usage: mtest status|obj|marker|arc|clear ...", context);
                return;
        }

        SourceFeedback($"mtest {string.Join(' ', parameters)}: {(sent ? "sent" : "NOT sent, see the server log")}", context);
    }

    private static void SetMarker(CharacterEntity character, PersonalMapMarkerData? data)
    {
        var controller = character.Character_MissionAndMarkerController;
        controller?.GetType().GetProperty("PersonalMapMarkers_0Prop")?.SetValue(controller, data);
    }

    private static void RemoveTestArcs(IShard shard, INetworkPlayer player)
    {
        foreach (var arc in shard.Encounters.Values.OfType<TestArcEncounter>().Where(e => e.Participants.Contains(player)).ToList())
        {
            shard.EncounterMan.Remove(arc);
        }
    }
}
