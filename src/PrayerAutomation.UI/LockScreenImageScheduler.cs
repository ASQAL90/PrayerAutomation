using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace PrayerAutomation.UI;

/// <summary>A prayer time trigger for the lock-screen schedule.</summary>
internal sealed record LockScreenPrayerTrigger(string Key, TimeSpan Time);

/// <summary>Schedules the temporary lock-screen image at prayer times and restores it afterwards, with safety backstops.</summary>
internal sealed class LockScreenImageScheduler : IDisposable
{
    private static readonly HashSet<string> EssentialPrayerKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "Fajr", "Dhuhr", "Asr", "Maghrib", "Isha"
    };

    // Covers the two-minute lead-in plus a short catch-up window after sleep/resume.
    private static readonly TimeSpan TriggerWindow = TimeSpan.FromMinutes(2);
    // Install the image shortly before the prayer so a pending AutoLock shows it at once.
    private static readonly TimeSpan PreApplyLead = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan ActiveImagePollInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan RecoveryPollInterval = TimeSpan.FromSeconds(30);
    // A steady "no active transaction" result is not worth a log line every poll.
    private static readonly TimeSpan RecoveryTraceInterval = TimeSpan.FromMinutes(30);
    private readonly Func<bool> _isEnabled;
    private readonly Func<DateTime, IReadOnlyList<LockScreenPrayerTrigger>> _scheduleForDate;
    private readonly Func<TimeZoneInfo> _timeZone;
    private readonly Func<int> _durationMinutes;
    private readonly string? _imagePath;
    private readonly LockScreenImageTransaction _transaction;
    private readonly Action<string, Exception>? _log;
    private readonly Action<string, string>? _trace;
    private readonly Func<string, TimeSpan, string>? _imagePathProvider;
    private DateTimeOffset? _lastTickUtc;
    private DateTimeOffset? _lastRecoveryTraceUtc;
    private LockScreenTransactionResult? _lastRecoveryResult;
    private readonly ILockScreenExecutionRequest? _executionRequest;
    private readonly object _executionSync = new();
    private DateTimeOffset? _executionDeadlineUtc;
    private readonly HashSet<string> _processedPrayerTriggers = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<LockScreenPrayerTrigger> _cachedTriggers = Array.Empty<LockScreenPrayerTrigger>();
    private DispatcherTimer? _timer;
    private DateTime? _trackedLocalDate;
    private DateTimeOffset _nextRecoveryCheckAtUtc = DateTimeOffset.MinValue;
    private readonly object _processingSync = new();
    private bool _isProcessing;
    private bool _recoveryPending;
    private volatile bool _restoreOnly;
    private TaskCompletionSource? _processingCompleted;
    private volatile bool _disposed;

    /// <summary>Initializes the scheduler.</summary>
    /// <param name="isEnabled">Returns whether the lock-screen feature is enabled.</param>
    /// <param name="scheduleForDate">Returns prayer triggers for a local date.</param>
    /// <param name="timeZone">Resolves the configured time zone.</param>
    /// <param name="imagePath">Fallback image path, or null when only <paramref name="imagePathProvider"/> is used.</param>
    /// <param name="transaction">Transaction manager for apply/restore operations.</param>
    /// <param name="log">Optional error log sink.</param>
    /// <param name="durationMinutes">Optional override for the temporary image duration.</param>
    /// <param name="executionRequest">Optional execution-required power request helper.</param>
    /// <param name="trace">Optional trace sink for timeline events.</param>
    /// <param name="imagePathProvider">Optional factory generating the image for a prayer key and its scheduled time.</param>
    internal LockScreenImageScheduler(
        Func<bool> isEnabled,
        Func<DateTime, IReadOnlyList<LockScreenPrayerTrigger>> scheduleForDate,
        Func<TimeZoneInfo> timeZone,
        string? imagePath,
        LockScreenImageTransaction transaction,
        Action<string, Exception>? log = null,
        Func<int>? durationMinutes = null,
        ILockScreenExecutionRequest? executionRequest = null,
        Action<string, string>? trace = null,
        Func<string, TimeSpan, string>? imagePathProvider = null)
    {
        if (string.IsNullOrWhiteSpace(imagePath) && imagePathProvider is null)
            throw new ArgumentException("A lock-screen image path or provider is required.", nameof(imagePath));
        _isEnabled = isEnabled;
        _scheduleForDate = scheduleForDate;
        _timeZone = timeZone;
        _durationMinutes = durationMinutes ?? (() => 60);
        _imagePath = imagePath;
        _transaction = transaction;
        _log = log;
        _executionRequest = executionRequest;
        _trace = trace;
        _imagePathProvider = imagePathProvider;
    }

    /// <summary>Raised when a user-facing status message becomes available.</summary>
    internal event Action<string>? StatusChanged;

    /// <summary>Starts the scheduler, recovering any pending transaction and processing the current tick.</summary>
    /// <param name="nowUtc">Current UTC time.</param>
    internal async Task StartAsync(DateTimeOffset nowUtc)
    {
        ThrowIfDisposed();
        ResetScheduleCache();
        LockScreenTransactionResult recovery;
        try
        {
            recovery = await RecoverWithBackoffAsync(_isEnabled(), nowUtc);
        }
        finally
        {
            if (_isEnabled() || _recoveryPending) StartTimer();
            else StopTimer();
        }
        if (!_isEnabled())
        {
            if (recovery == LockScreenTransactionResult.PendingVerification) StartTimer();
            else StopTimer();
            return;
        }

        StartTimer();
        await ProcessTickAsync(nowUtc);
    }

    /// <summary>Re-evaluates schedule and recovery state after settings change.</summary>
    /// <param name="nowUtc">Current UTC time.</param>
    /// <returns>Results of the tick processing.</returns>
    internal async Task<IReadOnlyList<LockScreenTransactionResult>> RefreshAsync(DateTimeOffset nowUtc)
    {
        ThrowIfDisposed();
        if (_restoreOnly || !_isEnabled())
        {
            ClearExecutionRequest();
            StopTimer();
            try
            {
                await RecoverWithBackoffAsync(false, nowUtc);
            }
            finally
            {
                if (_recoveryPending) StartTimer();
                else StopTimer();
            }
            return Array.Empty<LockScreenTransactionResult>();
        }

        ResetScheduleCache();
        _nextRecoveryCheckAtUtc = DateTimeOffset.MinValue;
        StartTimer();
        return await ProcessTickAsync(nowUtc);
    }

    /// <summary>Processes one scheduler tick: recovery check, prayer-trigger detection, apply/extend.</summary>
    /// <param name="nowUtc">Current UTC time.</param>
    /// <param name="refreshActiveAfterResume">Refresh application-owned derived state after power resume.</param>
    /// <returns>Results of any transactions applied or extended on this tick.</returns>
    internal async Task<IReadOnlyList<LockScreenTransactionResult>> ProcessTickAsync(
        DateTimeOffset nowUtc, bool refreshActiveAfterResume = false)
    {
        ThrowIfDisposed();
        if (!TryBeginProcessing(out TaskCompletionSource? processingCompleted))
            return Array.Empty<LockScreenTransactionResult>();
        try
        {
            if (_lastTickUtc.HasValue && nowUtc - _lastTickUtc.Value >= TriggerWindow)
                Trace("tick-gap", nowUtc, $"previousTickUtc={_lastTickUtc:O} gapSeconds={(nowUtc - _lastTickUtc.Value).TotalSeconds:F0}");
            _lastTickUtc = nowUtc;
            bool enabled = !_restoreOnly && _isEnabled();
            if (!enabled) ClearExecutionRequest();
            if (nowUtc >= _nextRecoveryCheckAtUtc)
            {
                await RecoverWithBackoffAsync(enabled, nowUtc, refreshActiveAfterResume);
            }
            if (_recoveryPending || !enabled || !_isEnabled()) return Array.Empty<LockScreenTransactionResult>();

            DateTime localNow = TimeZoneInfo.ConvertTime(nowUtc, _timeZone()).DateTime;
            DateTime localDate = localNow.Date;
            if (_trackedLocalDate != localDate)
            {
                _processedPrayerTriggers.Clear();
                _trackedLocalDate = localDate;
                _cachedTriggers = _scheduleForDate(localDate) ?? Array.Empty<LockScreenPrayerTrigger>();
            }

            var results = new List<LockScreenTransactionResult>();
            foreach (LockScreenPrayerTrigger trigger in _cachedTriggers)
            {
                if (!EssentialPrayerKeys.Contains(trigger.Key)) continue;
                DateTime triggerTime = localDate.Add(trigger.Time);
                DateTime dueTime = triggerTime - PreApplyLead;
                // Fire once at T-2 minutes, with a short catch-up window for a late start.
                if (localNow < dueTime || localNow > triggerTime + TriggerWindow) continue;

                string triggerId = localDate.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + "|" + trigger.Key;
                if (!_processedPrayerTriggers.Add(triggerId)) continue;
                if (_restoreOnly || _disposed || !_isEnabled()) return results;

                try
                {
                    // Keep the configured visible time counted from the prayer itself, plus the lead-in.
                    double configuredMinutes = Math.Clamp(_durationMinutes(), 1, 60);
                    double untilNextPrayer = Math.Max(1, DurationUntilNextPrayer(localDate, triggerTime).TotalMinutes);
                    TimeSpan duration = TimeSpan.FromMinutes(PreApplyLead.TotalMinutes + Math.Min(configuredMinutes, untilNextPrayer));
                    Trace("trigger", nowUtc,
                        $"scheduledUtc={nowUtc.Add(triggerTime - localNow):O} leadSeconds={(triggerTime - localNow).TotalSeconds:F0} deadlineUtc={nowUtc.Add(duration):O}");
                    RequestExecutionUntil(nowUtc.Add(duration), acquireOnly: true);
                    string imagePath = ResolveImagePath(trigger.Key, trigger.Time);
                    // Explicit cancellation can begin while image rendering is in progress.
                    // Recheck before the native apply so a cancelled tick cannot recreate
                    // a journal after the cancellation has drained it.
                    if (_restoreOnly || _disposed || !_isEnabled()) return results;
                    LockScreenTransactionResult result = await _transaction.BeginOrExtendAsync(
                        imagePath, nowUtc, CancellationToken.None, duration);
                    SynchronizeExecutionRequest(result);
                    Trace("apply-result", nowUtc, $"result={result} deadlineUtc={ReadDiagnosticDeadline():O} {DescribeImage(imagePath)}");
                    results.Add(result);
                    if (result is LockScreenTransactionResult.Applied or LockScreenTransactionResult.Extended)
                    {
                        _nextRecoveryCheckAtUtc = nowUtc.Add(ActiveImagePollInterval);
                    }
                    PublishTransactionStatus(result);
                }
                catch (Exception ex)
                {
                    Trace("apply-error", nowUtc, $"category={ErrorCategory(ex)} visual=unverified");
                    ClearExecutionRequest();
                    _processedPrayerTriggers.Remove(triggerId);
                    throw;
                }
            }
            return results;
        }
        finally
        {
            EndProcessing(processingCompleted);
        }
    }

    /// <summary>Reconciles the active transaction and current schedule immediately after sleep/hibernation.</summary>
    /// <param name="nowUtc">Current UTC time after resume.</param>
    internal async Task HandlePowerResumeAsync(DateTimeOffset nowUtc)
    {
        ThrowIfDisposed();
        if (_restoreOnly) return;
        _nextRecoveryCheckAtUtc = DateTimeOffset.MinValue;
        ResetScheduleCache();
        if (_isEnabled() || _recoveryPending) StartTimer();
        await ProcessTickAsync(nowUtc, refreshActiveAfterResume: true);
    }

    /// <summary>Resumes normal scheduling after an update launch was aborted.</summary>
    /// <param name="nowUtc">Current UTC time.</param>
    internal async Task ResumeSchedulingAsync(DateTimeOffset nowUtc)
    {
        ThrowIfDisposed();
        lock (_processingSync)
        {
            _restoreOnly = false;
        }
        _nextRecoveryCheckAtUtc = DateTimeOffset.MinValue;
        ResetScheduleCache();
        StartTimer();
        await ProcessTickAsync(nowUtc);
    }

    /// <summary>Stops scheduling and restores the previous lock-screen state; safe to call at shutdown.</summary>
    /// <returns>The outcome of the restore transaction.</returns>
    internal async Task<LockScreenTransactionResult> StopAndRestoreAsync()
    {
        ThrowIfDisposed();
        Task? processing = EnterRestoreOnly();
        ClearExecutionRequest();
        StopTimer();
        if (processing is not null) await processing.ConfigureAwait(false);
        _recoveryPending = true;
        try
        {
            Trace("stop-restore-start", DateTimeOffset.UtcNow, "visual=unverified");
            LockScreenTransactionResult result = await _transaction.RestoreAsync(CancellationToken.None);
            Trace("stop-restore-result", DateTimeOffset.UtcNow, $"result={result} verification=config-only visual=unverified");
            _recoveryPending = result == LockScreenTransactionResult.PendingVerification;
            PublishRecoveryStatus(result);
            return result;
        }
        catch (Exception ex)
        {
            Trace("stop-restore-error", DateTimeOffset.UtcNow, $"category={ErrorCategory(ex)} visual=unverified");
            throw;
        }
        finally
        {
            _nextRecoveryCheckAtUtc = DateTimeOffset.UtcNow.Add(RecoveryPollInterval);
            if (_recoveryPending && !_disposed) StartTimer();
        }
    }

    /// <summary>True when a lock-screen restore journal is still pending.</summary>
    internal bool HasPendingRecovery => _transaction.HasPending;

    /// <summary>True while a temporary lock-screen image is applied and not yet restored.</summary>
    internal bool HasActiveImage => _transaction.HasActiveImage;
    internal bool IsRestoreOnly => _restoreOnly;

    internal Task<T> InspectCacheAsync<T>(Func<LockScreenRestoreSnapshot?, T> inspect) =>
        _transaction.InspectCacheAsync(inspect);

    internal Task<T> RunCacheMaintenanceAsync<T>(Func<T> maintain) => _transaction.RunCacheMaintenanceAsync(maintain);

    internal async Task HandleSessionUnlockAsync(DateTimeOffset nowUtc)
    {
        if (_disposed || _restoreOnly || !HasPendingRecovery) return;
        await WaitForProcessingAsync().ConfigureAwait(false);
        if (_disposed || _restoreOnly) return;
        _nextRecoveryCheckAtUtc = DateTimeOffset.MinValue;
        await ProcessTickAsync(nowUtc);
    }

    /// <summary>Cancels a pending recovery without restoring; the current lock-screen state is left as-is.</summary>
    /// <returns>A task that completes after the journal is cleared under the shared operation gate.</returns>
    internal async Task CancelPendingRecoveryAsync()
    {
        ThrowIfDisposed();
        // Enter restore-only mode before taking the shared gate. A scheduler tick or
        // one-minute test apply that is already running must be drained before the
        // journal is cleared, otherwise it can apply a new image and recreate the
        // journal after the explicit cancellation.
        Task? processing = EnterRestoreOnly();
        StopTimer();
        ClearExecutionRequest();
        if (processing is not null)
            await processing.ConfigureAwait(false);
        await _transaction.ClearPendingAsync(CancellationToken.None).ConfigureAwait(false);
        _recoveryPending = false;
    }

    /// <summary>Restores the previous lock-screen state immediately, without waiting for the restore deadline.</summary>
    /// <returns>The outcome of the restore transaction.</returns>
    internal async Task<LockScreenTransactionResult> RequestRestoreNowAsync()
    {
        ThrowIfDisposed();
        await WaitForProcessingAsync().ConfigureAwait(false);
        _recoveryPending = true;
        try
        {
            LockScreenTransactionResult result = await _transaction.RestoreAsync(CancellationToken.None);
            SynchronizeExecutionRequest(result);
            _recoveryPending = result == LockScreenTransactionResult.PendingVerification;
            PublishRecoveryStatus(result);
            return result;
        }
        finally
        {
            _nextRecoveryCheckAtUtc = DateTimeOffset.UtcNow.Add(RecoveryPollInterval);
        }
    }

    /// <summary>Forces the restore journal closed before an update, then continues regardless of verification.</summary>
    /// <returns>The forced-restore result.</returns>
    internal async Task<LockScreenTransactionResult> ForceRestoreForUpdateAsync()
    {
        ThrowIfDisposed();
        Task? processing = EnterRestoreOnly();
        StopTimer();
        ClearExecutionRequest();
        // Match the shutdown path: drain a tick or one-minute test apply that already
        // entered the scheduler before forcing the journal closed, so it cannot apply
        // again afterward.
        if (processing is not null)
            await processing.ConfigureAwait(false);
        try
        {
            Trace("force-restore-start", DateTimeOffset.UtcNow, "visual=unverified");
            LockScreenTransactionResult result = await _transaction.ForceRestoreForUpdateAsync(CancellationToken.None);
            _recoveryPending = false;
            PublishRecoveryStatus(result);
            Trace("force-restore-result", DateTimeOffset.UtcNow, $"result={result} verification=forced visual=unverified");
            return result;
        }
        catch (Exception ex)
        {
            Trace("force-restore-error", DateTimeOffset.UtcNow, $"category={ErrorCategory(ex)} visual=unverified");
            _recoveryPending = false;
            return LockScreenTransactionResult.ForcedRestored;
        }
    }

    /// <summary>Gap from a prayer time to the next prayer trigger today or tomorrow.</summary>
    /// <param name="localDate">Today's local date.</param>
    /// <param name="after">Prayer time that must be excluded from the search.</param>
    /// <returns>Gap to the next trigger; falls back to 60 minutes when no trigger is known.</returns>
    private TimeSpan DurationUntilNextPrayer(DateTime localDate, DateTime after)
    {
        DateTime next = DateTime.MaxValue;
        IReadOnlyList<LockScreenPrayerTrigger> today = _cachedTriggers ?? Array.Empty<LockScreenPrayerTrigger>();
        foreach (LockScreenPrayerTrigger trigger in today)
        {
            if (!EssentialPrayerKeys.Contains(trigger.Key)) continue;
            DateTime candidate = localDate.Add(trigger.Time);
            if (candidate > after && candidate < next) next = candidate;
        }
        if (next == DateTime.MaxValue)
        {
            IReadOnlyList<LockScreenPrayerTrigger> tomorrow =
                _scheduleForDate(localDate.AddDays(1)) ?? Array.Empty<LockScreenPrayerTrigger>();
            foreach (LockScreenPrayerTrigger trigger in tomorrow)
            {
                if (!EssentialPrayerKeys.Contains(trigger.Key)) continue;
                DateTime candidate = localDate.AddDays(1).Add(trigger.Time);
                if (candidate < next) next = candidate;
            }
        }
        return next == DateTime.MaxValue ? TimeSpan.FromMinutes(60) : next - after;
    }

    /// <summary>Resolves the image path for one prayer trigger.</summary>
    /// <param name="triggerKey">Prayer key.</param>
    /// <param name="scheduledTime">Scheduled prayer time.</param>
    /// <returns>A non-empty image path.</returns>
    private string ResolveImagePath(string triggerKey, TimeSpan scheduledTime)
    {
        string? path = _imagePathProvider?.Invoke(triggerKey, scheduledTime) ?? _imagePath;
        if (string.IsNullOrWhiteSpace(path))
            throw new InvalidOperationException("The lock-screen image provider returned no path.");
        return path;
    }

    /// <summary>Applies a test image now, bypassing the schedule.</summary>
    /// <param name="nowUtc">Current UTC time.</param>
    /// <param name="duration">How long the test image should remain.</param>
    /// <returns>The transaction outcome.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the lock-screen feature is disabled.</exception>
    internal async Task<LockScreenTransactionResult> ApplyTestAsync(DateTimeOffset nowUtc, TimeSpan duration)
    {
        ThrowIfDisposed();
        if (!_isEnabled())
            throw new InvalidOperationException("Aktifkan dan setujui gambar lock screen sebelum menguji.");

        // Pressing the one-minute test is an explicit request to change the image again.
        // Without this, a restore-only session (shutdown, cancelled recovery, or an aborted
        // update) answered every later test with NoActiveTransaction, which the settings
        // window showed as "status layar kunci belum dapat diverifikasi".
        if (_restoreOnly)
        {
            Task? draining = GetProcessingTask();
            if (draining is not null) await draining.ConfigureAwait(false);
            lock (_processingSync)
            {
                if (!_isProcessing && !_disposed) _restoreOnly = false;
            }
            ResetScheduleCache();
        }

        TaskCompletionSource? processingCompleted = null;
        while (processingCompleted is null)
        {
            Task? active = GetProcessingTask();
            if (active is not null)
            {
                await active.ConfigureAwait(false);
                continue;
            }
            if (TryBeginProcessing(out processingCompleted)) break;
            if (_restoreOnly || _disposed) return LockScreenTransactionResult.NoActiveTransaction;
            await Task.Yield();
        }

        try
        {
            if (_restoreOnly || _disposed || !_isEnabled())
                return LockScreenTransactionResult.NoActiveTransaction;
            LockScreenPrayerTrigger trigger = ResolveTestTrigger(nowUtc);
            string imagePath = ResolveImagePath(trigger.Key, trigger.Time);
            // Cancellation or forced update can begin while the preview image is
            // rendering. Recheck before the native apply so a restore-only transition
            // cannot recreate a journal after it has drained this operation.
            if (_restoreOnly || _disposed || !_isEnabled())
                return LockScreenTransactionResult.NoActiveTransaction;
            Trace("test-apply-start", nowUtc, $"scheduled={trigger.Key}@{trigger.Time:hh\\:mm} {DescribeImage(imagePath)}");
            LockScreenTransactionResult result = await _transaction.BeginOrExtendAsync(
                imagePath, nowUtc, CancellationToken.None, duration);
            SynchronizeExecutionRequest(result);
            if (result is LockScreenTransactionResult.Applied or LockScreenTransactionResult.Extended)
            {
                _nextRecoveryCheckAtUtc = nowUtc.Add(ActiveImagePollInterval);
                StartTimer();
            }
            Trace("test-apply-result", nowUtc, $"result={result} deadlineUtc={ReadDiagnosticDeadline():O}");
            if (result == LockScreenTransactionResult.ManagedByPolicy)
                Trace("policy-managed", nowUtc, "managed=yes source=policy visual=unverified");
            PublishTransactionStatus(result);
            return result;
        }
        finally
        {
            EndProcessing(processingCompleted);
        }
    }

    private bool TryBeginProcessing(out TaskCompletionSource? processingCompleted)
    {
        lock (_processingSync)
        {
            processingCompleted = null;
            if (_restoreOnly || _disposed || _isProcessing) return false;
            processingCompleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _processingCompleted = processingCompleted;
            _isProcessing = true;
            return true;
        }
    }

    private void EndProcessing(TaskCompletionSource? processingCompleted)
    {
        if (processingCompleted is null) return;
        lock (_processingSync)
        {
            if (ReferenceEquals(_processingCompleted, processingCompleted))
            {
                _isProcessing = false;
                _processingCompleted = null;
            }
        }
        processingCompleted.TrySetResult();
    }

    private Task? GetProcessingTask()
    {
        lock (_processingSync)
        {
            return _processingCompleted?.Task;
        }
    }

    private Task? EnterRestoreOnly()
    {
        lock (_processingSync)
        {
            _restoreOnly = true;
            return _processingCompleted?.Task;
        }
    }

    private async Task WaitForProcessingAsync()
    {
        while (true)
        {
            Task? active = GetProcessingTask();
            if (active is null) return;
            await active.ConfigureAwait(false);
        }
    }

    /// <summary>Chooses the next essential prayer today for a preview image, with a stable fallback.</summary>
    /// <param name="nowUtc">Current UTC time.</param>
    /// <returns>The trigger to render.</returns>
    private LockScreenPrayerTrigger ResolveTestTrigger(DateTimeOffset nowUtc)
    {
        DateTime localNow = TimeZoneInfo.ConvertTime(nowUtc, _timeZone()).DateTime;
        IReadOnlyList<LockScreenPrayerTrigger> today = _scheduleForDate(localNow.Date) ?? Array.Empty<LockScreenPrayerTrigger>();
        LockScreenPrayerTrigger? next = today
            .Where(trigger => EssentialPrayerKeys.Contains(trigger.Key) && trigger.Time >= localNow.TimeOfDay)
            .OrderBy(trigger => trigger.Time)
            .FirstOrDefault();
        if (next is null)
        {
            IReadOnlyList<LockScreenPrayerTrigger> tomorrow =
                _scheduleForDate(localNow.Date.AddDays(1)) ?? Array.Empty<LockScreenPrayerTrigger>();
            next = tomorrow
                .Where(trigger => EssentialPrayerKeys.Contains(trigger.Key))
                .OrderBy(trigger => trigger.Time)
                .FirstOrDefault();
        }
        return next ?? new LockScreenPrayerTrigger("Asr", TimeSpan.FromMinutes(15 * 60 + 1));
    }

    /// <summary>Describes the rendered image for diagnostics without exposing user paths.</summary>
    /// <param name="path">Rendered image path.</param>
    /// <returns>File name, size, and a short SHA-256 prefix.</returns>
    private static string DescribeImage(string path)
    {
        try
        {
            var info = new FileInfo(path);
            using FileStream stream = File.OpenRead(path);
            string hash = Convert.ToHexString(SHA256.HashData(stream));
            return $"file={info.Name} bytes={info.Length} sha256={hash[..16]}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "file=unavailable";
        }
    }

    /// <summary>Disposes the scheduler and its power request; the timer is stopped.</summary>
    public void Dispose()
    {
        lock (_executionSync)
        {
            if (_disposed) return;
            _disposed = true;
            try { _executionRequest?.Dispose(); }
            catch (Exception) { }
            _executionDeadlineUtc = null;
        }
        StopTimer();
    }

    /// <summary>Starts the 1-second dispatcher timer if not already running.</summary>
    private void StartTimer()
    {
        if (_disposed) return;
        if (_timer is null)
        {
            _timer = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromSeconds(1)
            };
            _timer.Tick += OnTimerTick;
        }
        if (!_timer.IsEnabled) _timer.Start();
    }

    /// <summary>Stops and detaches the dispatcher timer.</summary>
    private void StopTimer()
    {
        if (_timer is null) return;
        _timer.Stop();
        _timer.Tick -= OnTimerTick;
        _timer = null;
    }

    /// <summary>Timer handler; processes a tick and logs unexpected failures.</summary>
    /// <param name="sender">Event source.</param>
    /// <param name="e">Event arguments.</param>
    private async void OnTimerTick(object? sender, EventArgs e)
    {
        try
        {
            await ProcessTickAsync(DateTimeOffset.UtcNow);
        }
        catch (Exception ex)
        {
            _log?.Invoke("lock-screen.scheduler", ex);
        }
    }

    /// <summary>Runs recovery with tracing, status publishing and backoff interval selection.</summary>
    /// <param name="enabled">Whether the feature is enabled.</param>
    /// <param name="nowUtc">Current UTC time.</param>
    /// <param name="refreshActiveAfterResume">Refresh application-owned derived state without extending the lease.</param>
    /// <returns>The outcome of the recovery transaction.</returns>
    private async Task<LockScreenTransactionResult> RecoverWithBackoffAsync(
        bool enabled, DateTimeOffset nowUtc, bool refreshActiveAfterResume = false)
    {
        _recoveryPending = true;
        TimeSpan nextPollInterval = RecoveryPollInterval;
        try
        {
            DateTimeOffset? deadline = ReadDiagnosticDeadline();
            if (!enabled || (deadline.HasValue && nowUtc >= deadline.Value))
                Trace("restore-start", nowUtc, $"deadlineUtc={deadline:O} due={deadline.HasValue && nowUtc >= deadline.Value} enabled={enabled} visual=unverified");
            LockScreenTransactionResult result = await _transaction.RecoverAsync(
                enabled, nowUtc, CancellationToken.None, refreshActiveAfterResume);
            if (result != _lastRecoveryResult || !_lastRecoveryTraceUtc.HasValue || nowUtc - _lastRecoveryTraceUtc.Value >= RecoveryTraceInterval)
            {
                Trace("recovery-result", nowUtc, $"result={result} deadlineUtc={deadline:O} verification=config-only visual=unverified");
                _lastRecoveryResult = result;
                _lastRecoveryTraceUtc = nowUtc;
            }
            if (enabled) SynchronizeExecutionRequest(result);
            else ClearExecutionRequest();
            _recoveryPending = result == LockScreenTransactionResult.PendingVerification;
            if (result == LockScreenTransactionResult.Active) nextPollInterval = ActiveImagePollInterval;
            if (!enabled && !_recoveryPending) StopTimer();
            PublishRecoveryStatus(result);
            return result;
        }
        catch (Exception ex)
        {
            Trace("recovery-error", nowUtc, $"category={ErrorCategory(ex)} visual=unverified");
            throw;
        }
        finally
        {
            _nextRecoveryCheckAtUtc = nowUtc.Add(nextPollInterval);
        }
    }

    /// <summary>Publishes a status message for apply/extend transaction results.</summary>
    /// <param name="result">The transaction result.</param>
    private void PublishTransactionStatus(LockScreenTransactionResult result)
    {
        if (result is LockScreenTransactionResult.Applied or LockScreenTransactionResult.Extended)
        {
            DateTimeOffset? restoreAt = _transaction.RestoreAtUtc;
            SetStatus(restoreAt.HasValue
                ? $"Gambar sholat aktif hingga sekitar {restoreAt.Value.ToLocalTime():HH:mm}. Jika layar masih terkunci, foto masjid tampil sampai sesi dibuka."
                : "Gambar lock screen sementara aktif; waktu pengembalian belum bisa dibaca.");
        }
        else if (result == LockScreenTransactionResult.ExternalChangePreserved)
        {
            SetStatus("Perubahan lock screen dari pengguna dipertahankan; aplikasi tidak menimpanya.");
        }
        else if (result == LockScreenTransactionResult.PendingVerification)
        {
            SetStatus("Status lock screen belum dapat diverifikasi; perubahan baru ditahan demi keamanan.");
        }
        else if (result == LockScreenTransactionResult.ManagedByPolicy)
        {
            SetStatus("Perangkat ini dikelola kebijakan organisasi; gambar lock screen tidak diubah. Hubungi admin IT.");
        }
        else if (result == LockScreenTransactionResult.PreviousImageUnverified)
        {
            SetStatus(LockScreenRestoreStatus.PreviousImageUnverified);
        }
    }

    /// <summary>Publishes a status message for recovery transaction results.</summary>
    /// <param name="result">The recovery result.</param>
    private void PublishRecoveryStatus(LockScreenTransactionResult result)
    {
        if (result == LockScreenTransactionResult.Restored)
            SetStatus(_transaction.LastRestoreUsedPictureFallback ? LockScreenRestoreStatus.PictureFallback :
                LockScreenRestoreStatus.ForMode(_transaction.LastRestoredMode));
        else if (result == LockScreenTransactionResult.ExternalChangePreserved)
            SetStatus("Perubahan lock screen dari pengguna dipertahankan; aplikasi tidak menimpanya.");
        else if (result == LockScreenTransactionResult.PendingVerification)
            SetStatus(_transaction.HasConfirmedExpiryMosque
                ? "Foto masjid sementara sudah dipilih. Lock screen dipulihkan saat sesi dibuka."
                : "Lock screen belum bisa dipastikan; pemulihan ditunda.");
        else if (result == LockScreenTransactionResult.Active)
        {
            SetStatus("Gambar lock screen sementara masih aktif; pemulihan otomatis tetap berjalan.");
        }
        else if (result == LockScreenTransactionResult.ForcedRestored)
        {
            SetStatus("Pembaruan dapat dilanjutkan. Pemulihan lock screen yang tertunda akan dilanjutkan setelah aplikasi dibuka kembali.");
        }
        else if (result == LockScreenTransactionResult.PreviousImageUnverified)
        {
            SetStatus(LockScreenRestoreStatus.RestoreBlocked);
        }
    }

    /// <summary>Clears the cached per-day trigger list and processed triggers.</summary>
    private void ResetScheduleCache()
    {
        _trackedLocalDate = null;
        _cachedTriggers = Array.Empty<LockScreenPrayerTrigger>();
        _processedPrayerTriggers.Clear();
    }

    /// <summary>Raises <see cref="StatusChanged"/> with a message.</summary>
    /// <param name="message">Message to publish.</param>
    private void SetStatus(string message) => StatusChanged?.Invoke(message);

    /// <summary>Aligns the execution-required power request with a transaction result.</summary>
    /// <param name="result">The transaction result.</param>
    private void SynchronizeExecutionRequest(LockScreenTransactionResult result)
    {
        if (result is LockScreenTransactionResult.Applied or LockScreenTransactionResult.Extended or LockScreenTransactionResult.Active)
        {
            // Optional support must not turn an unreadable diagnostic deadline into a transaction failure.
            try
            {
                if (_transaction.RestoreAtUtc is { } deadline) RequestExecutionUntil(deadline);
            }
            catch (Exception) { }
        }
        else if (result != LockScreenTransactionResult.PendingVerification)
        {
            ClearExecutionRequest();
        }
        // Pending/throwing recovery retains only the already bounded lease, never renews it.
    }

    /// <summary>Requests the execution-required power state up to a deadline, never shrinking an existing lease.</summary>
    /// <param name="deadline">UTC deadline for the request.</param>
    /// <param name="acquireOnly">When true, does not extend an already-active lease.</param>
    private void RequestExecutionUntil(DateTimeOffset deadline, bool acquireOnly = false)
    {
        lock (_executionSync)
        {
            if (_disposed || _restoreOnly || _executionRequest is null || _executionDeadlineUtc == deadline) return;
            // Acquire before the first apply; an active scenario extends only from the verified journal.
            if (acquireOnly && _executionDeadlineUtc.HasValue) return;
            if (_executionDeadlineUtc.HasValue && deadline < _executionDeadlineUtc.Value) return;
            _executionDeadlineUtc = deadline;
            try { _executionRequest.RequestUntil(deadline); }
            catch (Exception ex) { Trace("power-error", DateTimeOffset.UtcNow, $"category={ErrorCategory(ex)}"); }
        }
    }

    /// <summary>Clears the execution-required power request and its tracked deadline.</summary>
    private void ClearExecutionRequest()
    {
        lock (_executionSync)
        {
            try { _executionRequest?.Clear(); }
            catch (Exception) { }
            _executionDeadlineUtc = null;
        }
    }

    /// <summary>Throws <see cref="ObjectDisposedException"/> when the scheduler is disposed.</summary>
    /// <exception cref="ObjectDisposedException">The scheduler has been disposed.</exception>
    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(LockScreenImageScheduler));
    }

    /// <summary>Reads the journal restore deadline for status and update preflight; null when unavailable.</summary>
    internal DateTimeOffset? RestoreDeadlineUtc
    {
        get
        {
            if (_disposed) return null;
            try { return _transaction.RestoreAtUtc; }
            catch (Exception)
            {
                // Diagnostic only: an unreadable journal must never block an update preflight.
                return null;
            }
        }
    }

    /// <summary>Reads the transaction restore deadline for diagnostics; null when unavailable.</summary>
    /// <returns>The diagnostic deadline, or null.</returns>
    private DateTimeOffset? ReadDiagnosticDeadline() => RestoreDeadlineUtc;

    /// <summary>Emits a privacy-safe timeline trace entry; failures are swallowed.</summary>
    /// <param name="action">Trace action name.</param>
    /// <param name="nowUtc">Current UTC time.</param>
    /// <param name="detail">Trace detail payload.</param>
    private void Trace(string action, DateTimeOffset nowUtc, string detail)
    {
        try { _trace?.Invoke("lock-screen.timeline." + action, $"utc={nowUtc.ToUniversalTime():O} {detail}"); }
        catch (Exception) { }
    }

    /// <summary>Maps an exception to a coarse, privacy-safe category for tracing.</summary>
    /// <param name="exception">The exception to classify.</param>
    /// <returns>The category string.</returns>
    private static string ErrorCategory(Exception exception) => exception switch
    {
        System.IO.IOException => "io",
        UnauthorizedAccessException => "denied",
        OperationCanceledException => "cancelled",
        _ => "operation"
    };
}
