using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Avalonia.Threading;
using DimoxLauncher.Localization;
using DimoxLauncher.Models;
using DimoxLauncher.Utilities;

namespace DimoxLauncher.Services;

/// <summary>
/// A cancellable, resumable download queue. Each batch is one visible task with verified
/// child files; individual workers never touch the UI thread directly.
/// </summary>
public sealed class DownloadService
{
    private readonly HttpClientService _http;
    private readonly SettingsService _settings;
    private readonly IAppLogger _logger;
    private readonly ConcurrentDictionary<string, DownloadTaskInfo> _activeByKey = new();
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _fileLocks = new();

    public DownloadService(HttpClientService http, SettingsService settings, IAppLogger logger)
    {
        _http = http;
        _settings = settings;
        _logger = logger;
    }

    public ObservableCollection<DownloadTaskInfo> Tasks { get; } = new();
    public event Action<DownloadTaskInfo>? TaskFinished;

    public DownloadTaskInfo StartBatch(string name, DownloadCategory category, IReadOnlyList<DownloadFileRequest> files,
        string? dedupeKey = null)
    {
        if (!string.IsNullOrWhiteSpace(dedupeKey) && _activeByKey.TryGetValue(dedupeKey, out var existing)
            && existing.Status is DownloadStatus.Queued or DownloadStatus.Running or DownloadStatus.Paused)
            return existing;

        var totalBytes = files.Sum(f => f.Size ?? 0);
        var task = new DownloadTaskInfo(name, category, files.Count, totalBytes)
        {
            Files = files,
            DedupeKey = dedupeKey
        };

        if (!string.IsNullOrWhiteSpace(dedupeKey))
            _activeByKey[dedupeKey] = task;

        OnUi(() =>
        {
            Tasks.Insert(0, task);
            while (Tasks.Count > 80)
            {
                var removable = Tasks.LastOrDefault(t => t.Status is DownloadStatus.Completed or DownloadStatus.Canceled or DownloadStatus.Failed);
                if (removable is null) break;
                Tasks.Remove(removable);
            }
        });

        task.Runner = Task.Run(() => RunCoreAsync(task));
        return task;
    }

    public async Task<DownloadTaskInfo> RunBatchAsync(string name, DownloadCategory category, IReadOnlyList<DownloadFileRequest> files,
        string? dedupeKey = null, CancellationToken cancellationToken = default)
    {
        var task = StartBatch(name, category, files, dedupeKey);
        using var registration = cancellationToken.Register(() => Cancel(task));
        await task.Completion.Task.ConfigureAwait(false);
        if (task.Status == DownloadStatus.Failed)
            throw new DownloadException(task.Error ?? Loc.T("Download.Failed"));
        if (task.Status == DownloadStatus.Canceled)
            throw new OperationCanceledException(Loc.T("Download.Canceled"));
        return task;
    }

    public void Pause(DownloadTaskInfo task)
    {
        if (task.Status != DownloadStatus.Running) return;
        task.PauseRequested = true;
        try { task.Cancellation?.Cancel(); } catch { }
        _logger.Debug($"Download paused: {task.Name}", "Downloads");
    }

    public void Resume(DownloadTaskInfo task)
    {
        if (task.Status != DownloadStatus.Paused) return;
        task.PauseRequested = false;
        task.CancelRequested = false;
        task.Completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        OnUi(() => task.Status = DownloadStatus.Queued);
        task.Runner = Task.Run(() => RunCoreAsync(task));
        _logger.Debug($"Download resumed: {task.Name}", "Downloads");
    }

    public void Cancel(DownloadTaskInfo task)
    {
        task.CancelRequested = true;
        try { task.Cancellation?.Cancel(); } catch { }

        if (task.Status is DownloadStatus.Queued or DownloadStatus.Paused)
        {
            _ = FinalizeCanceledAsync(task);
        }
    }

