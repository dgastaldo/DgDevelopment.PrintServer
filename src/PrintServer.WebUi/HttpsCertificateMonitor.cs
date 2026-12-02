using Microsoft.Extensions.Configuration;
using PrintServer.Core.Https;

namespace PrintServer.WebUi;

/// <summary>Reads the HTTPS certificate now and then (not on every refresh of the page).</summary>
public sealed class HttpsCertificateMonitor(IConfiguration configuration, TimeProvider time)
{
    private static readonly TimeSpan CacheTime = TimeSpan.FromMinutes(1);

    private readonly string _path = string.IsNullOrWhiteSpace(configuration[HttpsCertificate.ConfigurationKey])
        ? HttpsCertificate.DefaultPath()
        : configuration[HttpsCertificate.ConfigurationKey]!;

    private readonly Lock _gate = new();
    private DateTimeOffset _readAt = DateTimeOffset.MinValue;
    private HttpsCertificateStatus? _current;

    public DateTimeOffset Now => time.GetUtcNow();

    public HttpsCertificateStatus? Current()
    {
        lock (_gate)
        {
            if (Now - _readAt >= CacheTime)
            {
                _current = HttpsCertificate.Read(_path);
                _readAt = Now;
            }

            return _current;
        }
    }
}
