using Microsoft.Extensions.Options;
using PrintServer.Core.Printing;
using PrintServer.Core.Queue;

namespace PrintServer.Queue;

public sealed record ManualDuplexStep(string? File, int Copies, string? Error, bool StartsFront);

public sealed class JobDocumentPreparer
{
    private readonly IDocumentConverter _converter;
    private readonly IDuplexSplitter _splitter;
    private readonly ManualDuplexOptions _manualDuplex;
    private readonly IJobFiles _files;

    public JobDocumentPreparer(
        IDocumentConverter converter,
        IDuplexSplitter splitter,
        IOptions<ManualDuplexOptions> manualDuplex,
        IJobFiles files)
    {
        ArgumentNullException.ThrowIfNull(converter);
        ArgumentNullException.ThrowIfNull(splitter);
        ArgumentNullException.ThrowIfNull(manualDuplex);
        ArgumentNullException.ThrowIfNull(files);

        _converter = converter;
        _splitter = splitter;
        _manualDuplex = manualDuplex.Value;
        _files = files;
    }

    public async Task<ConversionResult> ConvertAsync(Job job, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(job);

        if (!_files.Exists(job.DocumentPath))
        {
            return ConversionResult.Failure("The file of the job is missing.");
        }

        if (!_converter.CanConvert(job.SourceFormat))
        {
            return ConversionResult.Failure($"Files of type '{job.SourceFormat}' cannot be converted to a printable format.");
        }

        try
        {
            return await _converter
                .ConvertToPdfAsync(job.DocumentPath, job.SourceFormat, JobPaths.ConvertedFile(job.DocumentPath), ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or TimeoutException)
        {
            return ConversionResult.Failure($"The conversion failed: {ex.Message}");
        }
    }

    public bool UsesManualDuplex(Job job, PrinterInfo printer)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(printer);

        return job.DuplexPhase != ManualDuplexPhase.None || _manualDuplex.AppliesTo(printer, job.Options.Duplex);
    }

    public async Task<ManualDuplexStep> PrepareManualAsync(Job job, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(job);

        if (job.DuplexPhase == ManualDuplexPhase.Back)
        {
            var back = JobPaths.BackFile(job);
            return _files.Exists(back)
                ? new ManualDuplexStep(back, 1, null, false)
                : Failed("The file with the back pages is missing.");
        }

        var front = JobPaths.FrontFile(job);
        if (job.DuplexPhase == ManualDuplexPhase.Front && _files.Exists(front) && _files.Exists(JobPaths.BackFile(job)))
        {
            return new ManualDuplexStep(front, 1, null, false);
        }

        if (!string.Equals(job.DocumentFormat, DocumentFormats.Pdf, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(job.SourceFormat, DocumentFormats.Pdf, StringComparison.OrdinalIgnoreCase))
        {
            return Failed("Manual two-sided printing needs a PDF: this printer has no two-sided printing.");
        }

        var source = JobPaths.PrintFile(job);
        var split = await Task.Run(
            () => _splitter.Split(source, front, JobPaths.BackFile(job), job.Options.Duplex, _manualDuplex.ToSplitSettings(job.Options)),
            ct).ConfigureAwait(false);
        if (!split.Succeeded)
        {
            return Failed(split.Error ?? "The PDF could not be split for two-sided printing.");
        }

        return split.PageCount < 2
            ? new ManualDuplexStep(source, job.Options.Copies, null, false)
            : new ManualDuplexStep(front, 1, null, true);
    }

    private static ManualDuplexStep Failed(string error) => new(null, 1, error, false);
}
