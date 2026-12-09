namespace GameServer.StaticDB.Records.customdata;
public record class ImpactRemoveEffectCommandDef : ICommandDef
{
    public uint Id { get; set; }
    public uint? EffectId { get; set; }
    public bool? RemoveFromSelf { get; set; }

    // Several effects at once (an ability clearing every other mode before applying its own). An empty list means the
    // command is known to have nothing to remove here, without the warning.
    public uint[] EffectIds { get; set; }
}