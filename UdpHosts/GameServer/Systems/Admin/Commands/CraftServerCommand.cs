using System;
using System.Linq;
using GameServer.Systems.Crafting;

namespace GameServer.Systems.Admin.Commands;

/// <summary>
///     The molecular printer from the chat until it gets its window back: <c>craft</c> shows the workbenches,
///     <c>craft refine</c> what can be refined, <c>craft refine &lt;resource&gt; [quantity]</c> starts a job and
///     <c>craft claim</c> collects what is done. Starting and collecting need a printer within reach.
/// </summary>
[ServerCommand("Molecular printer: craft | refine | build | info | research | salvage | claim", "craft", "craft", "printer", "imprimante")]
public class CraftServerCommand : ServerCommand
{
    public override void Execute(string[] parameters, ServerCommandContext context)
    {
        var player = context.SourcePlayer;
        if (player?.CharacterEntity == null || player.Inventory == null)
        {
            SourceFeedback("Pas de personnage.", context);
            return;
        }

        var action = parameters.Length > 0 ? parameters[0].ToLowerInvariant() : "status";
        switch (action)
        {
            case "status":
            case "etat":
                foreach (var line in CraftingService.Status(context.Shard, player))
                {
                    SourceFeedback(line, context);
                }

                SourceFeedback("Commandes : \\craft refine | build <mot ou #> | info <#> | research <mot ou #> | salvage | claim", context);
                break;

            case "refine":
            case "raffiner":
                if (parameters.Length < 2)
                {
                    ListRefining(context);
                    break;
                }

                var recipe = CraftingService.Refining.FirstOrDefault(r => r.Key.Equals(parameters[1], StringComparison.OrdinalIgnoreCase));
                if (recipe == null)
                {
                    SourceFeedback($"Ressource inconnue : {parameters[1]}. Tape \\craft refine pour la liste.", context);
                    break;
                }

                uint? wanted = null;
                if (parameters.Length > 2 && !parameters[2].Equals("all", StringComparison.OrdinalIgnoreCase) && !parameters[2].Equals("tout", StringComparison.OrdinalIgnoreCase))
                {
                    if (!uint.TryParse(parameters[2], out var amount) || amount == 0)
                    {
                        SourceFeedback("La quantité doit être un nombre de produits finis (ex : \\craft refine fer 10).", context);
                        break;
                    }

                    wanted = amount;
                }

                if (NeedPrinter(context))
                {
                    SourceFeedback(CraftingService.StartRefine(context.Shard, player, recipe, wanted), context);
                }

                break;

            case "ui":
                CraftingService.HandleUi(context.Shard, player, parameters.Skip(1).ToArray());
                break;

            case "build":
            case "fabriquer":
                if (parameters.Length < 2)
                {
                    SourceFeedback("Cherche un plan : \\craft build <mot> (ex : \\craft build fusil), puis \\craft build <#> [nombre]", context);
                    break;
                }

                if (TryId(parameters[1], out var planId))
                {
                    var count = 1u;
                    if (parameters.Length > 2 && (!uint.TryParse(parameters[2], out count) || count == 0 || count > 100))
                    {
                        SourceFeedback("Le nombre doit être entre 1 et 100.", context);
                        break;
                    }

                    if (NeedPrinter(context))
                    {
                        SourceFeedback(CraftingService.StartBuild(context.Shard, player, planId, count), context);
                    }
                }
                else
                {
                    Show(CraftingService.SearchPlans(context.Shard, player, string.Join(' ', parameters.Skip(1))), context);
                }

                break;

            case "info":
                if (parameters.Length < 2 || !TryId(parameters[1], out var infoId))
                {
                    SourceFeedback("Utilisation : \\craft info <#plan>", context);
                    break;
                }

                Show(CraftingService.PlanInfo(context.Shard, player, infoId), context);
                break;

            case "research":
            case "recherche":
                if (parameters.Length < 2)
                {
                    SourceFeedback("Cherche une recherche : \\craft research <mot>, puis \\craft research <#>", context);
                    break;
                }

                if (TryId(parameters[1], out var researchId))
                {
                    if (NeedPrinter(context))
                    {
                        SourceFeedback(CraftingService.StartResearch(context.Shard, player, researchId), context);
                    }
                }
                else
                {
                    Show(CraftingService.SearchResearch(context.Shard, player, string.Join(' ', parameters.Skip(1))), context);
                }

                break;

            case "salvage":
            case "recycler":
                if (parameters.Length < 2)
                {
                    Show(CraftingService.SalvageList(player), context);
                    break;
                }

                if (!uint.TryParse(parameters[1].TrimStart('#'), out var salvageItem))
                {
                    SourceFeedback("Utilisation : \\craft salvage <numéro de l'objet> [nombre]", context);
                    break;
                }

                var salvageCount = 1u;
                if (parameters.Length > 2 && (!uint.TryParse(parameters[2], out salvageCount) || salvageCount == 0))
                {
                    SourceFeedback("Nombre invalide.", context);
                    break;
                }

                SourceFeedback(CraftingService.Salvage(context.Shard, player, salvageItem, salvageCount), context);
                break;

            case "claim":
            case "recuperer":
                if (NeedPrinter(context))
                {
                    SourceFeedback(CraftingService.Claim(context.Shard, player), context);
                }

                break;

            default:
                SourceFeedback("Commandes : \\craft | refine | build <mot ou #> | info <#> | research <mot ou #> | salvage | claim", context);
                break;
        }
    }

    // True when a printer is within reach, otherwise tells the player
    private bool NeedPrinter(ServerCommandContext context)
    {
        if (CraftingService.NearestPrinter(context.Shard, context.SourcePlayer.CharacterEntity.Position) != null)
        {
            return true;
        }

        SourceFeedback($"Il faut être à moins de {CraftingService.PrinterRange:0} m d'une imprimante moléculaire.", context);
        return false;
    }

    private void Show(System.Collections.Generic.IEnumerable<string> lines, ServerCommandContext context)
    {
        foreach (var line in lines)
        {
            SourceFeedback(line, context);
        }
    }

    // A plan or research number, written as 123 or #123
    private static bool TryId(string text, out int id) => int.TryParse(text.TrimStart('#'), out id) && id > 0;

    private void ListRefining(ServerCommandContext context)
    {
        var inventory = context.SourcePlayer.Inventory;
        SourceFeedback("Raffinage (5 bruts = 1 raffiné, plus un peu de crystite et parfois un produit rare) :", context);
        foreach (var r in CraftingService.Refining)
        {
            var owned = inventory.GetResourceQuantity(r.Input);
            var rare = string.Join(" / ", r.Byproducts.Select(b => CraftingService.NameOf(b.Item)));
            SourceFeedback($"  {r.Key} : {CraftingService.NameOf(r.Input)} ({owned}) -> {CraftingService.NameOf(r.Output)} x{owned / r.InputPerOutput}, rare : {rare}", context);
        }

        SourceFeedback("Exemple : \\craft refine fer (tout) ou \\craft refine fer 10", context);
    }
}
