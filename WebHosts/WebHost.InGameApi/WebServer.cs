using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Shared.Web;
using WebHost.ClientApi.Characters;

namespace WebHost.InGameApi;

public class WebServer : BaseWebServer
{
    public WebServer(IConfiguration configuration)
        : base(configuration)
    {
    }

    protected override void ConfigureChildServices(IServiceCollection services)
    {
        services.AddSingleton<ICharactersRepository, CharactersRepository>();
        // In-game API routes include character-scoped mutations and legacy hardcoded data
        // endpoints. Reuse the signed account filter so strict mode covers this host too.
        services.Configure<Microsoft.AspNetCore.Mvc.MvcOptions>(o => o.Filters.Add(new WebHost.ClientApi.Services.AccountFilter()));
    }

    protected override void ConfigureChild(IApplicationBuilder app, IWebHostEnvironment env)
    {
    }
}
