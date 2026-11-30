namespace PrintServer.Core.Printing;

public sealed record DuplexSplitSettings(bool ReverseBackPages, bool RotateBackPages, int Copies = 1, bool Collate = false);

public sealed record DuplexSplitResult(bool Succeeded, int PageCount, string? Error)
{
    public static DuplexSplitResult Success(int pageCount) => new(true, pageCount, null);

    public static DuplexSplitResult Failure(string error) => new(false, 0, error);
}

public interface IDuplexSplitter
{
    DuplexSplitResult Split(string sourcePdf, string frontPdf, string backPdf, DuplexMode mode, DuplexSplitSettings settings);
}
