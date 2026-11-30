using System.Net.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PrintServer.Core.Printing;

namespace PrintServer.Watching;

public sealed partial class FolderLayoutService : BackgroundService
{
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(1);

    private readonly string _root;
    private readonly IPrinterBackend? _backend;
    private readonly ILogger<FolderLayoutService> _logger;

    public FolderLayoutService(IOptions<WatcherOptions> options, IServiceProvider services, ILogger<FolderLayoutService> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(logger);

        _root = System.IO.Path.GetFullPath(options.Value.Path ?? throw new InvalidOperationException("Watcher:Path is required."));
        _backend = (IPrinterBackend?)services.GetService(typeof(IPrinterBackend));
        _logger = logger;
    }

    internal async Task EnsureOnceAsync(CancellationToken ct)
    {
        if (!Directory.Exists(_root))
        {
            return;
        }

        var printers = await PrinterNamesAsync(ct).ConfigureAwait(false);
        try
        {
            foreach (var path in FolderLayout.Ensure(_root, printers))
            {
                LogCreated(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogFailed(ex, _root);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await EnsureOnceAsync(stoppingToken).ConfigureAwait(false);
            try
            {
                await Task.Delay(RefreshInterval, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task<IReadOnlyList<string>> PrinterNamesAsync(CancellationToken ct)
    {
        if (_backend is null)
        {
            return [];
        }

        try
        {
            var printers = await _backend.ListPrintersAsync(ct).ConfigureAwait(false);
            return [.. printers.Where(printer => !printer.IsDefault).Select(printer => printer.Name)];
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or HttpRequestException or TimeoutException)
        {
            LogPrintersUnavailable(ex);
            return [];
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Created the folder '{Path}'.")]
    private partial void LogCreated(string path);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not create the folders in '{Path}'.")]
    private partial void LogFailed(Exception exception, string path);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not read the printers to create their folders.")]
    private partial void LogPrintersUnavailable(Exception exception);
}
