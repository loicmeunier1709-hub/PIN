using System.Collections.Generic;

namespace GameServer.StaticDB.Records.customdata;

public record TinyObjectCreateCommandDef : ICommandDef
{
    public uint Id { get; set; }
    public uint Type { get; set; }
    public Dictionary<uint, uint> TypeByCreator { get; set; }

    // 1962 turned some of these tiny objects into deployables (Recon Smoke Screen -> deployable 3692): spawn that instead
    public uint DeployableTypeId { get; set; }
    public bool MaxFromRegister { get; set; }
}