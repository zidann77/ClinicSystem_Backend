using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;
using Medvero.Maintenance.Options;

namespace Medvero.Maintenance.Services;

/// <summary>
/// Executes the database cleanup stored procedures.
/// SQL Server does all the deleting; this class only calls the procedures.
/// </summary>
public sealed class MaintenanceTasksService
{
    private readonly SqlConnectionFactory _connectionFactory;
    private readonly MaintenanceOptions _options;

    public MaintenanceTasksService(
        SqlConnectionFactory connectionFactory,
        IOptions<MaintenanceOptions> options)
    {
        _connectionFactory = connectionFactory;
        _options = options.Value;
    }

    /// <summary>
    /// Calls dbo.DeleteExpired_RefreshTokens (it has no parameters).
    /// </summary>
    public Task<string> DeleteExpiredRefreshTokensAsync(CancellationToken ct)
    {
        return ExecuteDeleteProcedureAsync(
            "dbo.DeleteExpired_RefreshTokens",
            olderThanDays: null,
            description: "expired/revoked refresh tokens",
            ct);
    }

    /// <summary>
    /// Calls dbo.DeleteOld_SecurityLogs with the configured retention period.
    /// </summary>
    public Task<string> DeleteOldSecurityLogsAsync(CancellationToken ct)
    {
        // Keep a minimum of one day so a zero/negative misconfiguration cannot
        // wipe every security log by accident. The SP also guards negatives.
        int days = Math.Max(1, _options.SecurityLogsRetentionDays);

        return ExecuteDeleteProcedureAsync(
            "dbo.DeleteOld_SecurityLogs",
            olderThanDays: days,
            description: $"security log rows older than {days} days",
            ct);
    }

    /// <summary>
    /// Calls dbo.DeleteOld_ServiceRunLogs with the configured retention period.
    /// </summary>
    public Task<string> DeleteOldServiceRunLogsAsync(CancellationToken ct)
    {
        int days = Math.Max(1, _options.ServiceRunLogsRetentionDays);

        return ExecuteDeleteProcedureAsync(
            "dbo.DeleteOld_ServiceRunLogs",
            olderThanDays: days,
            description: $"service run log rows older than {days} days",
            ct);
    }

    /// <summary>
    /// Shared helper for the three DELETE stored procedures.
    /// Returns a short human-readable result for ServiceRunLogs.Message.
    /// </summary>
    private async Task<string> ExecuteDeleteProcedureAsync(
        string procedureName,
        int? olderThanDays,
        string description,
        CancellationToken ct)
    {
        await using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(ct);

        await using var command = connection.CreateCommand();
        command.CommandType = CommandType.StoredProcedure;
        command.CommandText = procedureName;
        command.CommandTimeout = 120;

        if (olderThanDays.HasValue)
        {
            command.Parameters.Add("@OlderThanDays", SqlDbType.Int).Value = olderThanDays.Value;
        }

        int affectedRows = await command.ExecuteNonQueryAsync(ct);

        // Some existing procedures use SET NOCOUNT ON, in which case
        // ExecuteNonQueryAsync returns -1 even when rows were deleted.
        return affectedRows >= 0
            ? $"Deleted {affectedRows} {description}."
            : $"Executed {procedureName} (affected row count not reported).";
    }
}
