using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PrintServer.Core.Https;
using PrintServer.WebUi;

namespace PrintServer.UnitTests;

public sealed class HttpsCertificateTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"printserver-cert-{Guid.NewGuid():N}");
    private readonly List<WebApplicationFactory<Program>> _factories = [];

    public HttpsCertificateTests() => Directory.CreateDirectory(Path.Combine(_directory, "inbox"));

    public void Dispose()
    {
        foreach (var factory in _factories)
        {
            factory.Dispose();
        }

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_directory, recursive: true);
    }

    private string WriteCertificate(string name, DateTimeOffset notAfter)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=printserver.lan", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(notAfter.AddDays(-90), notAfter);
        var path = Path.Combine(_directory, name);
        File.WriteAllText(path, certificate.ExportCertificatePem());
        return path;
    }

    private static readonly DateTimeOffset Now = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void TheCertificateFileGivesTheNameAndTheEnd()
    {
        var path = WriteCertificate("a.crt", Now.AddDays(30));

        var status = HttpsCertificate.Read(path)!;

        Assert.Equal("printserver.lan", status.Subject);
        Assert.Equal(Now.AddDays(30).ToUnixTimeSeconds(), status.NotAfter.ToUnixTimeSeconds());
        Assert.Equal(30, status.DaysLeft(Now));
        Assert.False(status.IsExpired(Now));
        Assert.False(status.EndsSoon(Now));
    }

    [Theory]
    [InlineData(23, false)]
    [InlineData(5, true)]
    [InlineData(1, true)]
    public void ACertificateOfOneDayWarnsOnlyInItsLastQuarter(int hoursLeft, bool soon)
    {
        var end = Now.AddHours(hoursLeft);
        var status = new HttpsCertificateStatus("x", end, end.AddDays(-1));

        Assert.Equal(TimeSpan.FromHours(6), status.WarningWindow);
        Assert.Equal(soon, status.EndsSoon(Now));
    }

    [Fact]
    public void ALongCertificateKeepsTheFourteenDaysWindow()
    {
        var status = new HttpsCertificateStatus("x", Now.AddDays(80), Now.AddDays(-10));

        Assert.Equal(TimeSpan.FromDays(14), status.WarningWindow);
    }

    [Fact]
    public void TheFileGivesTheStartToo()
    {
        var path = WriteCertificate("c.crt", Now.AddDays(30));

        var status = HttpsCertificate.Read(path)!;

        Assert.Equal(Now.AddDays(-60).ToUnixTimeSeconds(), status.NotBefore!.Value.ToUnixTimeSeconds());
    }

    [Theory]
    [InlineData(13, true, false)]
    [InlineData(14, false, false)]
    [InlineData(1, true, false)]
    [InlineData(-1, true, true)]
    public void TheWarningStartsLessThanFourteenDaysBeforeTheEnd(int days, bool soon, bool expired)
    {
        var status = new HttpsCertificateStatus("x", Now.AddDays(days));

        Assert.Equal(soon, status.EndsSoon(Now));
        Assert.Equal(expired, status.IsExpired(Now));
    }

    [Fact]
    public void WithoutAFileOrWithABrokenOneThereIsNoCertificate()
    {
        var broken = Path.Combine(_directory, "broken.crt");
        File.WriteAllText(broken, "not a certificate");

        Assert.Null(HttpsCertificate.Read(Path.Combine(_directory, "missing.crt")));
        Assert.Null(HttpsCertificate.Read(broken));
        Assert.EndsWith(Path.Combine("tls", "printserver.crt"), HttpsCertificate.DefaultPath(), StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(() => HttpsCertificate.Read(" "));
    }

    [Fact]
    public void TheMonitorReadsTheFileAgainOnlyAfterAMinute()
    {
        var path = WriteCertificate("m.crt", Now.AddDays(30));
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [HttpsCertificate.ConfigurationKey] = path }).Build();
        var time = new ManualTimeProvider(Now);
        var monitor = new HttpsCertificateMonitor(configuration, time);

        var first = monitor.Current();
        File.Delete(path);
        var cached = monitor.Current();
        time.Advance(TimeSpan.FromMinutes(2));
        var later = monitor.Current();

        Assert.NotNull(first);
        Assert.Same(first, cached);
        Assert.Null(later);
        Assert.Equal(time.GetUtcNow(), monitor.Now);
    }

    [Fact]
    public void WithoutASettingTheMonitorLooksWhereHttpsSetupPutsTheCertificate()
    {
        var monitor = new HttpsCertificateMonitor(new ConfigurationBuilder().Build(), TimeProvider.System);

        Assert.Equal(HttpsCertificate.Read(HttpsCertificate.DefaultPath()), monitor.Current());
    }

    private sealed class LoopbackFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, pipeline) =>
            {
                context.Connection.RemoteIpAddress = IPAddress.Loopback;
                return pipeline(context);
            });
            next(app);
        };
    }

    private async Task<string> PageAsync(string certificatePath, string url)
    {
        var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting(HttpsCertificate.ConfigurationKey, certificatePath);
            builder.UseSetting("Watcher:Path", Path.Combine(_directory, "inbox"));
            builder.UseSetting("Queue:DatabasePath", Path.Combine(_directory, "queue.db"));
            builder.ConfigureServices(services => services.AddSingleton<IStartupFilter>(new LoopbackFilter()));
        });
        _factories.Add(factory);
        using var client = factory.CreateClient();
        return await client.GetStringAsync(new Uri(url, UriKind.Relative));
    }

    [Fact]
    public async Task TheStatusPageShowsTheEndOfTheCertificateAndWarnsWhenItIsClose()
    {
        var valid = WriteCertificate("v.crt", DateTimeOffset.UtcNow.AddDays(60));
        var soon = WriteCertificate("s.crt", DateTimeOffset.UtcNow.AddDays(3));
        var expired = WriteCertificate("e.crt", DateTimeOffset.UtcNow.AddDays(-2));

        var okPage = await PageAsync(valid, "/");
        var italian = await PageAsync(valid, "/it");
        var soonPage = await PageAsync(soon, "/");
        var expiredPage = await PageAsync(expired, "/");
        var nothing = await PageAsync(Path.Combine(_directory, "none.crt"), "/");

        Assert.Contains("HTTPS certificate valid until", okPage, StringComparison.Ordinal);
        Assert.Contains("Certificato HTTPS valido fino al", italian, StringComparison.Ordinal);
        Assert.Contains("ends in", soonPage, StringComparison.Ordinal);
        Assert.Contains("renewal did not work", soonPage, StringComparison.Ordinal);
        Assert.Contains("HTTPS certificate expired on", expiredPage, StringComparison.Ordinal);
        Assert.DoesNotContain("HTTPS certificate", nothing, StringComparison.Ordinal);
    }
}
