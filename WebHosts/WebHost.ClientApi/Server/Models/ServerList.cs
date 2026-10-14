using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace WebHost.ClientApi.Server.Models;

public class ServerList
{
    [JsonPropertyName("zone_list")]
    public IEnumerable<ZoneInfo> ZoneList { get; set; }
}

public class ZoneInfo
{
    [JsonPropertyName("zone_name")]
    public string ZoneName { get; set; } = "Copacabana Beta";

    [JsonPropertyName("matrix_url")]
    public string MatrixUrl { get; set; } = "127.0.0.1:25000";

    [JsonPropertyName("match")]
    public int Match { get; set; } = 0;

    [JsonPropertyName("revision")]
    public int Revision { get; set; } = 0;

    [JsonPropertyName("protocol_version")]
    public int ProtocolVersion { get; set; } = 0;

    [JsonPropertyName("owner")]
    public string Owner { get; set; } = "Red 5";

    [JsonPropertyName("players")]
    public int Players { get; set; } = 1;
}