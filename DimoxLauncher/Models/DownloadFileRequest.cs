namespace DimoxLauncher.Models;

public sealed class DownloadFileRequest
{
    public DownloadFileRequest(string url, string destination, string? sha1 = null, long? size = null, bool verifyExisting = true)
    {
        Url = url;
        Destination = destination;
        Sha1 = sha1?.ToLowerInvariant();
        Size = size;
        VerifyExisting = verifyExisting;
    }

    public string Url { get; }
    public string Destination { get; }
    public string? Sha1 { get; }
    public long? Size { get; }
    public bool VerifyExisting { get; }
}

public sealed class DownloadException : Exception
{
    public DownloadException(string message) : base(message) { }
    public DownloadException(string message, Exception inner) : base(message, inner) { }
}
