using System.Globalization;
using Microsoft.Extensions.Options;
using PrintServer.Backends.Common;
using PrintServer.Core.Printing;

namespace PrintServer.Backends.Ipp;

public sealed class IppBackend(HttpClient httpClient, IOptions<IppOptions> options, bool disposeHttpClient = false) : IPrinterBackend, IDisposable
{
    private const string Language = "en";
    private const int PrinterStateIdle = 3;
    private const int PrinterStateProcessing = 4;
    private const int OrientationPortrait = 3;
    private const int OrientationLandscape = 4;
    private const int JobStatePending = 3;
    private const int JobStatePendingHeld = 4;
    private const int JobStateProcessing = 5;
    private const int JobStateCompleted = 9;

    private static readonly PrinterState Unreachable = new(PrinterAvailability.Offline, PrinterIssues.Offline, DuplexSupport.Unknown);

    private readonly IppOptions _options = options.Value;
    private int _requestId;

    public async Task<IReadOnlyList<PrinterInfo>> ListPrintersAsync(CancellationToken ct)
    {
        var printers = new List<PrinterInfo>();
        for (var i = 0; i < _options.Printers.Count; i++)
        {
            var configured = _options.Printers[i];
            var state = await ReadStateAsync(configured, ct).ConfigureAwait(false);
            printers.Add(new PrinterInfo(configured.Name, i == 0, state.Availability, state.Issues, state.Duplex));
        }

        return printers;
    }

    public async Task<PrintResult> PrintAsync(PrintRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        var printer = FindPrinter(request.PrinterName);
        if (printer is null)
        {
            return PrintResult.Failure($"Unknown printer '{request.PrinterName}'.");
        }

        if (request.Copies < 1)
        {
            return PrintResult.Failure("Copies must be at least 1.");
        }

        var fullPath = Path.GetFullPath(request.FilePath);
        if (!File.Exists(fullPath))
        {
            return PrintResult.Failure($"File '{request.FilePath}' does not exist.");
        }

        try
        {
            var printerUri = IppUri.ToIpp(printer.Uri);
            var jobName = string.IsNullOrWhiteSpace(request.JobName) ? Path.GetFileName(fullPath) : request.JobName;
            var header = IppRequestBuilder.Build(
                IppOperations.PrintJob,
                NextRequestId(),
                [
                    .. OperationAttributes(printerUri),
                    IppAttribute.NameWithoutLanguage("job-name", jobName),
                    IppAttribute.MimeMediaType("document-format", _options.DocumentFormat ?? IppDocumentFormats.ForFile(fullPath)),
                ],
                JobAttributes(request));

            var httpUri = IppUri.ToHttp(printer.Uri);
            var response = await SendAsync(httpUri, header, File.OpenRead(fullPath), ct).ConfigureAwait(false);
            if (!response.IsSuccess)
            {
                return PrintResult.Failure($"IPP Print-Job failed: {IppStatus.Describe(response.StatusCode)}");
            }

            var jobId = response.FindGroup(IppTags.JobAttributes)?.GetInt32("job-id");
            return jobId is null
                ? PrintResult.Failure("The printer accepted the job but returned no job-id.")
                : PrintResult.Success(BackendJobId.Format(jobId.Value, printer.Name));
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or InvalidOperationException or IOException)
        {
            return PrintResult.Failure($"IPP request to '{printer.Name}' failed: {ex.Message}");
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            return PrintResult.Failure($"IPP request to '{printer.Name}' timed out: {ex.Message}");
        }
    }

    public async Task<JobStatus> GetJobStatusAsync(string backendJobId, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(backendJobId);

        if (!BackendJobId.TryParse(backendJobId, out var jobId, out var printerName))
        {
            throw new ArgumentException($"'{backendJobId}' is not an IPP job id.", nameof(backendJobId));
        }

        var printer = FindPrinter(printerName)
            ?? throw new InvalidOperationException($"Printer '{printerName}' is not configured.");

        var header = IppRequestBuilder.Build(
            IppOperations.GetJobAttributes,
            NextRequestId(),
            [
                .. OperationAttributes(IppUri.ToIpp(printer.Uri)),
                IppAttribute.Integer("job-id", jobId),
                IppAttribute.Keywords("requested-attributes", "job-state"),
            ]);

        var response = await SendOrThrowAsync(printer, header, ct).ConfigureAwait(false);
        if (response.StatusCode == IppStatus.ClientErrorNotFound)
        {
            return JobStatus.Completed;
        }

        if (!response.IsSuccess)
        {
            throw new InvalidOperationException($"IPP Get-Job-Attributes failed: {IppStatus.Describe(response.StatusCode)}");
        }

        var state = response.FindGroup(IppTags.JobAttributes)?.GetInt32("job-state")
            ?? throw new InvalidOperationException("The printer returned no job-state.");

        return state switch
        {
            JobStatePending or JobStatePendingHeld => JobStatus.Queued,
            JobStateProcessing => JobStatus.Printing,
            JobStateCompleted => JobStatus.Completed,
            _ => JobStatus.Error,
        };
    }

