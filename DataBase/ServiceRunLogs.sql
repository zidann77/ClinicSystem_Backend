/* ============================================================
   Medvero - Maintenance Service run logs
   Run this script in SSMS against the ClinicSystem_Backend
   database (DBClinic). It is IDEMPOTENT: safe to run more than once.
   Requires SQL Server 2016 SP1+ (uses CREATE OR ALTER).
   ============================================================ */

USE [DBClinic];
GO

/* ------------------------------------------------------------
   1) TABLE: dbo.ServiceRunLogs
      One row is written for every maintenance task run.
      RunAt is stored in UTC by SQL Server; task scheduling uses
      local server time in the worker service.
   ------------------------------------------------------------ */
IF OBJECT_ID(N'dbo.ServiceRunLogs', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ServiceRunLogs (
        ID         INT IDENTITY(1,1) PRIMARY KEY,
        TaskName   NVARCHAR(50)   NOT NULL,
        RunAt      DATETIME2      NOT NULL DEFAULT SYSUTCDATETIME(),
        DurationMs INT            NOT NULL DEFAULT 0,
        Success    BIT            NOT NULL DEFAULT 1,
        Message    NVARCHAR(500)  NULL
    );

    CREATE INDEX IX_ServiceRunLogs_RunAt ON dbo.ServiceRunLogs (RunAt);
END
GO

/* ------------------------------------------------------------
   2) SP: DeleteOld_ServiceRunLogs
      Deletes run-log rows older than @OlderThanDays (default 30)
      and returns the number of deleted rows to ExecuteNonQuery().
      NOTE: no SET NOCOUNT ON here, so the C# caller receives the
            affected row count from ExecuteNonQueryAsync().
   ------------------------------------------------------------ */
CREATE OR ALTER PROCEDURE dbo.DeleteOld_ServiceRunLogs
    @OlderThanDays INT = 30
AS
BEGIN
    IF @OlderThanDays IS NULL OR @OlderThanDays < 0
        SET @OlderThanDays = 30;

    DELETE FROM dbo.ServiceRunLogs
    WHERE RunAt < DATEADD(DAY, -@OlderThanDays, SYSUTCDATETIME());
END
GO

/* ------------------------------------------------------------
   Optional manual checks (do not run as part of deployment):
   SELECT name FROM sys.tables WHERE name = N'ServiceRunLogs';
   SELECT name FROM sys.procedures WHERE name = N'DeleteOld_ServiceRunLogs';
   SELECT TOP (20) * FROM dbo.ServiceRunLogs ORDER BY ID DESC;
   ------------------------------------------------------------ */
