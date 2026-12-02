using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PrintServer.Core.Notifications;
using PrintServer.Notifications;

namespace PrintServer.Host;

/// <summary><c>notify test</c>: sends a test message through the configured webhook and email, so that the settings can be checked at once.</summary>
internal static class NotifyCommand
{
    public const string Usage = """
        Usage: PrintServer.Host notify test        sends a test message to the webhook and the email of the section Notifications
        """;

    public static async Task<int> RunAsync(string[] args, IConfiguration configuration, TextWriter output, TextWriter error, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);

        if (args.Length != 1 || !string.Equals(args[0], "test", StringComparison.OrdinalIgnoreCase))
        {
            await error.WriteLineAsync(Usage).ConfigureAwait(false);
            return 2;
        }

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddNotifications(configuration);
        var provider = services.BuildServiceProvider();
        await using var _ = provider.ConfigureAwait(false);

        var settings = provider.GetRequiredService<IOptions<NotificationOptions>>().Value;
        var dispatcher = provider.GetRequiredService<NotificationDispatcher>();
        if (!settings.HasChannel || !dispatcher.HasChannels)
        {
            await error.WriteLineAsync("No webhook and no email are configured: set Notifications:Webhook:Url or Notifications:Email (host, from, to).").ConfigureAwait(false);
            return 1;
        }

        var kinds = NotificationKinds.All.Where(settings.IsEnabled).ToList();
        await output.WriteLineAsync("Events on: " + (kinds.Count == 0 ? "none" : string.Join(", ", kinds))).ConfigureAwait(false);

        var message = new NotificationEvent(
            "test",
            "test:" + Guid.NewGuid().ToString("N"),
            NotificationTexts.Get(settings.Language, "test.title"),
            NotificationTexts.Get(settings.Language, "test.message", Environment.MachineName),
            DateTimeOffset.UtcNow);
        var results = await dispatcher.SendAsync(message, ct).ConfigureAwait(false);
        foreach (var result in results)
        {
            await output.WriteLineAsync(result.Succeeded ? $"{result.Channel}: sent" : $"{result.Channel}: FAILED - {result.Error}").ConfigureAwait(false);
        }

        return results.All(result => result.Succeeded) ? 0 : 1;
    }
}
