using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Shared.Web;
using WebHost.ClientApi.Characters;
using WebHost.Market.Data;

namespace WebHost.Market;

public class WebServer : BaseWebServer
{
    public WebServer(IConfiguration configuration) 
        : base(configuration)
    {
    }

    protected override void ConfigureChildServices(IServiceCollection services) 
    {
        services.AddDbContext<MarketDbContext>();
        services.AddSingleton<ICharactersRepository, CharactersRepository>();
        // Market mutations are character-scoped; do not leave them outside account ownership
        // enforcement when the public server uses strict mode.
        services.Configure<Microsoft.AspNetCore.Mvc.MvcOptions>(o => o.Filters.Add(new WebHost.ClientApi.Services.AccountFilter()));
    }
    
    protected override void ConfigureChild(IApplicationBuilder app, IWebHostEnvironment env)
    {
        using var scope = app.ApplicationServices.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MarketDbContext>();
        db.Database.EnsureCreated();
    }
}
