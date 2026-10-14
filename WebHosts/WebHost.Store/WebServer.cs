using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Shared.Web;

namespace WebHost.Store;

public class WebServer : BaseWebServer
{
    public WebServer(IConfiguration configuration) 
        : base(configuration) 
    {
    }

    protected override void ConfigureChildServices(IServiceCollection services)
    {
        services.AddSingleton<WebHost.ClientApi.Characters.ICharactersRepository, WebHost.ClientApi.Characters.CharactersRepository>();
        services.AddDbContext<WebHost.ClientApi.Data.ExchangeDbContext>();
        // Store mutations expose character-scoped routes; use the same signed account and
        // ownership gate as ClientApi when strict mode is enabled.
        services.Configure<Microsoft.AspNetCore.Mvc.MvcOptions>(o => o.Filters.Add(new WebHost.ClientApi.Services.AccountFilter()));
    }
    
    protected override void ConfigureChild(IApplicationBuilder app, IWebHostEnvironment env)
    {
        // Ensure database is created on startup if missing
        using var scope = app.ApplicationServices.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WebHost.ClientApi.Data.ExchangeDbContext>();
        db.Database.EnsureCreated();
    }
}
