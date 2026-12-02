using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PrintServer.Core.Accounts;
using PrintServer.Core.Notifications;
using PrintServer.Core.Printing;
using PrintServer.Core.Queue;
using PrintServer.Host;
using PrintServer.Notifications;
using PrintServer.Queue;
using PrintServer.Queue.Accounts;

namespace PrintServer.UnitTests;

public sealed class NotifyCommandTests : IAsyncDisposable
{
    private WebApplication? _server;
    private readonly List<string> _bodies = [];

    public async ValueTask DisposeAsync()
    {
        if (_server is not null)
        {
            await _server.DisposeAsync();
        }
    }

    private async Task<string> StartServerAsync(int status)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        _server = builder.Build();
        _server.MapPost("/hook", async (HttpRequest request) =>
        {
            using var reader = new StreamReader(request.Body);
            _bodies.Add(await reader.ReadToEndAsync());
            return Results.StatusCode(status);
        });
        await _server.StartAsync();
        return _server.Urls.First() + "/hook";
    }

    private static IConfiguration Configuration(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.ToDictionary(item => item.Key, item => (string?)item.Value)).Build();

    private static async Task<(int Code, string Output, string Error)> RunAsync(IConfiguration configuration, params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var code = await NotifyCommand.RunAsync(args, configuration, output, error, CancellationToken.None);
        return (code, output.ToString(), error.ToString());
    }

    [Fact]
    public async Task TheTestMessageReachesTheWebhookAndTheCommandSaysWhichEventsAreOn()
    {
        var url = await StartServerAsync(200);

        var (code, output, _) = await RunAsync(Configuration(("Notifications:Webhook:Url", url), ("Notifications:Language", "it")), "test");

        Assert.Equal(0, code);
        Assert.Contains("webhook: sent", output, StringComparison.Ordinal);
        Assert.Contains("Events on: job.failed, job.stalled, job.awaiting-flip, printer.problem, https.certificate", output, StringComparison.Ordinal);
        var body = Assert.Single(_bodies);
        Assert.Contains("Prova di PrintServer", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AWebhookThatRefusesMakesTheCommandFail()
    {
        var url = await StartServerAsync(500);

        var (code, output, _) = await RunAsync(Configuration(("Notifications:Webhook:Url", url)), "test");

        Assert.Equal(1, code);
        Assert.Contains("webhook: FAILED", output, StringComparison.Ordinal);
        Assert.Contains("500", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithoutAChannelOrWithTheWrongArgumentsTheCommandSaysWhatToDo()
    {
        var none = await RunAsync(Configuration(), "test");
        var wrong = await RunAsync(Configuration(), "send");
        var missing = await RunAsync(Configuration());

        Assert.Equal(1, none.Code);
        Assert.Contains("Notifications:Webhook:Url", none.Error, StringComparison.Ordinal);
        Assert.Equal(2, wrong.Code);
        Assert.Equal(2, missing.Code);
        Assert.Contains("notify test", wrong.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheHostKnowsTheCommandAndShowsItInTheHelp()
    {
        Assert.True(CommandHost.Handles("notify"));
        Assert.Contains("notify test", CommandHost.HelpText(), StringComparison.Ordinal);
        await Task.CompletedTask;
    }

    [Fact]
    public void TheServicesAreRegisteredAndOnlyTheConfiguredChannelsAreUsed()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddNotifications(Configuration(("Notifications:Email:Host", "smtp.test"), ("Notifications:Email:From", "p@x.test"), ("Notifications:Email:To:0", "a@x.test")));
        using var provider = services.BuildServiceProvider();

        var dispatcher = provider.GetRequiredService<NotificationDispatcher>();
        var channels = provider.GetServices<INotificationChannel>().Select(channel => channel.Name).ToList();

        Assert.True(dispatcher.HasChannels);
        Assert.Equal(["webhook", "email"], channels);
    }

    private sealed class NoPrinters : IPrinterBackend
    {
        public Task<IReadOnlyList<PrinterInfo>> ListPrintersAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<PrinterInfo>>([]);

        public Task<PrintResult> PrintAsync(PrintRequest request, CancellationToken ct) => throw new NotSupportedException();

        public Task<JobStatus> GetJobStatusAsync(string backendJobId, CancellationToken ct) => throw new NotSupportedException();

        public Task<bool> CancelJobAsync(string backendJobId, CancellationToken ct) => throw new NotSupportedException();
    }

    [Fact]
    public async Task TheServiceStartedByTheHostTellsAFailedJobToTheWebhook()
    {
        var url = await StartServerAsync(200);
        using var queue = new SqliteQueueFixture();
        var job = await queue.EnqueueAsync(SqliteQueueFixture.MakeJob("report.pdf"));
        await queue.Store.FailAsync(job.Id, "The printer refused it.", CancellationToken.None);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IJobStore>(queue.Store);
        services.AddSingleton<IPrinterBackend>(new NoPrinters());
        services.AddSingleton<IUserStore>(new SqliteUserStore(queue.Factory));
        services.AddSingleton<INotificationLog>(new SqliteNotificationLog(queue.Factory));
        services.AddSingleton<TimeProvider>(queue.Time);
        services.AddNotifications(Configuration(("Notifications:Webhook:Url", url), ("Notifications:Webhook:Format", "slack")));
        services.AddSingleton<IConfiguration>(Configuration(("Notifications:Webhook:Url", url), ("Notifications:Webhook:Format", "slack")));
        using var provider = services.BuildServiceProvider();
        var hosted = provider.GetServices<IHostedService>().OfType<NotificationHostedService>().Single();

        await hosted.StartAsync(CancellationToken.None);
        for (var wait = 0; wait < 50 && _bodies.Count == 0; wait++)
        {
            await Task.Delay(100);
        }

        await hosted.StopAsync(CancellationToken.None);
        var body = Assert.Single(_bodies);
        Assert.Contains("report.pdf", body, StringComparison.Ordinal);
        Assert.Contains("The printer refused it.", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithoutAChannelOrWithoutAQueueTheServiceDoesNothing()
    {
        var noChannel = new ServiceCollection();
        noChannel.AddLogging();
        noChannel.AddNotifications(Configuration());
        var noQueue = new ServiceCollection();
        noQueue.AddLogging();
        noQueue.AddNotifications(Configuration(("Notifications:Webhook:Url", "https://hooks.test/in")));
        using var first = noChannel.BuildServiceProvider();
        using var second = noQueue.BuildServiceProvider();

        foreach (var provider in new[] { first, second })
        {
            var hosted = provider.GetServices<IHostedService>().OfType<NotificationHostedService>().Single();
            await hosted.StartAsync(CancellationToken.None);
            await hosted.StopAsync(CancellationToken.None);
        }

        Assert.Empty(_bodies);
    }
}
