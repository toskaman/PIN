namespace WebHost.ClientApi.Characters.Models;

public class CharacterSessionUpdate
{
    public int AdditionalTimePlayedSecs { get; set; }
    public float PosX { get; set; }
    public float PosY { get; set; }
    public float PosZ { get; set; }
    public uint ZoneId { get; set; }
    public uint Health { get; set; }
    public uint Experience { get; set; }
}
