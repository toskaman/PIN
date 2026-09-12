using System.Text.Json.Serialization;

namespace WebHost.Store.Models;

public class StoreProduct
{
    [JsonPropertyName("id")]
    public int Id { get; set; }

    [JsonPropertyName("active")]
    public bool Active { get; set; } = true;

    [JsonPropertyName("approved")]
    public bool Approved { get; set; } = true;

    [JsonPropertyName("featured")]
    public bool Featured { get; set; } = true;

    [JsonPropertyName("best_discount")]
    public int BestDiscount { get; set; }

    [JsonPropertyName("created_at")]
    public string CreatedAt { get; set; } = "2026-01-01T00:00:00Z";

    [JsonPropertyName("overview_image")]
    public string OverviewImage { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("lowest_price")]
    public int LowestPrice { get; set; } = 100;

    [JsonPropertyName("sdb_id")]
    public int SdbId { get; set; }

    [JsonPropertyName("sdb_type")]
    public string SdbType { get; set; } = "item";

    [JsonPropertyName("currency")]
    public string Currency { get; set; } = "red_beans";
}
