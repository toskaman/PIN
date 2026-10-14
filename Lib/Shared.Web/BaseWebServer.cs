using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Authentication;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog;
using Shared.Common;
using Shared.Web.Config;
using System.Threading.RateLimiting;

namespace Shared.Web;

public abstract class BaseWebServer
{
    protected BaseWebServer(IConfiguration configuration)
    {
        Configuration = configuration;
    }

    public IConfiguration Configuration { get; }

    public static IHost Build(Type serverType, IConfiguration configuration)
    {
        try
        {
            if (serverType.FullName == null)
            {
                throw new ArgumentNullException(nameof(serverType.FullName));
            }

            Log.Information($"Starting web host {serverType.FullName}");
            #pragma warning disable SYSLIB0039 // TLS 1.0 required
            var hostBuilder =
                Host.CreateDefaultBuilder()
                    .ConfigureWebHostDefaults(webBuilder =>
                                              {
                                                  webBuilder.UseKestrel((_, serverOpts) =>
                                                                        {
                                                                            serverOpts.ConfigureHttpsDefaults(opts =>
                                                                                                              {
                                                                                                                  opts.SslProtocols = SslProtocols.Tls | // Required by FF itself *sigh*, completely insecure
                                                                                                                                      SslProtocols.Tls12 |
                                                                                                                                      SslProtocols.Tls13;
                                                                                                              });
                                                                        })
                                                            .UseStartup(serverType)
                                                            .UseUrls(configuration.GetSection("Firefall")
                                                                                  .Get<Firefall>()
                                                                                  .WebHosts[serverType.FullName.Replace(".WebServer", string.Empty)]
                                                                                  .Urls.Split(";"));
                                              })
                    .ConfigureHostConfiguration(hostConfigurationBuilder =>
                                                {
                                                    hostConfigurationBuilder.AddConfiguration(configuration);
                                                })
                    .ConfigureServices(serviceConfigurationBuilder =>
                                       {
                                           serviceConfigurationBuilder.AddSingleton(configuration.GetSection("Firefall")
                                                                                                 .Get<Firefall>())
                                                                      .AddSwaggerGen()
                                                                      .AddControllers()
                                                                      .AddJsonOptions(options =>
                                                                                      {
                                                                                          options.JsonSerializerOptions
                                                                                                 .PropertyNamingPolicy = new SnakeCasePropertyNamingPolicy();
                                                                                      });
                                       })
                    .UseSerilog();
            #pragma warning restore SYSLIB0039
            return hostBuilder.Build();
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "Host terminated unexpectedly");

            return null;
        }
    }

    public void ConfigureServices(IServiceCollection services)
    {
        // Release 2026-10-03: behind a TLS-terminating reverse proxy the client address comes from X-Forwarded-For.
        // Only loopback proxies are trusted by default; add others in Firefall:TrustedProxies. The real address is
        // required: Oracle login tickets are bound to it and the UDP Login checks it.
        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.ForwardLimit = 1;
            foreach (var proxy in Configuration.GetSection("Firefall:TrustedProxies").Get<string[]>() ?? [])
            {
                if (IPAddress.TryParse(proxy, out var address))
                {
                    options.KnownProxies.Add(address);
                }
            }
        });

        // Release 2026-10-03: per-address rate limits (no limit existed). Loopback callers and asset streaming are
        // exempt; account creation has its own much smaller budget.
        int requestsPerMinute = Configuration.GetValue<int?>("Firefall:RateLimit:RequestsPerMinute") ?? 600;
        int accountCreationsPerHour = Configuration.GetValue<int?>("Firefall:RateLimit:AccountCreationsPerHour") ?? 5;
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
            {
                var remote = context.Connection.RemoteIpAddress;
                if (remote == null || IPAddress.IsLoopback(remote.IsIPv4MappedToIPv6 ? remote.MapToIPv4() : remote) ||
                    context.Request.Path.StartsWithSegments("/AssetStream") || context.Request.Path.StartsWithSegments("/vtex"))
                {
                    return RateLimitPartition.GetNoLimiter("exempt");
                }

                var key = (remote.IsIPv4MappedToIPv6 ? remote.MapToIPv4() : remote).ToString();
                if (IsAccountCreation(context.Request))
                {
                    return RateLimitPartition.GetFixedWindowLimiter("accounts:" + key, _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = Math.Max(1, accountCreationsPerHour), Window = TimeSpan.FromHours(1), QueueLimit = 0,
                    });
                }

                return RateLimitPartition.GetFixedWindowLimiter("ip:" + key, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = Math.Max(1, requestsPerMinute), Window = TimeSpan.FromMinutes(1), QueueLimit = 0,
                });
            });
        });

        ConfigureChildServices(services);
    }

    /// <summary>POST /api/v2/accounts (account creation), the only unsigned mutating request.</summary>
    public static bool IsAccountCreation(HttpRequest request)
        => HttpMethods.IsPost(request.Method) &&
           string.Equals(request.Path.Value?.TrimEnd('/'), "/api/v2/accounts", StringComparison.OrdinalIgnoreCase);

    public void Configure(IApplicationBuilder app, IWebHostEnvironment env)
    {
        app.UseForwardedHeaders();
        app.UseRateLimiter();

        // Release 2026-10-03: the API explorer is a development tool, not something to publish on a public server.
        if (env.IsDevelopment() || Configuration.GetValue<bool>("Firefall:EnableSwagger"))
        {
            app.UseSwagger();
            app.UseSwaggerUI(c =>
                             {
                                 c.SwaggerEndpoint("/swagger/v1/swagger.json", "Firefall API");
                             });
        }

        bool logNotFoundBodies = env.IsDevelopment() || Configuration.GetValue<bool>("Firefall:LogNotFoundBodies");

        // log requests which produce 404 responses so we can fill in the missing endpoints
        app.Use(async (context, next) =>
                {
                    context.Request.EnableBuffering();
                    await next();
                    if (context.Response.StatusCode == (int)HttpStatusCode.NotFound)
                    {
                        var req = context.Request;
                        if (req.Path.StartsWithSegments("/AssetStream") || req.Path.StartsWithSegments("/vtex"))
                        {
                            Log.Debug($"Asset probe NotFound: {req.GetEncodedUrl()}");
                        }
                        else if (logNotFoundBodies && !IsAccountCreation(req))
                        {
                            // Development aid only: bodies may contain credentials or personal data.
                            req.Body.Position = 0;
                            using var streamReader =
                                new StreamReader(req.Body, Encoding.UTF8, true, 1024, true);
                            var body = await streamReader.ReadToEndAsync();
                            Log.Warning($"NotFound: {req.GetEncodedUrl()} ;; {req.Method} ;; {(body.Length > 2048 ? body[..2048] + "..." : body)}");
                        }
                        else
                        {
                            Log.Warning($"NotFound: {req.Method} {req.Path}");
                        }
                    }
                });

        if (env.IsDevelopment())
        {
            _ = app.UseDeveloperExceptionPage();
        }

        var hostName = GetType().FullName?.Replace(".WebServer", string.Empty) ?? string.Empty;
        var firefall = Configuration.GetSection("Firefall").Get<Firefall>();
        bool hasHttps = false;
        if (firefall?.WebHosts != null && firefall.WebHosts.TryGetValue(hostName, out var webHostConfig) && !string.IsNullOrWhiteSpace(webHostConfig.Urls))
        {
            hasHttps = webHostConfig.Urls.Split(';').Any(u => u.Trim().StartsWith("https://", StringComparison.OrdinalIgnoreCase));
        }

        if (hasHttps)
        {
            app.UseHttpsRedirection();
        }

        _ = app.UseSerilogRequestLogging()
               .UseRouting()
               .UseEndpoints(endpoints => { _ = endpoints.MapControllers(); });

        ConfigureChild(app, env);
    }

    protected virtual void ConfigureChildServices(IServiceCollection services)
    {
        services.AddSwaggerGen();
    }

    protected virtual void ConfigureChild(IApplicationBuilder app, IWebHostEnvironment env)
    {
    }
}