namespace GameServer.StaticDB.Records.dbvisualrecords;
public record class VisualRecordLodSubsection
{
    public uint MaterialId { get; set; }
    public uint VisualRecordLodId { get; set; }
    public uint VisualRecordLodSubsectionId { get; set; }
    public uint CziMapId { get; set; }
    public byte Order { get; set; }
}