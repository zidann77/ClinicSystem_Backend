namespace Medvero.Maintenance.Options;

/// <summary>
/// Strongly typed binding for the "Maintenance" section of appsettings.json.
/// The initializers are the defaults used when a setting is omitted.
/// </summary>
public sealed class MaintenanceOptions
{
    public const string SectionName = "Maintenance";

    /// <summary>Absolute folder where DBClinic_*.bak backup files are written.</summary>
    public string BackupFolder { get; set; } = @"C:\MedveroBackups";

    /// <summary>Number of newest backup files to keep after each backup.</summary>
    public int BackupRetentionCount { get; set; } = 14;

    /// <summary>Local server hour (0-23) at or after which the daily backup runs.</summary>
    public int BackupHour { get; set; } = 2;

    /// <summary>Rows in dbo.SecurityLogs older than this many days are deleted.</summary>
    public int SecurityLogsRetentionDays { get; set; } = 90;

    /// <summary>Rows in dbo.ServiceRunLogs older than this many days are deleted.</summary>
    public int ServiceRunLogsRetentionDays { get; set; } = 30;
}
