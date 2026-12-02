using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace PrintServer.Notifications;

public static class NotificationServiceCollectionExtensions
{
    public const string WebhookClient = "printserver-webhook";

    public static IServiceCollection AddNotifications(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<NotificationOptions>().Bind(configuration.GetSection(NotificationOptions.SectionName));
        services.AddHttpClient(WebhookClient, client => client.Timeout = TimeSpan.FromSeconds(15));
        services.TryAddSingleton<IMailTransport, SmtpMailTransport>();
        services.AddSingleton<INotificationChannel>(provider => new WebhookChannel(
            provider.GetRequiredService<IHttpClientFactory>().CreateClient(WebhookClient),
            provider.GetRequiredService<IOptions<NotificationOptions>>().Value));
        services.AddSingleton<INotificationChannel>(provider => new EmailChannel(
            provider.GetRequiredService<IMailTransport>(),
            provider.GetRequiredService<IOptions<NotificationOptions>>().Value));
        services.AddSingleton<NotificationDispatcher>(provider =>
        {
            var settings = provider.GetRequiredService<IOptions<NotificationOptions>>().Value;
            var channels = provider.GetServices<INotificationChannel>()
                .Where(channel => (channel is WebhookChannel && settings.Webhook.IsConfigured) || (channel is EmailChannel && settings.Email.IsConfigured));
            return ActivatorUtilities.CreateInstance<NotificationDispatcher>(provider, channels);
        });
        services.TryAddSingleton(TimeProvider.System);
        services.AddHostedService<NotificationHostedService>();
        return services;
    }
}
