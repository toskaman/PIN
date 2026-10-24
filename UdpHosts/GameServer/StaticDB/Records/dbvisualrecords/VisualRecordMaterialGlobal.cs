namespace GameServer.StaticDB.Records.dbvisualrecords;
public record class VisualRecordMaterialGlobal
{
    public uint MaterialGlobalId { get; set; }
    public uint VisualRecordLodSubsectionId { get; set; }
    public string Value { get; set; }
}