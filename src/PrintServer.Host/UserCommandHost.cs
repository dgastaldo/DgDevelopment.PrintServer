using Microsoft.EntityFrameworkCore;
using PrintServer.Core.Accounts;
using PrintServer.Backends.Selection;
using PrintServer.Queue;
using PrintServer.Queue.Accounts;

namespace PrintServer.Host;

internal static class UserCommandHost
{
    public static async Task<int> RunAsync(string[] args)
    {
        using var configuration = new ConfigurationManager();
        configuration.SetBasePath(AppContext.BaseDirectory);
        configuration.AddJsonFile("appsettings.json", optional: true);
        MachineConfiguration.Add(configuration, MachineConfiguration.Resolve(Environment.GetEnvironmentVariable(MachineConfiguration.EnvironmentVariable), HostPlatformDetector.Current()));
        configuration.AddEnvironmentVariables();

        if (string.IsNullOrWhiteSpace(configuration["Watcher:Path"]))
        {
            await Console.Error.WriteLineAsync("Watcher:Path is not configured: the users live in the queue database, which exists only when the watched folder is set.").ConfigureAwait(false);
            return 1;
        }

        var services = new ServiceCollection();
        services.AddLogging();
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

        return await UserCommand.RunAsync(
            args,
            provider.GetRequiredService<LocalAccounts>(),
            provider.GetRequiredService<IUserStore>(),
            Console.Out,
            Console.Error,
            CancellationToken.None).ConfigureAwait(false);
    }
}
