using System.Net;
using System.Net.Mail;
using PrintServer.Core.Notifications;

namespace PrintServer.Notifications;

/// <summary>What sends a finished message: the real one talks SMTP, the tests put a stand-in.</summary>
public interface IMailTransport
{
    Task SendAsync(EmailOptions settings, MailMessage message, CancellationToken ct);
}

public sealed class SmtpMailTransport : IMailTransport
{
    public async Task SendAsync(EmailOptions settings, MailMessage message, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(message);

        using var client = new SmtpClient(settings.Host, settings.Port) { EnableSsl = settings.UseStartTls, Timeout = 30_000 };
        if (!string.IsNullOrEmpty(settings.User))
        {
            client.Credentials = new NetworkCredential(settings.User, settings.Password);
        }

        await client.SendMailAsync(message, ct).ConfigureAwait(false);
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
