using CommunityToolkit.Mvvm.ComponentModel;
using DimoxLauncher.Localization;
using DimoxLauncher.Utilities;

namespace DimoxLauncher.Models;

public partial class DownloadTaskInfo : ObservableObject
{
    public DownloadTaskInfo(string name, DownloadCategory category, int fileCount, long totalBytes)
    {
        Name = name;
        Category = category;
        FileCount = fileCount;
        TotalBytes = totalBytes;
        CreatedUtc = DateTime.UtcNow;
        Status = DownloadStatus.Queued;
    }

    public string Id { get; } = Guid.NewGuid().ToString("N");
    public string Name { get; }
    public DownloadCategory Category { get; }
    public int FileCount { get; }
    public DateTime CreatedUtc { get; }
    public TaskCompletionSource<bool> Completion { get; internal set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    [NotifyPropertyChangedFor(nameof(IsActive))]
    [NotifyPropertyChangedFor(nameof(IsCompleted))]
    [NotifyPropertyChangedFor(nameof(IsFailed))]
    [NotifyPropertyChangedFor(nameof(CanPause))]
    [NotifyPropertyChangedFor(nameof(CanResume))]
    [NotifyPropertyChangedFor(nameof(CanCancel))]
    [NotifyPropertyChangedFor(nameof(CanRetry))]
    private DownloadStatus _status;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProgressText))]
    [NotifyPropertyChangedFor(nameof(ProgressFraction))]
    [NotifyPropertyChangedFor(nameof(ProgressPercent))]
    private double _progress;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SizeText))]
    private long _bytesReceived;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SizeText))]
    [NotifyPropertyChangedFor(nameof(IsIndeterminate))]
    private long _totalBytes;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SpeedText))]
    private double _speedBytesPerSecond;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EtaText))]
    private TimeSpan? _eta;

    [ObservableProperty] private string? _error;
    [ObservableProperty] private int _completedFiles;
    [ObservableProperty] private string? _currentFile;
    [ObservableProperty] private DateTime? _completedUtc;

    public string CategoryText => Category switch
    {
        DownloadCategory.Minecraft => Loc.T("Download.Category.Minecraft"),
        DownloadCategory.ModLoader => Loc.T("Download.Category.ModLoader"),
        DownloadCategory.Mod => Loc.T("Download.Category.Modrinth"),
        DownloadCategory.Dependency => Loc.T("Download.Category.Dependency"),
        DownloadCategory.Java => Loc.T("Download.Category.Java"),
        DownloadCategory.Launcher => Loc.T("Download.Category.Launcher"),
        _ => Loc.T("Download.Category.Other")
    };

    public string StatusText => Status switch
    {
        DownloadStatus.Queued => Loc.T("Download.Status.Queued"),
        DownloadStatus.Running => Loc.T("Download.Status.Running"),
        DownloadStatus.Paused => Loc.T("Download.Status.Paused"),
        DownloadStatus.Completed => Loc.T("Download.Status.Completed"),
        DownloadStatus.Failed => Loc.T("Download.Status.Failed"),
        DownloadStatus.Canceled => Loc.T("Download.Status.Canceled"),
        _ => Status.ToString()
    };

    public bool IsActive => Status is DownloadStatus.Queued or DownloadStatus.Running;
    public bool IsCompleted => Status == DownloadStatus.Completed;
    public bool IsFailed => Status == DownloadStatus.Failed;
    public bool CanPause => Status is DownloadStatus.Queued or DownloadStatus.Running;
    public bool CanResume => Status == DownloadStatus.Paused;
    public bool CanCancel => Status is DownloadStatus.Queued or DownloadStatus.Running or DownloadStatus.Paused;
    public bool CanRetry => Status == DownloadStatus.Failed;
    public bool IsIndeterminate => Status is DownloadStatus.Running or DownloadStatus.Queued && TotalBytes <= 0;

    public double ProgressFraction => Math.Clamp(Progress, 0, 1);
    public int ProgressPercent => (int)Math.Round(ProgressFraction * 100);
    public string ProgressText => $"{ProgressPercent}%";
    public string SizeText => TotalBytes > 0 ? $"{Format.Bytes(BytesReceived)} / {Format.Bytes(TotalBytes)}" : Format.Bytes(BytesReceived);
    public string SpeedText => Status == DownloadStatus.Running ? Format.Speed(SpeedBytesPerSecond) : "—";
    public string EtaText => Status == DownloadStatus.Running ? Format.Eta(Eta) : "—";
    public string FileCountText => CompletedFiles > 0
        ? Loc.F("Download.FilesProgress", CompletedFiles, FileCount)
        : Loc.F("Download.Files", FileCount);

    internal IReadOnlyList<DownloadFileRequest> Files { get; set; } = Array.Empty<DownloadFileRequest>();
    internal CancellationTokenSource? Cancellation { get; set; }
    internal Task? Runner { get; set; }
    internal volatile bool PauseRequested;
    internal volatile bool CancelRequested;
    internal string? DedupeKey { get; set; }
    internal long ReceivedCounter;
    internal int FinishedFiles;
    internal long LastProgressTicks;
}
