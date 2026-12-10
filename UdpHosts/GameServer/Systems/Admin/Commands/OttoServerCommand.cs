#nullable enable
using System.Linq;
using GameServer.Systems.Otto;

namespace GameServer.Systems.Admin.Commands;

/// <summary>Otto, the activity director: on/off, its state, or an event right now near you for testing</summary>
[ServerCommand("Otto, missions ARES et assistant : otto | otto on|off | otto embuscade|allie|defense|cristaux|donnees|cargaison|chasse | otto stop | otto trouve <garage|station|marchand|...> | otto prefs", "otto [on|off|embuscade|allie|defense|cristaux|stop|trouve <lieu>|prefs]", "otto")]
public class OttoServerCommand : ServerCommand
{
    public override void Execute(string[] parameters, ServerCommandContext context)
    {
        var otto = ((Shard)context.Shard).Otto;
        var action = parameters.Length > 0 ? parameters[0].ToLowerInvariant() : string.Empty;
        switch (action)
        {
            case "on" or "off":
                OttoDirector.Enabled = action == "on";
                SourceFeedback($"Otto {(OttoDirector.Enabled ? "activé" : "désactivé")}.", context);
                return;
            case "trouve" or "cherche" or "ou" or "où" or "find":
                if (context.SourcePlayer is not INetworkPlayer seeker || seeker.CharacterEntity == null)
                {
                    SourceFeedback("Il faut un personnage en jeu.", context);
                    return;
                }

                SourceFeedback(parameters.Length > 1 ? otto.Find(seeker, string.Join(' ', parameters.Skip(1))) : $"Que cherches-tu ? {OttoDirector.PlaceWords}", context);
                return;
            case "prefs" or "preferences" or "préférences":
                SourceFeedback(context.SourcePlayer?.CharacterEntity is { } who ? OttoDirector.PreferencesOf(who.EntityId) : "Il faut un personnage en jeu.", context);
                return;
            case "stop":
                otto.StopAll();
                SourceFeedback("Missions d'Otto arrêtées et retirées.", context);
                return;
            case "embuscade" or "allie" or "allié" or "secours" or "soutien" or "defense" or "défense" or "zone" or "cristaux" or "recuperation" or "récupération"
                or "donnees" or "données" or "tablette" or "datapad" or "cargaison" or "caisses" or "payload" or "chasse" or "chef" or "manhunt":
                if (context.SourcePlayer is not INetworkPlayer player || player.CharacterEntity == null)
                {
                    SourceFeedback("Il faut un personnage en jeu.", context);
                    return;
                }

                SourceFeedback(otto.Force(player, action), context);
                return;
            default:
                if (context.SourcePlayer is INetworkPlayer asker && asker.CharacterEntity != null)
                {
                    SourceFeedback(otto.StatusFor(asker), context);
                }

                SourceFeedback($"Otto {(OttoDirector.Enabled ? "activé" : "désactivé")} : {otto.Events.Count(e => e.State == OttoEventState.Posted)} mission(s) en attente, {otto.Events.Count(e => e.State == OttoEventState.Active)} en cours, {otto.Started} lancée(s), {otto.Cleared} réussie(s) depuis le démarrage. "
                               + string.Join(", ", otto.Events.Select(e => $"{e.Kind} {(e.State == OttoEventState.Posted ? "en attente" : $"en cours, {e.Players.Count} joueur(s), {e.Hostiles.Count} ennemis")}")), context);
                return;
        }
    }
}
