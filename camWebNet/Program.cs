using camWebNet.Models;
using camWebNet.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.Text.Json;

namespace camWebNet;

static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);

        EnsureDefaultConfig();

        var host = CreateHostBuilder().Build();
        var trayService = host.Services.GetRequiredService<TrayIconService>();
        var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();

        lifetime.ApplicationStopping.Register(() => Application.Exit());

        trayService.OnRestart += async () =>
        {
            var svc = host.Services.GetRequiredService<VideoStreamHostedService>();
            await svc.StopAsync(CancellationToken.None);
            await svc.StartAsync(CancellationToken.None);
        };

        trayService.OnExit += () =>
        {
            lifetime.StopApplication();
        };

        trayService.OnOpenSettings += () =>
        {
            var path = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
            if (File.Exists(path))
            {
                try
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = path,
                        UseShellExecute = true
                    });
                }
                catch (Exception ex)
                {
                    var logger = host.Services.GetRequiredService<ILogger<NotifyIcon>>();
                    logger.LogWarning(ex, "Could not open settings file");
                }
            }
        };

        host.Start();
        trayService.Initialize();

        Application.Run();

        host.StopAsync().GetAwaiter().GetResult();
        host.Dispose();
    }

    static IHostBuilder CreateHostBuilder()
    {
        return Host.CreateDefaultBuilder()
            .ConfigureAppConfiguration((context, config) =>
            {
                config.Sources.Clear();
                config.SetBasePath(AppContext.BaseDirectory);
                config.AddJsonFile("appsettings.json", optional: false, reloadOnChange: true);
            })
            .ConfigureServices((context, services) =>
            {
                services.Configure<CameraSettings>(context.Configuration.GetSection("Camera"));
                services.Configure<ServerSettings>(context.Configuration.GetSection("Server"));
                services.Configure<LoggingSettings>(context.Configuration.GetSection("Logging"));

                services.AddSingleton<ICameraService, CameraService>();
                services.AddSingleton<IStreamServer, StreamServer>();
                services.AddSingleton<TrayIconService>();
                services.AddHostedService<VideoStreamHostedService>();
            })
            .ConfigureLogging((context, logging) =>
            {
                logging.ClearProviders();
                logging.AddConsole();
                logging.AddDebug();

                var logFile = context.Configuration["Logging:LogFile"];
                if (!string.IsNullOrEmpty(logFile))
                {
                    var levelStr = context.Configuration["Logging:LogLevel"] ?? "Information";
                    var level = Enum.TryParse<LogLevel>(levelStr, out var parsed) ? parsed : LogLevel.Information;
                    var path = Path.Combine(AppContext.BaseDirectory, logFile);
                    logging.AddFile(path, level);
                }
            });
    }

    static void EnsureDefaultConfig()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        if (File.Exists(path)) return;

        var defaults = new AppSettings();
        var json = JsonSerializer.Serialize(defaults, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(path, json);
    }
}
