using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Shared.Web;
using WebHost.ClientApi.Armies;
using WebHost.ClientApi.Characters;

namespace WebHost.ClientApi;

public class WebServer : BaseWebServer
{
    public WebServer(IConfiguration configuration)
        : base(configuration)
    {
    }

    protected override void ConfigureChildServices(IServiceCollection services)
    {
        services.AddScoped<ICharactersRepository, CharactersRepository>();
        services.AddSingleton<IArmyRepository, ArmyRepository>();
        services.AddDbContext<Data.ExchangeDbContext>();

        // Round 7: accounts - every request is bound to the account that signed it (X-Red5-Signature).
        services.Configure<Microsoft.AspNetCore.Mvc.MvcOptions>(o => o.Filters.Add(new Services.AccountFilter()));
    }

    protected override void ConfigureChild(IApplicationBuilder app, IWebHostEnvironment env)
    {
        using var scope = app.ApplicationServices.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Data.ExchangeDbContext>();
        db.Database.EnsureCreated();

        // QA 2026-10-08: the client's Market panel calls clientapi_host (/api/v2/market/..., /api/v2/characters/{id}/market/...,
        // market_categories, item_display_attributes) but those routes live in WebHost.Market (4410): every market call
        // returned 404 in game. Requests no ClientApi controller handled are forwarded there unchanged (signature included).
        // Release 2026-10-14: public legal pages (no signature needed): /legal/privacy and /legal/terms.
        app.Use(async (context, next) =>
        {
            var legalPath = context.Request.Path.Value?.TrimEnd('/') ?? string.Empty;
            var page = legalPath.Equals("/legal/privacy", System.StringComparison.OrdinalIgnoreCase) ? "PRIVACY.md"
                : legalPath.Equals("/legal/terms", System.StringComparison.OrdinalIgnoreCase) ? "TERMS.md" : null;
            if (page == null || !HttpMethods.IsGet(context.Request.Method))
            {
                await next();
                return;
            }

            var file = Services.LegalPages.Find(page);
            if (file == null)
            {
                context.Response.StatusCode = 404;
                return;
            }

            context.Response.ContentType = "text/html; charset=utf-8";
            await context.Response.WriteAsync(Services.LegalPages.Render(System.IO.File.ReadAllText(file), Configuration));
        });

        var marketBase = System.Environment.GetEnvironmentVariable("PIN_MARKET_URL") ?? "http://127.0.0.1:4410";
        var proxy = new System.Net.Http.HttpClient { Timeout = System.TimeSpan.FromSeconds(15) };
        app.Use(async (context, next) =>
        {
            var path = context.Request.Path.Value ?? string.Empty;
            if (!(path.Contains("/market", System.StringComparison.OrdinalIgnoreCase) || path.Contains("item_display_attributes", System.StringComparison.OrdinalIgnoreCase)))
            {
                await next();
                return;
            }

            var forward = new System.Net.Http.HttpRequestMessage(new System.Net.Http.HttpMethod(context.Request.Method), marketBase + path + context.Request.QueryString);
            if (context.Request.ContentLength > 0 || context.Request.Headers.ContainsKey("Transfer-Encoding"))
            {
                var ms = new System.IO.MemoryStream();
                await context.Request.Body.CopyToAsync(ms);
                forward.Content = new System.Net.Http.ByteArrayContent(ms.ToArray());
                if (context.Request.ContentType != null)
                {
                    forward.Content.Headers.TryAddWithoutValidation("Content-Type", context.Request.ContentType);
                }
            }

            // The client signs the host it called (localhost); keep it so the market host accepts the signature
            // (forwarding to 127.0.0.1 made every signed market call fail with 401 ERR_BAD_HOST).
            forward.Headers.Host = context.Request.Host.Value;
            foreach (var header in context.Request.Headers)
            {
                if (header.Key.StartsWith("X-", System.StringComparison.OrdinalIgnoreCase) || header.Key.Equals("Accept", System.StringComparison.OrdinalIgnoreCase))
                {
                    forward.Headers.TryAddWithoutValidation(header.Key, header.Value.ToArray());
                }
            }

            try
            {
                using var response = await proxy.SendAsync(forward);
                context.Response.StatusCode = (int)response.StatusCode;
                if (response.Content.Headers.ContentType != null)
                {
                    context.Response.ContentType = response.Content.Headers.ContentType.ToString();
                }

                await response.Content.CopyToAsync(context.Response.Body);
            }
            catch (System.Net.Http.HttpRequestException)
            {
                context.Response.StatusCode = 503;
            }
        });
    }
}