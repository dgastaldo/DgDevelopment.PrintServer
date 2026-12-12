using System.Globalization;
using System.Net.Mail;
using DgDevelopment.Notifications.Abstractions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using PrintServer.Core.Notifications;

namespace PrintServer.Notifications;

/// <summary>What sends a finished message: the real one talks SMTP, the tests put a stand-in.</summary>
public interface IMailTransport
{
    Task SendAsync(EmailOptions settings, MailMessage message, CancellationToken ct);
}

// Delegates the actual sending to the shared SmtpNotificationService (DgDevelopment.Notifications.Abstractions)
// instead of a second, independent SmtpClient implementation here - that package is also what
// DgDevelopment.Identity uses, so SMTP-sending logic only needs fixing/improving in one place.
// EmailOptions still builds a MailMessage with every recipient in To (EmailChannel's own shape),
// so this fans it out into one SendEmailAsync call per recipient.
public sealed class SmtpMailTransport : IMailTransport
{
    public async Task SendAsync(EmailOptions settings, MailMessage message, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(message);

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Email:Host"] = settings.Host,
                ["Email:Port"] = settings.Port.ToString(CultureInfo.InvariantCulture),
                ["Email:From"] = settings.From,
                ["Email:Username"] = settings.User,
                ["Email:Password"] = settings.Password,
            })
            .Build();
        var service = new SmtpNotificationService(configuration, NullLogger<SmtpNotificationService>.Instance);

        foreach (MailAddress recipient in message.To)
        {
            await service.SendEmailAsync(recipient.Address, message.Subject, message.Body, ct).ConfigureAwait(false);
        }
    }
}

public sealed class EmailChannel(IMailTransport transport, NotificationOptions options) : INotificationChannel
{
    public string Name => "email";

    public async Task SendAsync(NotificationEvent notification, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(notification);

        var settings = options.Email;
        using var message = new MailMessage { From = new MailAddress(settings.From!), Subject = Subject(settings, notification), Body = notification.Message };
        foreach (var recipient in settings.To)
        {
            message.To.Add(recipient);
        }

        await transport.SendAsync(settings, message, ct).ConfigureAwait(false);
    }

    private static string Subject(EmailOptions settings, NotificationEvent notification)
    {
        var text = $"{settings.SubjectPrefix} {notification.Title}".Replace('\r', ' ').Replace('\n', ' ');
        return text.Trim();
    }
}
