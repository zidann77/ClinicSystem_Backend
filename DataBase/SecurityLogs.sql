/* ============================================================
   Medvero — Security Audit Logs (Priority 2 · Task 2)
   Run this script in SSMS against the DBClinic database.
   It is IDEMPOTENT: safe to run more than once.
   Requires SQL Server 2016 SP1+ (uses CREATE OR ALTER).
   ============================================================ */

USE [DBClinic];
GO

/* ------------------------------------------------------------
   1) TABLE: dbo.SecurityLogs
   ------------------------------------------------------------ */
IF OBJECT_ID(N'dbo.SecurityLogs', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.SecurityLogs (
        ID        INT IDENTITY(1,1) PRIMARY KEY,
        EventType NVARCHAR(50)  NOT NULL,
        UserID    INT           NULL,
        Username  NVARCHAR(100) NULL,      -- used for failed logins where the user (or UserID) is unknown
        IPAddress NVARCHAR(45)  NOT NULL,  -- enough for IPv4 and IPv6
        [Timestamp] DATETIME    NOT NULL DEFAULT GETDATE(),
        Details   NVARCHAR(500) NULL,
        INDEX IX_SecurityLogs_Timestamp ([Timestamp]),
        INDEX IX_SecurityLogs_EventType (EventType)
    );
END
GO

/* ------------------------------------------------------------
   2) SP: Insert_SecurityLog
      Inserts one audit row and returns the new ID via @NewID.
   ------------------------------------------------------------ */
CREATE OR ALTER PROCEDURE dbo.Insert_SecurityLog
    @EventType NVARCHAR(50),
    @UserID    INT          = NULL,
    @Username  NVARCHAR(100) = NULL,
    @IPAddress NVARCHAR(45),
    @Details   NVARCHAR(500) = NULL,
    @NewID     INT OUTPUT
AS
BEGIN
    SET NOCOUNT ON;

    INSERT INTO dbo.SecurityLogs (EventType, UserID, Username, IPAddress, Details)
    VALUES (
        LEFT(@EventType, 50),
        @UserID,
        LEFT(@Username, 100),
        LEFT(ISNULL(NULLIF(LTRIM(RTRIM(@IPAddress)), N''), N'unknown'), 45),
        LEFT(@Details, 500)
    );

    SET @NewID = CAST(SCOPE_IDENTITY() AS INT);
END
GO

/* ------------------------------------------------------------
   3) SP: GetRecent_SecurityLogs
      Newest first. @Count is clamped to 1..1000 (default 100).
   ------------------------------------------------------------ */
CREATE OR ALTER PROCEDURE dbo.GetRecent_SecurityLogs
    @Count INT = 100
AS
BEGIN
    SET NOCOUNT ON;

    IF @Count IS NULL OR @Count <= 0
        SET @Count = 100;
    IF @Count > 1000
        SET @Count = 1000;

    SELECT TOP (@Count)
        ID,
        EventType,
        UserID,
        Username,
        IPAddress,
        [Timestamp],
        Details
    FROM dbo.SecurityLogs
    ORDER BY ID DESC;
END
GO

/* ------------------------------------------------------------
   4) SP: DeleteOld_SecurityLogs
      Deletes rows older than @OlderThanDays (default 90)
      and returns the number of deleted rows.
      NOTE: no SET NOCOUNT ON here, so ExecuteNonQuery() in C#
            receives the deleted row count.
   ------------------------------------------------------------ */
CREATE OR ALTER PROCEDURE dbo.DeleteOld_SecurityLogs
    @OlderThanDays INT = 90
AS
BEGIN
    IF @OlderThanDays IS NULL OR @OlderThanDays < 0
        SET @OlderThanDays = 90;

    DELETE FROM dbo.SecurityLogs
    WHERE [Timestamp] < DATEADD(DAY, -@OlderThanDays, GETDATE());
END
GO

/* ------------------------------------------------------------
   Optional check: the newest rows (run manually when testing)
   ------------------------------------------------------------
   SELECT TOP (10) * FROM dbo.SecurityLogs ORDER BY ID DESC;
   ------------------------------------------------------------ */
