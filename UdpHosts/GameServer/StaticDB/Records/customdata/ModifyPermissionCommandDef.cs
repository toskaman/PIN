namespace GameServer.StaticDB.Records.customdata;
public record class ModifyPermissionCommandDef : ICommandDef
{
    public uint Id { get; set; }
    public bool? Glider { get; set; }
    public bool? GliderHud { get; set; }
    public bool? Hover { get; set; }
    public bool? Jetpack { get; set; }

    // AUDIT pass 8: bits the retail capture shows ModifyPermission effects changing (research/captures/2016-11-15/PERMISSIONS.md)
    public bool? Weapon { get; set; }
    public bool? Abilities { get; set; }
    public bool? Movement { get; set; }
    public bool? Sprint { get; set; }
    public bool? Jump { get; set; }
    public bool? Interact { get; set; }
    public bool? Melee { get; set; }
    public bool? Crouch { get; set; }
    public bool? CalldownAbilities { get; set; }
    public bool? BattleframeAbilities { get; set; }
}