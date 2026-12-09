using System;
using AeroMessages.GSS.Character.Controller;
using GameServer.Entities.Character;
using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Other;

public class AuthorizeTerminalCommand : Command, ICommand
{
    private AuthorizeTerminalCommandDef Params;

    public AuthorizeTerminalCommand(AuthorizeTerminalCommandDef par)
: base(par)
    {
        Params = par;
    }

    // self is terminal, target is interacting player
    public override void Execute(Context context, ref CommandResult result)
    {
        var terminal = context.Self;
        if (context.Targets.Count == 0)
        {
            Logger.Warning("{Command} {CommandId} fails because there are no targets (There should be a target?)", nameof(AuthorizeTerminalCommand), Params.Id);
            result.SetFail();
            return;
        }

        var target = context.Targets.Peek();

        // Some terminals run it the other way round: the printer applies an effect to the player, whose chain then
        // targets the initiator, so Self is the player and the target is the terminal
        if (target is not CharacterEntity && context.Self is CharacterEntity { IsPlayerControlled: true } self)
        {
            terminal = target;
            target = self;
        }

        if (target is CharacterEntity character)
        {
            if (!character.IsPlayerControlled)
            {
                Logger.Information("{Command} {CommandId} skips because target is not a player (should this really be happening, why did we target an NPC with this?)", nameof(AuthorizeTerminalCommand), Params.Id);
                result.SetPass();
                return;
            }

            // The workbench (molecular printer) only shows a "coming soon" picture in the last client, this server opens
            // its own printer window instead
            if (Params.TerminalType == global::GameServer.Systems.Crafting.CraftingService.WorkbenchTerminalType)
            {
                global::GameServer.Systems.Crafting.CraftingService.OpenWindow(context.Shard, character.Player);
                result.SetPass();
                return;
            }

            Logger.Information("{Command} {CommandId} Authorized terminal {TerminalType}, {terminal}", nameof(AuthorizeTerminalCommand), Params.Id, Params.TerminalType, terminal);

            character.SetAuthorizedTerminal(new AuthorizedTerminalData
            {
                TerminalType = (byte)Params.TerminalType,
                TerminalId = (uint)Math.Max(0, Params.TerminalId),
                TerminalEntityId = terminal.AeroEntityId.Backing
            });

            result.SetPass();
            return;
        }

        Logger.Warning("{Command} {CommandId} fails because target is not a character (why is it running on something other than a character?)", nameof(AuthorizeTerminalCommand), Params.Id);
        result.SetFail();
        return;
    }

    public override void Reset(Context context)
    {
    }
}