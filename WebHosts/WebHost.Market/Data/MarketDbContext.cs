using Microsoft.EntityFrameworkCore;
using WebHost.Market.Controllers;

namespace WebHost.Market.Data;

public class MarketDbContext : DbContext
{
    public MarketDbContext() { }
    public MarketDbContext(DbContextOptions<MarketDbContext> options) : base(options) { }

    public DbSet<MarketListing> Listings { get; set; } = null!;

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        if (!optionsBuilder.IsConfigured)
        {
            var charPath = WebHost.ClientApi.Characters.CharactersRepository.FindCanonicalStoragePath();
            var dir = System.IO.Path.GetDirectoryName(charPath);
            optionsBuilder.UseSqlite($"Data Source={System.IO.Path.Combine(dir!, "market.sqlite")}");
        }
    }
}
