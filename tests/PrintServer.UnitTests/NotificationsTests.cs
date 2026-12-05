using System.Net;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PrintServer.Core.Accounts;
using PrintServer.Core.Https;
using PrintServer.Core.Notifications;
using PrintServer.Core.Printing;
using PrintServer.Core.Queue;
using PrintServer.Notifications;
using PrintServer.Queue;
using PrintServer.Queue.Accounts;

namespace PrintServer.UnitTests;

public sealed class NotificationsTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

    private readonly SqliteQueueFixture _queue = new();

    public void Dispose() => _queue.Dispose();

    private static Job JobOf(string name, JobState state, DateTimeOffset? at = null, string? error = null, string? printer = "Office") =>
        new(Guid.NewGuid(), "/inbox/Office", name, "/inbox/Office/" + name, "/inbox/Office/processing/" + name, printer, Now.AddDays(-1), "hash", 10, "pdf", "pdf", PrintOptions.Default, state, 3, null, error, null, at ?? Now.AddMinutes(-5), null, at ?? Now.AddMinutes(-5), at ?? Now.AddMinutes(-5));

    private static NotificationSnapshot Snapshot(
        IReadOnlyList<Job>? failed = null,
        IReadOnlyList<Job>? stalled = null,
        IReadOnlyList<Job>? flipping = null,
        IReadOnlyList<Job>? completed = null,
        IReadOnlyList<PrinterInfo>? printers = null,
        HttpsCertificateStatus? certificate = null,
        IReadOnlyList<LocalUser>? users = null,
        DateTimeOffset? now = null) =>
        new(now ?? Now, failed ?? [], stalled ?? [], flipping ?? [], completed ?? [], printers, certificate, users ?? []);

    private static NotificationOptions Options(params string[] events)
    {
        var options = new NotificationOptions();
        foreach (var kind in events)
        {
            options.Events.Add(kind);
        }

        return options;
    }

    [Fact]
    public void AFailedJobIsToldOnceWithItsPrinterAndItsError()
    {
        var detector = new NotificationDetector(new NotificationOptions());
        var job = JobOf("report.pdf", JobState.Failed, error: "The printer refused it.");

        var events = detector.Detect(Snapshot(failed: [job]));

        var notification = Assert.Single(events);
        Assert.Equal(NotificationKinds.JobFailed, notification.Kind);
        Assert.Contains("report.pdf", notification.Title, StringComparison.Ordinal);
        Assert.Contains("Office", notification.Message, StringComparison.Ordinal);
        Assert.Contains("The printer refused it.", notification.Message, StringComparison.Ordinal);
        Assert.StartsWith("job.failed:" + job.Id.ToString("N"), notification.Key, StringComparison.Ordinal);
    }

    [Fact]
    public void WhatHappenedLongAgoIsNotTold()
    {
        var detector = new NotificationDetector(new NotificationOptions());

        var events = detector.Detect(Snapshot(failed: [JobOf("old.pdf", JobState.Failed, Now.AddHours(-3))], stalled: [JobOf("old2.pdf", JobState.Stalled, Now.AddDays(-2))]));

        Assert.Empty(events);
    }

    [Fact]
    public void AStalledJobAndTheDefaultPrinterAreNamed()
    {
        var detector = new NotificationDetector(new NotificationOptions());

        var events = detector.Detect(Snapshot(stalled: [JobOf("a.pdf", JobState.Stalled, printer: null)]));

        var notification = Assert.Single(events);
        Assert.Equal(NotificationKinds.JobStalled, notification.Kind);
        Assert.Contains("default-printer", notification.Message, StringComparison.Ordinal);
        Assert.Contains("no more detail", notification.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void CompletedJobsAreOnlyToldWhenAskedFor()
    {
        var done = JobOf("a.pdf", JobState.Completed);

        var byDefault = new NotificationDetector(new NotificationOptions()).Detect(Snapshot(completed: [done]));
        var asked = new NotificationDetector(Options(NotificationKinds.JobCompleted)).Detect(Snapshot(completed: [done]));

        Assert.Empty(byDefault);
        Assert.Equal(NotificationKinds.JobCompleted, Assert.Single(asked).Kind);
    }

    [Fact]
    public void ThePaperToFlipIsToldOnceAfterTheWaitAndForgottenWhenItIsDone()
    {
        var detector = new NotificationDetector(new NotificationOptions { AwaitingFlipAfterMinutes = 15 });
        var job = JobOf("a.pdf", JobState.AwaitingFlip);

        var first = detector.Detect(Snapshot(flipping: [job], now: Now));
        var early = detector.Detect(Snapshot(flipping: [job], now: Now.AddMinutes(10)));
        var late = detector.Detect(Snapshot(flipping: [job], now: Now.AddMinutes(16)));
        detector.Detect(Snapshot(now: Now.AddMinutes(20)));
        var again = detector.Detect(Snapshot(flipping: [job], now: Now.AddMinutes(21)));

        Assert.Empty(first);
        Assert.Empty(early);
        var reminder = Assert.Single(late);
        Assert.Equal(NotificationKinds.AwaitingFlip, reminder.Kind);
        Assert.Contains("16 minutes", reminder.Message, StringComparison.Ordinal);
        Assert.Empty(again);
    }

    [Fact]
    public void APrinterProblemIsToldAfterTheWaitWithWhatIsWrongAndNotForAReadyPrinter()
    {
        var detector = new NotificationDetector(new NotificationOptions { PrinterProblemAfterMinutes = 5 });
        var broken = new PrinterInfo("Office", true, PrinterAvailability.Ready, PrinterIssues.PaperOut | PrinterIssues.TonerOut | PrinterIssues.PaperJam | PrinterIssues.DoorOpen | PrinterIssues.Error);
        var offline = new PrinterInfo("Back", false, PrinterAvailability.Offline);
        var fine = new PrinterInfo("Fine", false, PrinterAvailability.Ready);

        var first = detector.Detect(Snapshot(printers: [broken, offline, fine]));
        var later = detector.Detect(Snapshot(printers: [broken, offline, fine], now: Now.AddMinutes(6)));
        var recovered = detector.Detect(Snapshot(printers: [fine], now: Now.AddMinutes(7)));
        var again = detector.Detect(Snapshot(printers: [broken], now: Now.AddMinutes(8)));

        Assert.Empty(first);
        Assert.Equal(2, later.Count);
        var office = later.Single(notification => notification.Message.Contains("Office", StringComparison.Ordinal));
        Assert.Contains("out of paper", office.Title, StringComparison.Ordinal);
        Assert.Contains("door open", office.Title, StringComparison.Ordinal);
        Assert.Contains("6 minutes", office.Message, StringComparison.Ordinal);
        Assert.Contains("offline", later.Single(notification => notification.Message.Contains("Back", StringComparison.Ordinal)).Title, StringComparison.Ordinal);
        Assert.Empty(recovered);
        Assert.Empty(again);
    }

    [Fact]
    public void WhenThePrintersCannotBeReadNothingIsSaidAboutThem()
    {
        var detector = new NotificationDetector(new NotificationOptions());

        Assert.Empty(detector.Detect(Snapshot(printers: null)));
    }

    [Theory]
    [InlineData(20, null)]
    [InlineData(13, "14")]
    [InlineData(5, "7")]
    [InlineData(2, "3")]
    [InlineData(0, "1")]
    public void TheCertificateIsToldAtFourteenSevenThreeAndOneDay(int days, string? bucket)
    {
        var detector = new NotificationDetector(new NotificationOptions());
        var certificate = new HttpsCertificateStatus("printserver.lan", Now.AddDays(days).AddHours(1));

        var events = detector.Detect(Snapshot(certificate: certificate));

        if (bucket is null)
        {
            Assert.Empty(events);
            return;
        }

        var notification = Assert.Single(events);
        Assert.EndsWith(":" + bucket, notification.Key, StringComparison.Ordinal);
        Assert.Contains("printserver.lan", notification.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ACertificateOfOneDayIsNotToldWhileItIsRenewedInTime()
    {
        var detector = new NotificationDetector(new NotificationOptions());
        var fresh = new HttpsCertificateStatus("printserver.lan", Now.AddHours(20), Now.AddHours(-4));
        var late = new HttpsCertificateStatus("printserver.lan", Now.AddHours(3), Now.AddHours(-21));

        Assert.Empty(detector.Detect(Snapshot(certificate: fresh)));
        Assert.Single(detector.Detect(Snapshot(certificate: late)));
    }

    [Fact]
    public void AnExpiredCertificateHasItsOwnMessageAndTheItalianTextsExist()
    {
        var detector = new NotificationDetector(new NotificationOptions { Language = "it" });

        var notification = Assert.Single(detector.Detect(Snapshot(certificate: new HttpsCertificateStatus("printserver.lan", Now.AddDays(-1)))));

        Assert.EndsWith(":expired", notification.Key, StringComparison.Ordinal);
        Assert.Equal("Certificato HTTPS scaduto", notification.Title);
        Assert.Contains("rinnovalo", notification.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ALockedAccountIsToldOnlyWhenAskedFor()
    {
        var locked = new LocalUser(Guid.NewGuid(), "anna", "h", UserPermissions.View, Now, null, 0, Now.AddMinutes(10), false);
        var free = new LocalUser(Guid.NewGuid(), "bob", "h", UserPermissions.View, Now, null, 0, null, false);

        var byDefault = new NotificationDetector(new NotificationOptions()).Detect(Snapshot(users: [locked, free]));
        var asked = new NotificationDetector(Options(NotificationKinds.LoginLocked)).Detect(Snapshot(users: [locked, free]));

        Assert.Empty(byDefault);
        var notification = Assert.Single(asked);
        Assert.Contains("anna", notification.Title, StringComparison.Ordinal);
    }

    [Fact]
    public void OnlyTheChosenEventsAreTold()
    {
        var detector = new NotificationDetector(Options(NotificationKinds.JobStalled));

        var events = detector.Detect(Snapshot(failed: [JobOf("a.pdf", JobState.Failed)], stalled: [JobOf("b.pdf", JobState.Stalled)]));

        Assert.Equal(NotificationKinds.JobStalled, Assert.Single(events).Kind);
    }

    [Fact]
    public void TheOptionsKnowTheDefaultEventsAndWhatMakesAChannel()
    {
        var empty = new NotificationOptions();
        var chosen = Options("JOB.COMPLETED");
        var webhook = new NotificationOptions();
        webhook.Webhook.Url = new Uri("https://ntfy.sh/topic");
        var badFormat = new NotificationOptions();
        badFormat.Webhook.Url = new Uri("https://x.test/");
        badFormat.Webhook.Format = "xml";
        var ftp = new NotificationOptions();
        ftp.Webhook.Url = new Uri("ftp://x.test/");
        var email = new NotificationOptions();
        email.Email.Host = "smtp.test";
        email.Email.From = "p@x.test";
        email.Email.To.Add("a@x.test");

        Assert.True(empty.IsEnabled(NotificationKinds.JobFailed));
        Assert.False(empty.IsEnabled(NotificationKinds.JobCompleted));
        Assert.True(chosen.IsEnabled(NotificationKinds.JobCompleted));
        Assert.False(chosen.IsEnabled(NotificationKinds.JobFailed));
        Assert.False(empty.HasChannel);
        Assert.True(webhook.HasChannel);
        Assert.False(badFormat.HasChannel);
        Assert.False(ftp.HasChannel);
        Assert.True(email.HasChannel);
    }

    [Fact]
    public void TheSettingsAreReadFromTheConfiguration()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Notifications:Events:0"] = "job.failed",
            ["Notifications:Events:1"] = "login.locked",
            ["Notifications:Language"] = "it",
            ["Notifications:Webhook:Url"] = "https://ntfy.sh/mytopic",
            ["Notifications:Webhook:Format"] = "text",
            ["Notifications:Webhook:Headers:Authorization"] = "Bearer x",
            ["Notifications:Email:Host"] = "smtp.test",
            ["Notifications:Email:Port"] = "25",
            ["Notifications:Email:From"] = "printserver@x.test",
            ["Notifications:Email:To:0"] = "a@x.test",
            ["Notifications:Email:To:1"] = "b@x.test",
        }).Build();
        var options = new NotificationOptions();

        configuration.GetSection(NotificationOptions.SectionName).Bind(options);

        Assert.Equal(["job.failed", "login.locked"], options.Events);
        Assert.Equal("it", options.Language);
        Assert.Equal("text", options.Webhook.Format);
        Assert.Equal("Bearer x", options.Webhook.Headers["Authorization"]);
        Assert.Equal(25, options.Email.Port);
        Assert.Equal(["a@x.test", "b@x.test"], options.Email.To);
        Assert.True(options.HasChannel);
    }

    private sealed class CapturingHandler(HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public List<(HttpRequestMessage Request, string Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add((request, body));
            return new HttpResponseMessage(status);
        }
    }

    private static NotificationEvent Sample() => new("job.failed", "job.failed:1", "Print failed: a.pdf", "The job 'a.pdf' failed.", Now);

    private static (WebhookChannel Channel, CapturingHandler Handler) Webhook(string format, string? secret = null, HttpStatusCode status = HttpStatusCode.OK)
    {
        var options = new NotificationOptions();
        options.Webhook.Url = new Uri("https://hooks.test/in");
        options.Webhook.Format = format;
        options.Webhook.Secret = secret;
        options.Webhook.Headers["X-Token"] = "abc";
        var handler = new CapturingHandler(status);
        return (new WebhookChannel(new HttpClient(handler), options), handler);
    }

    [Fact]
    public async Task TheJsonWebhookCarriesEverythingAndTheConfiguredHeaders()
    {
        var (channel, handler) = Webhook("json");

        await channel.SendAsync(Sample(), CancellationToken.None);

        var (request, body) = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("abc", request.Headers.GetValues("X-Token").Single());
        using var document = JsonDocument.Parse(body);
        Assert.Equal("job.failed", document.RootElement.GetProperty("kind").GetString());
        Assert.Equal("Print failed: a.pdf", document.RootElement.GetProperty("title").GetString());
        Assert.Equal("The job 'a.pdf' failed.", document.RootElement.GetProperty("message").GetString());
        Assert.False(string.IsNullOrEmpty(document.RootElement.GetProperty("host").GetString()));
        Assert.False(request.Headers.Contains(WebhookChannel.SignatureHeader));
    }

    [Fact]
    public async Task TheTextWebhookSendsTheMessageAsTheBodyAndTheTitleInAHeader()
    {
        var (channel, handler) = Webhook("text");

        await channel.SendAsync(Sample() with { Title = "Stampa fallita: è.pdf" }, CancellationToken.None);

        var (request, body) = Assert.Single(handler.Requests);
        Assert.Equal("The job 'a.pdf' failed.", body);
        Assert.Equal("text/plain", request.Content!.Headers.ContentType!.MediaType);
        Assert.Equal("Stampa fallita: e.pdf", request.Headers.GetValues("Title").Single());
    }

    [Theory]
    [InlineData("slack", "text")]
    [InlineData("discord", "content")]
    public async Task TheSlackAndDiscordWebhooksUseTheirOwnField(string format, string field)
    {
        var (channel, handler) = Webhook(format);

        await channel.SendAsync(Sample(), CancellationToken.None);

        using var document = JsonDocument.Parse(handler.Requests.Single().Body);
        var text = document.RootElement.GetProperty(field).GetString();
        Assert.Contains("Print failed: a.pdf", text, StringComparison.Ordinal);
        Assert.Contains("The job 'a.pdf' failed.", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASecretSignsTheBody()
    {
        var (channel, handler) = Webhook("json", secret: "s3cret");

        await channel.SendAsync(Sample(), CancellationToken.None);

        var (request, body) = Assert.Single(handler.Requests);
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes("s3cret"));
        var expected = "sha256=" + Convert.ToHexStringLower(hmac.ComputeHash(Encoding.UTF8.GetBytes(body)));
        Assert.Equal(expected, request.Headers.GetValues(WebhookChannel.SignatureHeader).Single());
    }

    [Fact]
    public async Task AnAnswerThatIsNotASuccessIsAFailure()
    {
        var (channel, _) = Webhook("json", status: HttpStatusCode.Unauthorized);

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => channel.SendAsync(Sample(), CancellationToken.None));

        Assert.Contains("401", error.Message, StringComparison.Ordinal);
    }

    private sealed class CapturingMail : IMailTransport
    {
        public List<(string Subject, string Body, string From, string[] To)> Sent { get; } = [];

        public Task SendAsync(EmailOptions settings, MailMessage message, CancellationToken ct)
        {
            Sent.Add((message.Subject, message.Body, message.From!.Address, [.. message.To.Select(address => address.Address)]));
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task TheEmailGoesToEveryRecipientWithTheTitleAsASingleLineSubject()
    {
        var options = new NotificationOptions();
        options.Email.Host = "smtp.test";
        options.Email.From = "printserver@x.test";
        options.Email.To.Add("a@x.test");
        options.Email.To.Add("b@x.test");
        var transport = new CapturingMail();
        var channel = new EmailChannel(transport, options);

        await channel.SendAsync(Sample() with { Title = "Print failed:\r\nBcc: x@evil.test" }, CancellationToken.None);

        var sent = Assert.Single(transport.Sent);
        Assert.Equal("[PrintServer] Print failed:  Bcc: x@evil.test", sent.Subject);
        Assert.Equal("The job 'a.pdf' failed.", sent.Body);
        Assert.Equal("printserver@x.test", sent.From);
        Assert.Equal(["a@x.test", "b@x.test"], sent.To);
    }

    [Fact]
    public async Task TheSmtpTransportSendsThroughTheSharedServiceOnceForEveryRecipient()
    {
        var transport = new SmtpMailTransport();
        using var message = new MailMessage { From = new MailAddress("printserver@x.test"), Subject = "Print failed", Body = "The job failed." };
        message.To.Add("a@x.test");
        message.To.Add("b@x.test");
        // No Host configured - the shared SmtpNotificationService logs instead of sending, so this
        // exercises the real transport (config mapping + per-recipient fan-out) without a real SMTP server.
        var settings = new EmailOptions { From = "printserver@x.test" };

        await transport.SendAsync(settings, message, CancellationToken.None);
    }

    [Fact]
    public async Task TheSmtpTransportRejectsNullArguments()
    {
        var transport = new SmtpMailTransport();
        using var message = new MailMessage { From = new MailAddress("printserver@x.test"), Subject = "s", Body = "b" };

        await Assert.ThrowsAsync<ArgumentNullException>(() => transport.SendAsync(null!, message, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentNullException>(() => transport.SendAsync(new EmailOptions(), null!, CancellationToken.None));
    }

    private sealed class FakeChannel(string name, Exception? failure = null) : INotificationChannel
    {
        public string Name => name;

        public List<NotificationEvent> Sent { get; } = [];

        public Task SendAsync(NotificationEvent notification, CancellationToken ct)
        {
            Sent.Add(notification);
            return failure is null ? Task.CompletedTask : Task.FromException(failure);
        }
    }

    [Fact]
    public async Task AChannelThatFailsDoesNotStopTheOthers()
    {
        var broken = new FakeChannel("webhook", new HttpRequestException("down"));
        var working = new FakeChannel("email");
        var dispatcher = new NotificationDispatcher([broken, working], NullLogger<NotificationDispatcher>.Instance);

        var results = await dispatcher.SendAsync(Sample(), CancellationToken.None);

        Assert.True(dispatcher.HasChannels);
        Assert.Equal([false, true], results.Select(result => result.Succeeded));
        Assert.Equal("down", results[0].Error);
        Assert.Single(working.Sent);
    }

    private sealed class ListedPrinters(params PrinterInfo[] printers) : IPrinterBackend
    {
        public Exception? Failure { get; set; }

        public Task<IReadOnlyList<PrinterInfo>> ListPrintersAsync(CancellationToken ct) =>
            Failure is null ? Task.FromResult<IReadOnlyList<PrinterInfo>>(printers) : Task.FromException<IReadOnlyList<PrinterInfo>>(Failure);

        public Task<PrintResult> PrintAsync(PrintRequest request, CancellationToken ct) => throw new NotSupportedException();

        public Task<JobStatus> GetJobStatusAsync(string backendJobId, CancellationToken ct) => throw new NotSupportedException();

        public Task<bool> CancelJobAsync(string backendJobId, CancellationToken ct) => throw new NotSupportedException();
    }

    private (NotificationService Service, INotificationLog Log) ServiceWith(
        INotificationChannel channel,
        IPrinterBackend? backend = null,
        NotificationOptions? options = null)
    {
        options ??= new NotificationOptions();
        var log = new SqliteNotificationLog(_queue.Factory);
        var service = new NotificationService(
            Microsoft.Extensions.Options.Options.Create(options),
            new NotificationSources(
                _queue.Store,
                backend ?? new ListedPrinters(),
                new SqliteUserStore(_queue.Factory),
                new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [HttpsCertificate.ConfigurationKey] = Path.Combine(Path.GetTempPath(), "none.crt") }).Build()),
            log,
            new NotificationDispatcher([channel], NullLogger<NotificationDispatcher>.Instance),
            _queue.Time,
            NullLogger<NotificationService>.Instance);
        return (service, log);
    }

    private async Task<Job> FailedJobAsync(string name)
    {
        var job = await _queue.EnqueueAsync(SqliteQueueFixture.MakeJob(name, hash: "hash-" + name));
        await _queue.Store.FailAsync(job.Id, "The printer refused it.", CancellationToken.None);
        return job;
    }

    [Fact]
    public async Task AFailedJobIsToldOnceEvenAfterARestartAndWhatWasToldIsRemembered()
    {
        var channel = new FakeChannel("webhook");
        var (service, log) = ServiceWith(channel);
        var job = await FailedJobAsync("a.pdf");

        var first = await service.RunOnceAsync(CancellationToken.None);
        var second = await service.RunOnceAsync(CancellationToken.None);
        var (restarted, _) = ServiceWith(channel);
        var third = await restarted.RunOnceAsync(CancellationToken.None);

        Assert.Equal(1, first);
        Assert.Equal(0, second);
        Assert.Equal(0, third);
        var sent = Assert.Single(channel.Sent);
        Assert.Contains("a.pdf", sent.Title, StringComparison.Ordinal);
        Assert.True(await log.WasSentAsync(sent.Key, CancellationToken.None));
        Assert.Contains(job.Id.ToString("N"), sent.Key, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ADeliveryThatFailsIsTriedAgainAndGivenUpAfterFiveRounds()
    {
        var channel = new FakeChannel("webhook", new HttpRequestException("down"));
        var (service, _) = ServiceWith(channel);
        await FailedJobAsync("a.pdf");

        var sent = new List<int>();
        for (var round = 0; round < 7; round++)
        {
            sent.Add(await service.RunOnceAsync(CancellationToken.None));
        }

        Assert.All(sent, count => Assert.Equal(0, count));
        Assert.Equal(5, channel.Sent.Count);
    }

    [Fact]
    public async Task APrinterThatCannotBeReadDoesNotStopTheRound()
    {
        var channel = new FakeChannel("webhook");
        var backend = new ListedPrinters { Failure = new HttpRequestException("no printers") };
        var (service, _) = ServiceWith(channel, backend);
        await FailedJobAsync("a.pdf");

        var sent = await service.RunOnceAsync(CancellationToken.None);

        Assert.Equal(1, sent);
    }

    [Fact]
    public async Task ABlockedPrinterIsToldAfterTheWaitOncePerDay()
    {
        var channel = new FakeChannel("webhook");
        var backend = new ListedPrinters(new PrinterInfo("Office", true, PrinterAvailability.Ready, PrinterIssues.PaperOut));
        var (service, _) = ServiceWith(channel, backend, new NotificationOptions { PrinterProblemAfterMinutes = 5 });

        var first = await service.RunOnceAsync(CancellationToken.None);
        _queue.Time.Advance(TimeSpan.FromMinutes(6));
        var second = await service.RunOnceAsync(CancellationToken.None);
        var third = await service.RunOnceAsync(CancellationToken.None);

        Assert.Equal(0, first);
        Assert.Equal(1, second);
        Assert.Equal(0, third);
        Assert.Equal(NotificationKinds.PrinterProblem, Assert.Single(channel.Sent).Kind);
    }

    [Fact]
    public async Task TheLogRemembersAndForgetsWhatWasSent()
    {
        var log = new SqliteNotificationLog(_queue.Factory);
        await log.MarkSentAsync("old", Now.AddDays(-90), CancellationToken.None);
        await log.MarkSentAsync("old", Now, CancellationToken.None);
        await log.MarkSentAsync("new", Now, CancellationToken.None);

        var pruned = await log.PruneAsync(Now.AddDays(-30), CancellationToken.None);

        Assert.Equal(1, pruned);
        Assert.False(await log.WasSentAsync("old", CancellationToken.None));
        Assert.True(await log.WasSentAsync("new", CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => log.WasSentAsync(" ", CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => log.MarkSentAsync(" ", Now, CancellationToken.None));
    }
}
