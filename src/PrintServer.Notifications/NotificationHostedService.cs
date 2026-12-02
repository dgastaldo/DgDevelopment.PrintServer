using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PrintServer.Core.Accounts;
using PrintServer.Core.Printing;
using PrintServer.Core.Queue;

namespace PrintServer.Notifications;

/// <summary>Starts the rounds when there is something to send through and a queue to look at.</summary>
public sealed partial class NotificationHostedService(IServiceProvider services, IOptions<NotificationOptions> options, ILogger<NotificationHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.HasChannel)
        {
            LogOff();
            return;
        }

        if (services.GetService<IJobStore>() is null)
        {
            LogNoQueue();
            return;
        }

        LogOn();
        var sources = new NotificationSources(
            services.GetRequiredService<IJobStore>(),
            services.GetRequiredService<IPrinterBackend>(),
            services.GetRequiredService<IUserStore>(),
            services.GetRequiredService<IConfiguration>());
        var worker = ActivatorUtilities.CreateInstance<NotificationService>(services, sources);
        await worker.RunAsync(stoppingToken).ConfigureAwait(false);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Notifications are off: no webhook and no email are configured (section Notifications).")]
    private partial void LogOff();

    [LoggerMessage(Level = LogLevel.Warning, Message = "Notifications need the queue: set Watcher:Path.")]
    private partial void LogNoQueue();

    [LoggerMessage(Level = LogLevel.Information, Message = "Notifications are on.")]
    private partial void LogOn();
}
