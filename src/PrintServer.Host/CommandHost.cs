using System.Reflection;
using Microsoft.EntityFrameworkCore;
using PrintServer.Backends.Selection;
using PrintServer.Core.Accounts;
using PrintServer.Core.Https;
using PrintServer.Core.Printing;
using PrintServer.Core.Queue;
using PrintServer.Notifications;
using PrintServer.Queue;
using PrintServer.Queue.Accounts;

namespace PrintServer.Host;

internal static class CommandHost
{
    private static readonly HashSet<string> JobCommandNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "status", "queue", "job", "retry", "cancel", "continue",
    };

    private static readonly HashSet<string> InfoCommandNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "help", "--help", "-h", "version", "--version",
    };

    public static bool Handles(string firstArgument) =>
        string.Equals(firstArgument, "user", StringComparison.OrdinalIgnoreCase)
        || string.Equals(firstArgument, "notify", StringComparison.OrdinalIgnoreCase)
        || JobCommandNames.Contains(firstArgument)
        || InfoCommandNames.Contains(firstArgument);

    public static string Version()
    {
        var version = typeof(CommandHost).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";
        var plus = version.IndexOf('+', StringComparison.Ordinal);
        return plus < 0 ? version : version[..plus];
    }

    public static string HelpText() => JobCommands.Usage + Environment.NewLine + Environment.NewLine + UserCommand.Usage + Environment.NewLine + Environment.NewLine + NotifyCommand.Usage;

    public static async Task<int> RunAsync(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        var command = args[0];
        if (string.Equals(command, "version", StringComparison.OrdinalIgnoreCase) || string.Equals(command, "--version", StringComparison.Ordinal))
        {
            await Console.Out.WriteLineAsync(Version()).ConfigureAwait(false);
            return 0;
        }

        if (InfoCommandNames.Contains(command))
        {
            await Console.Out.WriteLineAsync(HelpText()).ConfigureAwait(false);
            return 0;
        }

        using var configuration = new ConfigurationManager();
        configuration.SetBasePath(AppContext.BaseDirectory);
        configuration.AddJsonFile("appsettings.json", optional: true);
        MachineConfiguration.Add(configuration, MachineConfiguration.Resolve(Environment.GetEnvironmentVariable(MachineConfiguration.EnvironmentVariable), HostPlatformDetector.Current()));
        configuration.AddEnvironmentVariables();

        if (string.Equals(command, "notify", StringComparison.OrdinalIgnoreCase))
        {
            return await NotifyCommand.RunAsync(args[1..], configuration, Console.Out, Console.Error, CancellationToken.None).ConfigureAwait(false);
        }

        if (string.IsNullOrWhiteSpace(configuration["Watcher:Path"]))
        {
            await Console.Error.WriteLineAsync("Watcher:Path is not configured: the queue and the users live in the queue database, which exists only when the watched folder is set.").ConfigureAwait(false);
            return 1;
        }

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddPrinterBackend(configuration);
        services.AddJobQueue(configuration);
        var provider = services.BuildServiceProvider();
        await using var _ = provider.ConfigureAwait(false);

        var location = provider.GetRequiredService<QueueDatabaseLocation>();
        var directory = Path.GetDirectoryName(location.Path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var factory = provider.GetRequiredService<IDbContextFactory<QueueDbContext>>();
        using (var db = factory.CreateDbContext())
        {
            await db.Database.MigrateAsync().ConfigureAwait(false);
        }

        if (string.Equals(command, "user", StringComparison.OrdinalIgnoreCase))
        {
            return await UserCommand.RunAsync(
                args[1..],
                provider.GetRequiredService<LocalAccounts>(),
                provider.GetRequiredService<IUserStore>(),
                Console.Out,
                Console.Error,
                CancellationToken.None,
                provider.GetRequiredService<IExternalUserStore>()).ConfigureAwait(false);
        }

        var backend = provider.GetRequiredService<IPrinterBackend>();
        var jobs = new JobCommandServices(
            provider.GetRequiredService<IJobStore>(),
            provider.GetRequiredService<JobAdministrator>(),
            backend.ListPrintersAsync,
            () => HttpsCertificate.Read(string.IsNullOrWhiteSpace(configuration[HttpsCertificate.ConfigurationKey]) ? HttpsCertificate.DefaultPath() : configuration[HttpsCertificate.ConfigurationKey]!));
        return await JobCommands.RunAsync(command, args[1..], jobs, Console.Out, Console.Error, CancellationToken.None).ConfigureAwait(false);
    }
}
