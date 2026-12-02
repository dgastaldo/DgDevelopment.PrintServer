using PrintServer.Backends.Selection;
using PrintServer.Conversion;
using PrintServer.Notifications;
using PrintServer.Host;
using PrintServer.Queue;
using PrintServer.Watching;
using PrintServer.WebUi;

if (args.Length > 0 && CommandHost.Handles(args[0]))
{
    return await CommandHost.RunAsync(args).ConfigureAwait(false);
}

var builder = WebApplication.CreateBuilder(args);

MachineConfiguration.Add(
    builder.Configuration,
    MachineConfiguration.Resolve(Environment.GetEnvironmentVariable(MachineConfiguration.EnvironmentVariable), HostPlatformDetector.Current()));

builder.Services.AddWindowsService(options => options.ServiceName = "PrintServer");
builder.Services.AddSystemd();

builder.Services.AddPrinterBackend(builder.Configuration);
builder.Services.AddDocumentConversion(builder.Configuration);
builder.Services.AddJobQueue(builder.Configuration);
builder.Services.AddFolderWatcher(builder.Configuration);
builder.Services.AddNotifications(builder.Configuration);
builder.Services.AddWebUi(builder.Configuration);

var app = builder.Build();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapWebUi();

await app.RunAsync().ConfigureAwait(false);
return 0;
