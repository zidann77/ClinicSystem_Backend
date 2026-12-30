using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Medvero.Maintenance.Options;
using Medvero.Maintenance.Services;

namespace Medvero.Maintenance.Workers;

/// <summary>
/// Schedules the daily backup and the hourly cleanup tasks.
/// All scheduling uses DateTime.Now (local server time) as requested.
/// </summary>
public sealed class MaintenanceWorker : BackgroundService
{
    // "Hourly" maintenance is triggered after a 55-minute gap so it does not
    // run twice in quick succession when a 60-minute boundary is crossed.
    private static readonly TimeSpan MaintenanceInterval = TimeSpan.FromMinutes(55);

    private readonly ServiceRunLogger _runLogger;
    private readonly MaintenanceTasksService _tasks;
    private readonly DatabaseBackupService _backup;
    private readonly MaintenanceOptions _options;
    private readonly ILogger<MaintenanceWorker> _logger;

    // In-memory scheduling state. _lastBackupDate is seeded from an existing
    // backup file on startup so a service restart on the same day is a no-op.
    private DateTime? _lastBackupDate;
    private DateTime? _lastMaintenanceHour;

    public MaintenanceWorker(
        ServiceRunLogger runLogger,
        MaintenanceTasksService tasks,
        DatabaseBackupService backup,
        IOptions<MaintenanceOptions> options,
        ILogger<MaintenanceWorker> logger)
    {
        _runLogger = runLogger;
        _tasks = tasks;
        _backup = backup;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation(
            "Medvero.Maintenance started at {LocalTime:yyyy-MM-dd HH:mm:ss} (local time). " +
            "BackupHour={BackupHour}, BackupFolder={BackupFolder}, BackupRetentionCount={BackupRetentionCount}.",
            DateTime.Now,
            _options.BackupHour,
            _options.BackupFolder,
            _options.BackupRetentionCount);

        try
        {
            if (stoppingToken.IsCancellationRequested)
            {
                return;
            }

            // Startup guard: skip the initial backup when a backup for today
            // already exists in the configured folder (e.g. service restart).
            // This block is guarded too, so an unexpected startup failure does
            // not prevent the scheduled loop from running.
            try
            {
                if (_backup.HasBackupForDate(DateTime.Today))
                {
                    _lastBackupDate = DateTime.Today;
                    _logger.LogInformation(
                        "A backup for {Today:yyyy-MM-dd} already exists; skipping the startup backup.",
                        DateTime.Today);
                }
                else
                {
                    await RunBackupIfDueAsync(isStartup: true, stoppingToken);
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                _logger.LogError(ex, "Unexpected error during the startup backup check; the scheduled loop will continue.");
            }

            while (!stoppingToken.IsCancellationRequested)
            {
                // The whole loop body is guarded: no task failure can stop the
                // BackgroundService or prevent the next scheduled check.
                try
                {
                    await RunScheduledTasksAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Unexpected error during a maintenance scheduling cycle.");
                }

                try
                {
                    await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
            }
        }
        finally
        {
            // Runs on Ctrl+C / Windows Service stop, after any in-flight task.
            _logger.LogInformation("Medvero.Maintenance is shutting down.");
        }
    }

    /// <summary>
    /// One scheduler pass: run the daily backup when it is due, then run the
    /// hourly cleanup batch when its 55-minute interval has elapsed.
    /// </summary>
    private async Task RunScheduledTasksAsync(CancellationToken ct)
    {
        DateTime now = DateTime.Now;
        int backupHour = Math.Clamp(_options.BackupHour, 0, 23);

        if (_lastBackupDate != now.Date && now.Hour >= backupHour)
        {
            await RunBackupIfDueAsync(isStartup: false, ct);
        }

        if (ct.IsCancellationRequested)
        {
            return;
        }

        DateTime maintenanceNow = DateTime.Now;
        bool maintenanceDue =
            _lastMaintenanceHour is null ||
            maintenanceNow - _lastMaintenanceHour.Value >= MaintenanceInterval;

        if (!maintenanceDue)
        {
            return;
        }

        // Mark the attempt before awaiting so a failed run is retried on the
        // next interval, not every minute.
        _lastMaintenanceHour = maintenanceNow;

        await _runLogger.RunAndLogAsync(
            "MaintenanceHourly",
            async token =>
            {
                string refreshResult = await _tasks.DeleteExpiredRefreshTokensAsync(token);
                string securityResult = await _tasks.DeleteOldSecurityLogsAsync(token);
                string runLogsResult = await _tasks.DeleteOldServiceRunLogsAsync(token);

                return $"{refreshResult} {securityResult} {runLogsResult}";
            },
            ct);
    }

    /// <summary>
    /// Runs one backup (through ServiceRunLogger) when needed.
    /// isStartup = true runs it regardless of BackupHour, as required for the
    /// initial startup backup. Marking the attempt before awaiting prevents
    /// every-minute retries if the backup fails.
    /// </summary>
    private async Task RunBackupIfDueAsync(bool isStartup, CancellationToken ct)
    {
        DateTime now = DateTime.Now;
        int backupHour = Math.Clamp(_options.BackupHour, 0, 23);

        if (_lastBackupDate == now.Date)
        {
            return;
        }

        if (!isStartup && now.Hour < backupHour)
        {
            return;
        }

        _lastBackupDate = now.Date;

        await _runLogger.RunAndLogAsync(
            "DatabaseBackup",
            _backup.RunBackupAsync,
            ct);
    }
}
