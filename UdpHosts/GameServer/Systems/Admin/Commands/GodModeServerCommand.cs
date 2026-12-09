namespace GameServer.Systems.Admin.Commands;

/// <summary>Toggles admin god mode on your character: no damage taken. <c>god</c> switches, <c>god on|off</c> sets it.</summary>
[ServerCommand("Mode dieu : plus aucun dégât (god | god on | god off)", "god [on|off]", "god", "godmode", "dieu")]
public class GodModeServerCommand : ServerCommand
{
    public override void Execute(string[] parameters, ServerCommandContext context)
    {
        if (context.SourcePlayer?.CharacterEntity is not { } me)
        {
            SourceFeedback("Il faut un personnage en jeu.", context);
            return;
        }

        me.GodMode = parameters.Length > 0
            ? parameters[0].ToLowerInvariant() is "on" or "1" or "oui"
            : !me.GodMode;
        if (me.GodMode && me.IsAlive)
        {
            me.SetCurrentHealth(me.MaxHealth.Value);
        }

        SourceFeedback(me.GodMode ? "Mode dieu ACTIVÉ : tu ne prends plus aucun dégât." : "Mode dieu désactivé.", context);
    }
}
