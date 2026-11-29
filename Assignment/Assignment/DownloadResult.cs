namespace Assignment;

public enum DownloadStatus
{
    Success, //default
    Cancelled,
    Timeout,
    InvalidData,
    Exception
}

//public sealed record DownloadResult(
//    DownloadStatus Status,
//    string? Csv = null,
//    Exception? Error = null);

public sealed class DownloadResult
{
    public string? Csv { get; }
    public string? FailReason { get; }
    public Exception? Error { get; }

    private DownloadResult(string? csv, string? failReason, Exception? error)
    {
        Csv = csv;
        FailReason = failReason;
        Error = error;
    }

    public static DownloadResult Success(string csv) => new(csv, null, null);
    public static DownloadResult Fail(string failReason, Exception? error) => new(null, failReason, error);
    public bool IsSuccess => Csv != null;
}