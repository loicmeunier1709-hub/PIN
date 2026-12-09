using GameServer.Data;

namespace GameServer.Systems.Admin.Commands;

/// <summary>
///     Grants a certificate to the player and saves it, for unlocks the server doesn't hand out yet. For example
///     <c>cert 5388</c> is "Molecular Printers Unlocked", which the printer's interaction checks before opening.
/// </summary>
[ServerCommand("Grant a certificate to yourself (5388 = Molecular Printers Unlocked)", "cert <certificate id>", "cert", "certificate")]
public class CertServerCommand : ServerCommand
{
    public override void Execute(string[] parameters, ServerCommandContext context)
    {
        if (context.SourcePlayer?.Unlocks is not { } unlocks)
        {
            SourceFeedback("Pas de personnage.", context);
            return;
        }

        if (parameters.Length < 1 || !uint.TryParse(parameters[0], out var certificate) || certificate == 0)
        {
            SourceFeedback("Utilisation : cert <id du certificat>, par exemple cert 5388", context);
            return;
        }

        if (unlocks.Has(UnlockTypes.Certificate, certificate))
        {
            SourceFeedback($"Tu as déjà le certificat {certificate}.", context);
            return;
        }

        unlocks.Grant(UnlockTypes.Certificate, certificate);
        unlocks.SendFullUnlocks();
        SourceFeedback($"Certificat {certificate} accordé et sauvegardé.", context);
    }
}
