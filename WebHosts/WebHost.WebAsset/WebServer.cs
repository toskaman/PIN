using System.IO;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Shared.Web;

namespace WebHost.WebAsset;

public class WebServer : BaseWebServer
{
    public WebServer(IConfiguration configuration)
        : base(configuration)
    {
    }

    protected override void ConfigureChildServices(IServiceCollection services)
    {
    }

    protected override void ConfigureChild(IApplicationBuilder app, IWebHostEnvironment env)
    {
        var assetsPath = Path.Combine(env.ContentRootPath, "Assets");
        if (!Directory.Exists(assetsPath))
        {
            var fallback = Path.Combine(Directory.GetCurrentDirectory(), "Assets");
            if (Directory.Exists(fallback))
            {
                assetsPath = fallback;
            }
            else
            {
                Directory.CreateDirectory(assetsPath);
            }
        }

        app.UseStaticFiles(new StaticFileOptions
                           {
                               FileProvider = new PhysicalFileProvider(assetsPath),
                               RequestPath = string.Empty,
                               ServeUnknownFileTypes = true,
                               DefaultContentType = "application/octet-stream"
                           });

        // Release round 12: the client's VTRemotePath had no server, so the virtual-texture streamer opened three IO slots
        // to the hosts "0", "1", "2" (WinHTTP 0x2ee7 at every login). Serve the installed static.vtex (Range requests)
        // at /vtex/<env>-<build>/static.vtex, the path firefall.ini points VTRemotePath at.
        var vtDir = FindVirtualTextureDirectory();
        if (vtDir != null)
        {
            app.UseStaticFiles(new StaticFileOptions
                               {
                                   FileProvider = new PhysicalFileProvider(vtDir),
                                   RequestPath = "/vtex/prod-1962",
                                   ServeUnknownFileTypes = true,
                                   DefaultContentType = "application/octet-stream"
                               });
        }
    }

    private string FindVirtualTextureDirectory()
    {
        var candidates = new System.Collections.Generic.List<string>();
        var configured = Configuration?["FirefallPath"] ?? System.Environment.GetEnvironmentVariable("FIREFALL_PATH");
        if (!string.IsNullOrWhiteSpace(configured))
        {
            candidates.Add(configured);
        }

        foreach (var steam in new[] { @"C:\Program Files (x86)\Steam", @"C:\Program Files\Steam" })
        {
            var vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
            if (!File.Exists(vdf))
            {
                continue;
            }

            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
            {
                candidates.Add(Path.Combine(m.Groups[1].Value.Replace("\\\\", "\\"), "steamapps", "common", "Firefall"));
            }
        }

        foreach (var root in candidates)
        {
            var dir = Path.Combine(root, "system", "vt");
            if (File.Exists(Path.Combine(dir, "static.vtex")))
            {
                return dir;
            }
        }

        return null;
    }
}