using System.Data;
using System.Diagnostics;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;

namespace Medvero.Maintenance.Services;

/// <summary>
/// Outcome of one scheduled task run after it has been written to ServiceRunLogs.
/// </summary>
public sealed record TaskResult(bool Success, string Message, int DurationMs);

/// <summary>
/// Runs a maintenance task, measures how long it took, and records exactly one
/// row in dbo.ServiceRunLogs. Neither task errors nor logging errors are allowed
/// to escape this class: the worker must survive both and keep running.
/// </summary>
public sealed class ServiceRunLogger
{
    // Matches the NVARCHAR(500) Message column in dbo.ServiceRunLogs.
    private const int MaxMessageLength = 500;

    private readonly SqlConnectionFactory _connectionFactory;
    private readonly ILogger<ServiceRunLogger> _logger;

    public ServiceRunLogger(
        SqlConnectionFactory connectionFactory,
        ILogger<ServiceRunLogger> logger)
    {
        _connectionFactory = connectionFactory;
        _logger = logger;
    }

    /// <summary>
    /// Executes <paramref name="body"/> and writes one ServiceRunLogs row.
    /// Exceptions from the task are caught and recorded as Success = 0.
    /// Exceptions from the log insert itself are swallowed (and logged locally).
    /// </summary>
    public async Task<TaskResult> RunAndLogAsync(
        string taskName,
        Func<CancellationToken, Task<string>> body,
        CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(taskName);
        ArgumentNullException.ThrowIfNull(body);

        var stopwatch = Stopwatch.StartNew();
        bool success;
        string message;

        try
        {
            message = await body(ct) ?? string.Empty;
            success = true;
        }
        catch (OperationCanceledException ex) when (ct.IsCancellationRequested)
        {
            // Shutdown cancellation is a failed (incomplete) run, not a crash.
            success = false;
            message = string.IsNullOrWhiteSpace(ex.Message)
                ? "Task was cancelled."
                : ex.Message;
            _logger.LogWarning("Maintenance task {TaskName} was cancelled: {Message}", taskName, message);
        }
        catch (Exception ex)
        {
            success = false;
            message = string.IsNullOrWhiteSpace(ex.Message)
                ? ex.GetType().Name
                : ex.Message;
            _logger.LogError(ex, "Maintenance task {TaskName} failed.", taskName);
        }

        stopwatch.Stop();

        // DurationMs is an INT in SQL Server, so clamp the (theoretical) overflow.
        int durationMs = (int)Math.Min(stopwatch.ElapsedMilliseconds, int.MaxValue);
        message = Truncate(message, MaxMessageLength);

        await WriteLogRowAsync(taskName, durationMs, success, message);

        if (success)
        {
            _logger.LogInformation(
                "Maintenance task {TaskName} succeeded in {DurationMs} ms: {Message}",
                taskName,
                durationMs,
                message);
        }

        return new TaskResult(success, message, durationMs);
    }

    /// <summary>
    /// Inserts one row into dbo.ServiceRunLogs. This method never throws.
    /// RunAt is omitted so SQL Server fills it with SYSUTCDATETIME().
    /// </summary>
    private async Task WriteLogRowAsync(
        string taskName,
        int durationMs,
        bool success,
        string message)
    {
        try
        {
            await using var connection = _connectionFactory.CreateConnection();
            await connection.OpenAsync(CancellationToken.None);

            await using var command = connection.CreateCommand();
            command.CommandText = @"
INSERT INTO dbo.ServiceRunLogs (TaskName, DurationMs, Success, Message)
VALUES (@TaskName, @DurationMs, @Success, @Message);";
            command.CommandType = CommandType.Text;

            command.Parameters.Add("@TaskName", SqlDbType.NVarChar, 50).Value =
                Truncate(taskName, 50);
            command.Parameters.Add("@DurationMs", SqlDbType.Int).Value = durationMs;
            command.Parameters.Add("@Success", SqlDbType.Bit).Value = success;
            command.Parameters.Add("@Message", SqlDbType.NVarChar, MaxMessageLength).Value =
                string.IsNullOrEmpty(message) ? DBNull.Value : message;

            await command.ExecuteNonQueryAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            // The service must keep running even when the audit table is missing,
            // locked, or SQL Server is temporarily unreachable.
            _logger.LogError(ex, "Could not write a ServiceRunLogs row for task {TaskName}.", taskName);
        }
    }

    private static string Truncate(string value, int maxLength)
    {
        if (string.IsNullOrEmpty(value) || value.Length <= maxLength)
        {
            return value;
        }

        return value[..maxLength];
    }
}