    public void Retry(DownloadTaskInfo task)
    {
        if (task.Status != DownloadStatus.Failed && task.Status != DownloadStatus.Canceled) return;
        task.Error = null;
        task.PauseRequested = false;
        task.CancelRequested = false;
        task.CompletedUtc = null;
        task.Completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        OnUi(() => task.Status = DownloadStatus.Queued);
        if (!string.IsNullOrWhiteSpace(task.DedupeKey))
            _activeByKey[task.DedupeKey] = task;
        task.Runner = Task.Run(() => RunCoreAsync(task));
        _logger.Debug($"Download retried: {task.Name}", "Downloads");
    }

    private async Task RunCoreAsync(DownloadTaskInfo task)
    {
        if (task.CancelRequested)
        {
            await FinalizeCanceledAsync(task).ConfigureAwait(false);
            return;
        }

        task.PauseRequested = false;
        Interlocked.Exchange(ref task.ReceivedCounter, 0);
        task.FinishedFiles = 0;
        var cts = new CancellationTokenSource();
        task.Cancellation = cts;

        await OnUiAsync(() =>
        {
            task.Status = DownloadStatus.Running;
            task.Error = null;
            task.CompletedUtc = null;
            task.BytesReceived = 0;
            task.Progress = 0;
            task.CompletedFiles = 0;
            task.CurrentFile = null;
            task.SpeedBytesPerSecond = 0;
            task.Eta = null;
        }).ConfigureAwait(false);

        var failures = new ConcurrentQueue<Exception>();
        var queue = new ConcurrentQueue<DownloadFileRequest>(task.Files);
        var stopwatch = Stopwatch.StartNew();
        var workerCount = Math.Clamp(_settings.Settings.DownloadConcurrency, 1, 8);
        workerCount = Math.Max(1, Math.Min(workerCount, task.Files.Count));

        try
        {
            var workers = Enumerable.Range(0, workerCount).Select(_ => Task.Run(async () =>
            {
                while (queue.TryDequeue(out var file))
                {
                    cts.Token.ThrowIfCancellationRequested();
                    try
                    {
                        await OnUiAsync(() => task.CurrentFile = Path.GetFileName(file.Destination)).ConfigureAwait(false);
                        await DownloadFileAsync(task, file, cts.Token).ConfigureAwait(false);
                        var finished = Interlocked.Increment(ref task.FinishedFiles);
                        OnUi(() => task.CompletedFiles = finished);
                        ReportProgress(task, stopwatch, true);
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        failures.Enqueue(ex);
                        cts.Cancel();
                        throw;
                    }
                }
            }, cts.Token)).ToArray();

            try { await Task.WhenAll(workers).ConfigureAwait(false); }
            catch { /* inspected below */ }

            if (task.PauseRequested || task.CancelRequested || cts.IsCancellationRequested && failures.IsEmpty)
                throw new OperationCanceledException(cts.Token);

            if (failures.TryDequeue(out var failure))
                throw failure;

            await OnUiAsync(() =>
            {
                task.Progress = 1;
                task.BytesReceived = task.TotalBytes > 0 ? task.TotalBytes : Interlocked.Read(ref task.ReceivedCounter);
                task.CompletedFiles = task.FileCount;
                task.CurrentFile = null;
                task.Status = DownloadStatus.Completed;
                task.CompletedUtc = DateTime.UtcNow;
                task.SpeedBytesPerSecond = 0;
                task.Eta = null;
            }).ConfigureAwait(false);

            RemoveFromActive(task);
            _logger.Info($"Download complete: {task.Name} ({task.FileCount} files)", "Downloads");
            task.Completion.TrySetResult(true);
            TaskFinished?.Invoke(task);
        }
        catch (Exception ex)
        {
            if (task.CancelRequested)
            {
                await FinalizeCanceledAsync(task).ConfigureAwait(false);
            }
            else if (task.PauseRequested)
            {
                await OnUiAsync(() =>
                {
                    task.Status = DownloadStatus.Paused;
                    task.SpeedBytesPerSecond = 0;
                    task.Eta = null;
                }).ConfigureAwait(false);
                _logger.Debug($"Download paused: {task.Name}", "Downloads");
            }
            else
            {
                var message = ex.Message;
                if (ex is AggregateException aggregate && aggregate.InnerExceptions.Count > 0)
                    message = aggregate.InnerExceptions[0].Message;
                _logger.Error($"Download failed: {task.Name}", ex, "Downloads");
                await OnUiAsync(() =>
                {
                    task.Status = DownloadStatus.Failed;
                    task.Error = message;
                    task.SpeedBytesPerSecond = 0;
                    task.Eta = null;
                    task.CompletedUtc = DateTime.UtcNow;
                }).ConfigureAwait(false);
                RemoveFromActive(task);
                task.Completion.TrySetResult(false);
                TaskFinished?.Invoke(task);
            }
        }
        finally
        {
            cts.Dispose();
            task.Cancellation = null;
        }
    }

