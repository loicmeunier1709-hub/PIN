namespace GameServer.Systems.Admin.Commands;

/// <summary>
///     The Crash Down mission of the instance you are in: <c>crashdown</c> tells where it stands, <c>crashdown here</c>
///     moves the crash site to where you stand and starts over, <c>crashdown restart</c> starts over at the same place.
/// </summary>
[ServerCommand("Crash Down mission: crashdown | here | restart | parts | part | ship | tilt | rot | lift", "crashdown [here|restart|parts|part|ship <id>|tilt <deg>|rot <deg>|lift <m>]", "crashdown")]
public class CrashDownServerCommand : ServerCommand
{
    public override void Execute(string[] parameters, ServerCommandContext context)
    {
        var mission = context.Shard.EncounterMan.CrashDown;
        if (mission == null)
        {
            SourceFeedback("Pas de mission Crash Down ici : entre dans la mission par la sélection de zone.", context);
            return;
        }

        var action = parameters.Length > 0 ? parameters[0].ToLowerInvariant() : string.Empty;
        switch (action)
        {
            case "here":
            case "ici":
                SourceFeedback(mission.Restart(context.SourcePlayer?.CharacterEntity?.Position), context);
                break;
            case "parts":
            case "pieces":
                SourceFeedback(mission.DescribeParts(context.SourcePlayer?.CharacterEntity?.Position ?? System.Numerics.Vector3.Zero), context);
                break;
            case "part":
            case "piece":
                if (context.SourcePlayer?.CharacterEntity is { } me)
                {
                    SourceFeedback(mission.DropPart(me.Position), context);
                }

                break;
            case "ship":
            case "navette":
                if (parameters.Length > 1 && ushort.TryParse(parameters[1], out var ship))
                {
                    global::GameServer.Systems.Encounters.Encounters.CrashDown.ShipType = ship;
                }

                var shipType = global::GameServer.Systems.Encounters.Encounters.CrashDown.ShipType;
                SourceFeedback($"Navette du vol d'arrivée : véhicule {shipType} (prise en compte au prochain restart).", context);
                break;
            case "etape":
            case "step":
                SourceFeedback(mission.JumpTo(parameters.Length > 1 ? parameters[1].ToLowerInvariant() : string.Empty, context.SourcePlayer?.CharacterEntity?.Position ?? System.Numerics.Vector3.Zero), context);
                break;
            case "hardcore":
            case "hc":
                global::GameServer.Systems.Encounters.Encounters.CrashDown.Hardcore = parameters.Length > 1 ? parameters[1].ToLowerInvariant() is "on" or "1" or "oui" : !global::GameServer.Systems.Encounters.Encounters.CrashDown.Hardcore;
                SourceFeedback(global::GameServer.Systems.Encounters.Encounters.CrashDown.Hardcore ? "Crash Down HARDCORE : monstres niveau 40, plus nombreux, vagues plus rapides (pour les prochains monstres qui apparaissent)." : "Crash Down en mode normal.", context);
                break;
            case "vite":
                global::GameServer.Systems.Encounters.Encounters.CrashDown.Fast = !global::GameServer.Systems.Encounters.Encounters.CrashDown.Fast;
                SourceFeedback(global::GameServer.Systems.Encounters.Encounters.CrashDown.Fast ? "Mode test : défense de 30 s." : "Mode normal : défense de 4 min.", context);
                break;
            case "mur":
                if (context.SourcePlayer?.CharacterEntity is { } builder)
                {
                    var clear = parameters.Length > 1 && parameters[1].ToLowerInvariant() is "clear" or "effacer";
                    var n = global::GameServer.Systems.Encounters.Encounters.CrashDownLayout.AddOrClear(context.Shard, global::GameServer.Systems.Encounters.Encounters.CrashDown.ZoneId, "mur", builder.Position, builder.Orientation, clear);
                    SourceFeedback((clear ? "Murs invisibles effacés. " : $"Mur invisible n°{n} posé ici (10 m de large, 12 m de haut, face à toi). ") + mission.LiveReload(), context);
                }

                break;
            case "porte":
            case "explosifs":
            case "atterrissage":
            case "oilspill":
            case "rivers":
            case "boss":
            case "epave":
                if (parameters.Length > 2 && context.SourcePlayer?.CharacterEntity is { } mover
                    && float.TryParse(parameters[2].Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var amount))
                {
                    // crashdown porte lift 0.5 / crashdown oilspill rot 90 / crashdown explosifs avance 2
                    SourceFeedback(mission.AdjustObject(action, parameters[1].ToLowerInvariant(), amount, mover.AimDirection), context);
                }
                else if (context.SourcePlayer?.CharacterEntity is { } here)
                {
                    _ = global::GameServer.Systems.Encounters.Encounters.CrashDownLayout.SaveOne(context.Shard, global::GameServer.Systems.Encounters.Encounters.CrashDown.ZoneId, action, here.Position, here.Orientation);
                    SourceFeedback($"{action} enregistré à [{here.Position.X:0.0}, {here.Position.Y:0.0}, {here.Position.Z:0.0}]. {mission.LiveReload()}", context);
                }

                break;
            case "modele":
            case "model":
                if (parameters.Length > 1 && uint.TryParse(parameters[1], out var model))
                {
                    global::GameServer.Systems.Encounters.Encounters.CrashDown.DropshipType = model;
                }

                SourceFeedback(mission.ReplaceDropship(), context);
                break;
            case "tilt":
            case "rot":
            case "roll":
            case "lift":
                if (parameters.Length > 1 && float.TryParse(parameters[1].Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var value))
                {
                    SourceFeedback(mission.AdjustWreck(action, value), context);
                }
                else
                {
                    SourceFeedback("Exemple : \\crashdown rot 15 (tourne de 15°), tilt 10, roll -5, lift -0.5", context);
                }

                break;
            case "reload":
            case "restart":
                SourceFeedback(mission.Restart(null), context);
                break;
            default:
                SourceFeedback(mission.Describe(), context);
                break;
        }
    }
}
