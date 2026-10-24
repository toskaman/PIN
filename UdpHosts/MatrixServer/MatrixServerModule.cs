using Autofac;
using Serilog;
using Shared.Common;

namespace MatrixServer;

public class MatrixServerModule : Module
{
    protected override void Load(ContainerBuilder builder)
    {
        RegisterTypes(builder);
        RegisterInstances(builder);
        base.Load(builder);
    }

    private static void RegisterTypes(ContainerBuilder builder)
    {
        builder.RegisterType<MatrixServerSettings>().SingleInstance();
        builder.RegisterType<MatrixServer>();
    }

    private static void RegisterInstances(ContainerBuilder builder)
    {
        builder.Register(ctx =>
                         {
                             var loggerConfig = new LoggerConfiguration()
                                                .ReadFrom.AppSettings()
                                                .MinimumLevel.Verbose()
                                                .WriteTo.Console(theme: SerilogTheme.Custom)
                                                .WriteTo.File(
                                                    "logs/matrix_.log",
                                                    outputTemplate: "[{Timestamp:HH:mm:ss.fff}] [{Level:u3}] {Message:lj}{NewLine}{Exception}",
                                                    rollingInterval: RollingInterval.Day,
                                                    rollOnFileSizeLimit: true,
 retainedFileCountLimit: null,
 retainedFileTimeLimit: System.TimeSpan.FromDays(30) /* RGPD: logs hold IP addresses; keep 30 days */);

                             var settings = ctx.Resolve<MatrixServerSettings>();

                             if (settings.LogLevel.HasValue)
                             {
                                 loggerConfig = loggerConfig.MinimumLevel.Is(settings.LogLevel.Value);
                             }

                             return loggerConfig.CreateLogger();
                         }).As<ILogger>().SingleInstance();
    }
}
