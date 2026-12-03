using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace PrintServer.Core.Https;

/// <summary>The certificate that nginx shows (put there by <c>https-setup</c>): when it ends, so that a renewal that failed is seen before the browsers complain.</summary>
public sealed record HttpsCertificateStatus(string Subject, DateTimeOffset NotAfter, DateTimeOffset? NotBefore = null)
{
    public const int WarningDays = 14;

    /// <summary>How long before the end the warning starts: fourteen days, or a quarter of the life of a certificate that lives less than that (the renewal starts at a third, so the warning means that it did not work).</summary>
    public TimeSpan WarningWindow
    {
        get
        {
            var window = TimeSpan.FromDays(WarningDays);
            return NotBefore is { } start && NotAfter > start ? TimeSpan.FromTicks(Math.Min(window.Ticks, (NotAfter - start).Ticks / 4)) : window;
        }
    }

    public int DaysLeft(DateTimeOffset now) => (int)Math.Floor((NotAfter - now).TotalDays);

    public bool IsExpired(DateTimeOffset now) => NotAfter <= now;

    public bool EndsSoon(DateTimeOffset now) => NotAfter - now < WarningWindow;
}

public static class HttpsCertificate
{
    public const string ConfigurationKey = "Https:CertificatePath";

    /// <summary>Where <c>https-setup</c> puts the certificate on this system.</summary>
    public static string DefaultPath()
    {
        return Path.Combine(ConfigurationFolder(), "tls", "printserver.crt");
    }

    private static string ConfigurationFolder()
    {
        if (OperatingSystem.IsWindows())
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "PrintServer");
        }

        return OperatingSystem.IsMacOS() ? "/Library/Application Support/PrintServer" : "/etc/printserver";
    }

    /// <summary>The certificate in the file, or null when there is none (HTTPS is not set up) or the file cannot be read.</summary>
    public static HttpsCertificateStatus? Read(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            using var certificate = X509CertificateLoader.LoadCertificateFromFile(path);
            return new HttpsCertificateStatus(certificate.GetNameInfo(X509NameType.SimpleName, forIssuer: false), new DateTimeOffset(certificate.NotAfter.ToUniversalTime(), TimeSpan.Zero), new DateTimeOffset(certificate.NotBefore.ToUniversalTime(), TimeSpan.Zero));
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
