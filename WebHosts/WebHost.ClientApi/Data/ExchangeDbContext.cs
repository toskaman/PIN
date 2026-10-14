using Microsoft.EntityFrameworkCore;
using WebHost.ClientApi.Controllers;

namespace WebHost.ClientApi.Data;

public class ExchangeDbContext : DbContext
{
    public ExchangeDbContext() { }
    public ExchangeDbContext(DbContextOptions<ExchangeDbContext> options) : base(options) { }

    public DbSet<ExchangeListing> Listings { get; set; } = null!;

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        if (!optionsBuilder.IsConfigured)
        {
            var charPath = WebHost.ClientApi.Characters.CharactersRepository.FindCanonicalStoragePath();
            var dir = System.IO.Path.GetDirectoryName(charPath);
            optionsBuilder.UseSqlite($"Data Source={System.IO.Path.Combine(dir!, "exchange.sqlite")}");
        }
    }
}
