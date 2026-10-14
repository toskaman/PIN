using System.Text.Json.Serialization;

namespace WebHost.ClientApi.Login.Models;

public class DailyRewards
{
    [JsonPropertyName("day")]
    public uint Day { get; set; }

    [JsonPropertyName("item_type")]
    public uint ItemType { get; set; }

    // Alias de sécurité pour l'UI Lua Firefall
    [JsonPropertyName("item_id")]
    public uint ItemId => ItemType;

    [JsonPropertyName("item_sdb_id")]
    public uint ItemSdbId => ItemType;

    [JsonPropertyName("quantity")]
    public uint Quantity { get; set; }
}