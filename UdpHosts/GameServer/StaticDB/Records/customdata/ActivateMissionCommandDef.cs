using System.Text.RegularExpressions;

namespace GameServer.StaticDB.Records.customdata;

public record ActivateMissionCommandDef : ICommandDef
{
    public uint Id { get; set; }
    public string Comment { get; set; }

    public uint GetMissionId()
    {
        if (string.IsNullOrEmpty(Comment))
        {
            return 0;
        }

        var match = Regex.Match(Comment, @"^(\d+)");
        return match.Success && uint.TryParse(match.Groups[1].Value, out var mid) ? mid : 0;
    }
}