    public async Task<bool> CancelJobAsync(string backendJobId, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(backendJobId);

        if (!BackendJobId.TryParse(backendJobId, out var jobId, out var printerName))
        {
            throw new ArgumentException($"'{backendJobId}' is not an IPP job id.", nameof(backendJobId));
        }

        var printer = FindPrinter(printerName)
            ?? throw new InvalidOperationException($"Printer '{printerName}' is not configured.");

        var header = IppRequestBuilder.Build(
            IppOperations.CancelJob,
            NextRequestId(),
            [
                .. OperationAttributes(IppUri.ToIpp(printer.Uri)),
                IppAttribute.Integer("job-id", jobId),
            ]);

        var response = await SendOrThrowAsync(printer, header, ct).ConfigureAwait(false);
        if (response.IsSuccess
            || response.StatusCode is IppStatus.ClientErrorNotFound or IppStatus.ClientErrorGone or IppStatus.ClientErrorNotPossible)
        {
            return true;
        }

        throw new InvalidOperationException($"IPP Cancel-Job failed: {IppStatus.Describe(response.StatusCode)}");
    }

    public void Dispose()
    {
        if (disposeHttpClient)
        {
            httpClient.Dispose();
        }
    }

    private static List<IppAttribute> JobAttributes(PrintRequest request)
    {
        var attributes = new List<IppAttribute> { IppAttribute.Integer("copies", request.Copies) };
        switch (request.Orientation)
        {
            case PageOrientation.Portrait:
                attributes.Add(IppAttribute.Enum("orientation-requested", OrientationPortrait));
                break;
            case PageOrientation.Landscape:
                attributes.Add(IppAttribute.Enum("orientation-requested", OrientationLandscape));
                break;
        }

        var sides = request.Duplex switch
        {
            DuplexMode.OneSided => "one-sided",
            DuplexMode.TwoSidedLongEdge => "two-sided-long-edge",
            DuplexMode.TwoSidedShortEdge => "two-sided-short-edge",
            _ => null,
        };
        if (sides is not null)
        {
            attributes.Add(IppAttribute.Keywords("sides", sides));
        }

        if (request.Copies > 1)
        {
            attributes.Add(IppAttribute.Keywords(
                "multiple-document-handling",
                request.Collate ? "separate-documents-collated-copies" : "separate-documents-uncollated-copies"));
        }

        return attributes;
    }

    private List<IppAttribute> OperationAttributes(string printerUri) =>
    [
        IppAttribute.Charset("attributes-charset", "utf-8"),
        IppAttribute.NaturalLanguage("attributes-natural-language", Language),
        IppAttribute.Uri("printer-uri", printerUri),
        IppAttribute.NameWithoutLanguage("requesting-user-name", _options.UserName),
    ];

    private IppPrinterOptions? FindPrinter(string name) =>
        _options.Printers.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

    private int NextRequestId() => Interlocked.Increment(ref _requestId);

    private async Task<PrinterState> ReadStateAsync(IppPrinterOptions printer, CancellationToken ct)
    {
        try
        {
            var header = IppRequestBuilder.Build(
                IppOperations.GetPrinterAttributes,
                NextRequestId(),
                [
                    .. OperationAttributes(IppUri.ToIpp(printer.Uri)),
                    IppAttribute.Keywords("requested-attributes", "printer-state", "printer-is-accepting-jobs", "printer-state-reasons", "sides-supported"),
                ]);

            var response = await SendAsync(IppUri.ToHttp(printer.Uri), header, document: null, ct).ConfigureAwait(false);
            if (!response.IsSuccess)
            {
                return Unreachable;
            }

            var group = response.FindGroup(IppTags.PrinterAttributes);
            var issues = PrinterStateReasons.ToIssues(group?.GetStrings("printer-state-reasons") ?? []);
            var duplex = DuplexOf(group?.GetStrings("sides-supported"));
            if (group?.GetBoolean("printer-is-accepting-jobs") == false)
            {
                return new PrinterState(PrinterAvailability.Offline, issues, duplex);
            }

            var availability = group?.GetInt32("printer-state") switch
            {
                PrinterStateIdle => PrinterAvailability.Ready,
                PrinterStateProcessing => PrinterAvailability.Busy,
                _ => PrinterAvailability.Offline,
            };
            return new PrinterState(availability, issues, duplex);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or InvalidOperationException)
        {
            return Unreachable;
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return Unreachable;
        }
    }

    private static DuplexSupport DuplexOf(IReadOnlyList<string>? sides)
    {
        if (sides is null || sides.Count == 0)
        {
            return DuplexSupport.Unknown;
        }

        return sides.Any(side => side.StartsWith("two-sided", StringComparison.OrdinalIgnoreCase))
            ? DuplexSupport.Supported
            : DuplexSupport.NotSupported;
    }

    private sealed record PrinterState(PrinterAvailability Availability, PrinterIssues Issues, DuplexSupport Duplex);

    private async Task<IppResponse> SendOrThrowAsync(IppPrinterOptions printer, byte[] header, CancellationToken ct)
    {
        try
        {
            return await SendAsync(IppUri.ToHttp(printer.Uri), header, document: null, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidDataException)
        {
            throw new InvalidOperationException($"IPP request to '{printer.Name}' failed: {ex.Message}", ex);
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new InvalidOperationException($"IPP request to '{printer.Name}' timed out.", ex);
        }
    }

    private async Task<IppResponse> SendAsync(Uri httpUri, byte[] header, Stream? document, CancellationToken ct)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, httpUri)
        {
            Content = new IppRequestContent(header, document),
        };

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(_options.RequestTimeout);

        using var httpResponse = await httpClient.SendAsync(message, timeout.Token).ConfigureAwait(false);
        if (!httpResponse.IsSuccessStatusCode)
        {
            throw new HttpRequestException(
                string.Create(CultureInfo.InvariantCulture, $"HTTP {(int)httpResponse.StatusCode} from the printer."));
        }

        var body = await httpResponse.Content.ReadAsByteArrayAsync(timeout.Token).ConfigureAwait(false);
        return IppResponse.Parse(body);
    }
}
