using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Medvero.Maintenance.Options;

namespace Medvero.Maintenance.Services;

/// <summary>
/// Creates a full SQL Server backup of DBClinic and rotates old backup files.
/// </summary>
public sealed class DatabaseBackupService
{
    private const string DatabaseName = "DBClinic";
    private const string BackupPrefix = DatabaseName + "_";

    private readonly SqlConnectionFactory _connectionFactory;
    private readonly MaintenanceOptions _options;
    private readonly ILogger<DatabaseBackupService> _logger;

    public DatabaseBackupService(
        SqlConnectionFactory connectionFactory,
        IOptions<MaintenanceOptions> options,
        ILogger<DatabaseBackupService> logger)
    {
        _connectionFactory = connectionFactory;
        _options = options.Value;
        _logger = logger;
    }

    /// <summary>
    /// True when the backup folder already contains a backup file named for
    /// <paramref name="date"/> (DBClinic_yyyyMMdd_*.bak). The worker uses this
    /// on startup so restarting the service twice on the same day does not
    /// create a second backup. This method never throws.
    /// </summary>
    public bool HasBackupForDate(DateTime date)
    {
        try
        {
            string folder = GetValidatedBackupFolder();
            if (!Directory.Exists(folder))
            {
                return false;
            }

            string pattern = $"{DatabaseName}_{date:yyyyMMdd}_*.bak";
            return Directory.EnumerateFiles(folder, pattern, SearchOption.TopDirectoryOnly).Any();
        }
        catch (Exception ex)
        {
            // A bad/unreadable folder is reported later by RunBackupAsync.
            _logger.LogWarning(ex, "Could not check {BackupFolder} for an existing backup.", _options.BackupFolder);
            return false;
        }
    }

    /// <summary>
    /// Runs BACKUP DATABASE [DBClinic] to a validated absolute .bak path,
    /// removes old backup files according to BackupRetentionCount, and returns
    /// a short summary for ServiceRunLogs.
    /// </summary>
    public async Task<string> RunBackupAsync(CancellationToken ct)
    {
        string folder = GetValidatedBackupFolder();
        Directory.CreateDirectory(folder);

        string fileName = $"{DatabaseName}_{DateTime.Now:yyyyMMdd_HHmmss}.bak";
        string backupPath = BuildAndValidateBackupPath(folder, fileName);

        // BACKUP DATABASE cannot be parameterized. The path was validated above
        // to be absolute, to end in .bak, and to contain none of ' ; or --, so it
        // is safe to place inside the T-SQL N'...' literal below.
        string sql =
            $"BACKUP DATABASE [{DatabaseName}] TO DISK = N'{backupPath}' " +
            "WITH INIT, COMPRESSION, STATS = 50;";

        await using (var connection = _connectionFactory.CreateConnection())
        {
            await connection.OpenAsync(ct);

            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.CommandType = CommandType.Text;
            // A full backup can take much longer than the default 30 seconds.
            command.CommandTimeout = 0;

            await command.ExecuteNonQueryAsync(ct);
        }

        var backupFile = new FileInfo(backupPath);
        if (!backupFile.Exists)
        {
            throw new FileNotFoundException(
                "SQL Server reported that BACKUP DATABASE completed, but the backup file was not found.",
                backupPath);
        }

        double sizeKb = backupFile.Length / 1024.0;
        string sizeText = sizeKb.ToString("0.0", CultureInfo.InvariantCulture);

        var (kept, deleted) = RotateBackups(folder);

        return $"Backup OK: {fileName} ({sizeText} KB), kept={kept}, deleted={deleted}";
    }

    /// <summary>
    /// Returns the configured backup folder as an absolute, validated path.
    /// </summary>
    private string GetValidatedBackupFolder()
    {
        string? configured = _options.BackupFolder;
        if (string.IsNullOrWhiteSpace(configured))
        {
            throw new InvalidOperationException("Maintenance:BackupFolder is not configured.");
        }

        if (!Path.IsPathFullyQualified(configured))
        {
            throw new InvalidOperationException(
                $"Maintenance:BackupFolder must be an absolute path. Current value: '{configured}'.");
        }

        string fullFolder = Path.GetFullPath(configured);
        EnsureSafePathCharacters(fullFolder, "backup folder");
        return fullFolder;
    }

    /// <summary>
    /// Builds the .bak path and applies the strict validation required before
    /// the path is embedded in the BACKUP DATABASE statement.
    /// </summary>
    private static string BuildAndValidateBackupPath(string folder, string fileName)
    {
        string fullPath = Path.GetFullPath(Path.Combine(folder, fileName));

        if (!Path.IsPathFullyQualified(fullPath))
        {
            throw new InvalidOperationException("The backup file path must be absolute.");
        }

        EnsureSafePathCharacters(fullPath, "backup file path");

        if (!fullPath.EndsWith(".bak", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The backup file path must end with .bak.");
        }

        return fullPath;
    }

    /// <summary>
    /// Rejects characters that must never be allowed into the T-SQL literal.
    /// </summary>
    private static void EnsureSafePathCharacters(string path, string label)
    {
        if (path.Contains('\''))
        {
            throw new InvalidOperationException($"The {label} must not contain a single quote (').");
        }

        if (path.Contains(';'))
        {
            throw new InvalidOperationException($"The {label} must not contain a semicolon (;).");
        }

        if (path.Contains("--", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"The {label} must not contain two consecutive hyphens (--).");
        }

        if (path.Any(char.IsControl))
        {
            throw new InvalidOperationException($"The {label} must not contain control characters.");
        }
    }

    /// <summary>
    /// Keeps the newest BackupRetentionCount DBClinic_*.bak files and deletes
    /// the rest. Returns how many files remain and how many were deleted.
    /// </summary>
    private (int Kept, int Deleted) RotateBackups(string folder)
    {
        // Always keep at least the backup that was just created.
        int retention = Math.Max(1, _options.BackupRetentionCount);

        var backups = new DirectoryInfo(folder)
            .GetFiles($"{BackupPrefix}*.bak", SearchOption.TopDirectoryOnly)
            .OrderByDescending(file => file.LastWriteTimeUtc)
            .ThenByDescending(file => file.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        int deleted = 0;

        foreach (var oldBackup in backups.Skip(retention))
        {
            try
            {
                oldBackup.Delete();
                deleted++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A locked/read-only old file should not fail the whole backup.
                _logger.LogWarning(ex, "Could not delete old backup file {BackupFile}.", oldBackup.FullName);
            }
        }

        int kept = backups.Count - deleted;
        return (kept, deleted);
    }
}