    private async Task FinalizeCanceledAsync(DownloadTaskInfo task)
    {
        await OnUiAsync(() =>
        {
            task.Status = DownloadStatus.Canceled;
            task.Error = Loc.T("Download.CanceledByUser");
            task.SpeedBytesPerSecond = 0;
            task.Eta = null;
            task.CompletedUtc = DateTime.UtcNow;
        }).ConfigureAwait(false);
        RemoveFromActive(task);
        foreach (var file in task.Files)
        {
            try
            {
                var part = file.Destination + ".part";
                if (File.Exists(part)) File.Delete(part);
            }
            catch { }
        }
        task.Completion.TrySetResult(false);
        TaskFinished?.Invoke(task);
        _logger.Info($"Download canceled: {task.Name}", "Downloads");
    }

    private async Task DownloadFileAsync(DownloadTaskInfo task, DownloadFileRequest file, CancellationToken cancellationToken)
    {
        var gate = _fileLocks.GetOrAdd(file.Destination, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var directory = Path.GetDirectoryName(file.Destination);
            if (!string.IsNullOrWhiteSpace(directory))
                Directory.CreateDirectory(directory);

            if (File.Exists(file.Destination) && await IsValidAsync(file, cancellationToken).ConfigureAwait(false))
            {
                var length = new FileInfo(file.Destination).Length;
                Interlocked.Add(ref task.ReceivedCounter, file.Size ?? length);
                return;
            }

            if (File.Exists(file.Destination))
                File.Delete(file.Destination);

            var partPath = file.Destination + ".part";
            var countedPart = false;
            Exception? last = null;

            for (var attempt = 0; attempt < 3; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var start = File.Exists(partPath) ? new FileInfo(partPath).Length : 0;
                    if (!countedPart)
                    {
                        Interlocked.Add(ref task.ReceivedCounter, start);
                        countedPart = true;
                    }

                    using var request = new HttpRequestMessage(HttpMethod.Get, file.Url);
                    if (start > 0)
                        request.Headers.Range = new RangeHeaderValue(start, null);

                    using var response = await _http.DownloadClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                        .ConfigureAwait(false);

                    if (start > 0 && response.StatusCode != HttpStatusCode.PartialContent)
                    {
                        start = 0;
                        if (File.Exists(partPath)) File.Delete(partPath);
                    }

                    if (!response.IsSuccessStatusCode)
                        throw new HttpRequestException(
                            Loc.F("Download.HttpStatus", (int)response.StatusCode, Path.GetFileName(file.Destination)));

                    var mode = start > 0 ? FileMode.Append : FileMode.Create;
                    await using (var output = new FileStream(partPath, mode, FileAccess.Write, FileShare.Read, 131072, true))
                    {
                        await using var input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                        var buffer = new byte[131072];
                        int read;
                        while ((read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                        {
                            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                            Interlocked.Add(ref task.ReceivedCounter, read);
                            ReportProgress(task, null, false);
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(file.Sha1))
                    {
                        var actual = await ComputeSha1Async(partPath, cancellationToken).ConfigureAwait(false);
                        if (!actual.Equals(file.Sha1, StringComparison.OrdinalIgnoreCase))
                        {
                            File.Delete(partPath);
                            throw new InvalidDataException(
                                Loc.F("Download.Checksum", Path.GetFileName(file.Destination), file.Sha1, actual));
                        }
                    }
                    else if (file.Size is long expectedSize && new FileInfo(partPath).Length != expectedSize)
                    {
                        File.Delete(partPath);
                        throw new InvalidDataException(
                            Loc.F("Download.Incomplete", Path.GetFileName(file.Destination), expectedSize));
                    }

                    File.Move(partPath, file.Destination, true);
                    return;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    last = ex;
                    _logger.Warning($"Download attempt {attempt + 1} failed for {file.Url}: {ex.Message}", "Downloads");
                    if (attempt < 2)
                        await Task.Delay(500 * (attempt + 1), cancellationToken).ConfigureAwait(false);
                }
            }

            throw new DownloadException(
                Loc.F("Download.CouldNot", Path.GetFileName(file.Destination), last?.Message),
                last ?? new Exception());
        }
        finally
        {
            gate.Release();
        }
    }

    private static async Task<bool> IsValidAsync(DownloadFileRequest file, CancellationToken cancellationToken)
    {
        var info = new FileInfo(file.Destination);
        if (!info.Exists) return false;
        if (file.Size is long size && info.Length != size) return false;
        if (!file.VerifyExisting) return file.Size is not null;
        if (string.IsNullOrWhiteSpace(file.Sha1)) return file.Size is not null;
        var hash = await ComputeSha1Async(file.Destination, cancellationToken).ConfigureAwait(false);
        return hash.Equals(file.Sha1, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<string> ComputeSha1Async(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, true);
        var hash = await SHA1.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private void ReportProgress(DownloadTaskInfo task, Stopwatch? stopwatch, bool force)
    {
        var now = Environment.TickCount64;
        var last = Interlocked.Read(ref task.LastProgressTicks);
        if (!force && now - last < 120) return;
        Interlocked.Exchange(ref task.LastProgressTicks, now);

        var received = Interlocked.Read(ref task.ReceivedCounter);
        var total = task.TotalBytes;
        double speed = 0;
        TimeSpan? eta = null;
        if (stopwatch is not null && stopwatch.Elapsed.TotalMilliseconds > 300)
        {
            speed = received / stopwatch.Elapsed.TotalSeconds;
            if (speed > 1 && total > 0)
                eta = TimeSpan.FromSeconds(Math.Max(0, total - received) / speed);
        }
        else if (task.SpeedBytesPerSecond > 0)
        {
            speed = task.SpeedBytesPerSecond;
        }

        var progress = total > 0
            ? Math.Clamp(received / (double)total, 0, 1)
            : task.FileCount > 0 ? Math.Clamp(task.FinishedFiles / (double)task.FileCount, 0, 1) : 0;

        OnUi(() =>
        {
            task.BytesReceived = total > 0 ? Math.Min(received, total) : received;
            task.Progress = progress;
            if (speed > 0) task.SpeedBytesPerSecond = speed;
            task.Eta = eta;
        });
    }

    private void RemoveFromActive(DownloadTaskInfo task)
    {
        if (!string.IsNullOrWhiteSpace(task.DedupeKey))
            _activeByKey.TryRemove(task.DedupeKey, out _);
    }

    private static Task OnUiAsync(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            action();
            return Task.CompletedTask;
        }

        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                action();
                tcs.TrySetResult();
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        });
        return tcs.Task;
    }

    private static void OnUi(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess())
            action();
        else
            Dispatcher.UIThread.Post(action);
    }
}
