/* ============================================================
   Medvero — Email (SMTP) Settings
   Run this script in SSMS against the DBClinic database.
   It is IDEMPOTENT: safe to run more than once.
   Requires SQL Server 2016 SP1+ (uses CREATE OR ALTER).
   ============================================================ */

USE [DBClinic];
GO

/* ------------------------------------------------------------
   1) TABLE: dbo.EmailSettings
   Single-row table: the application always stores the settings
   under ID = 1 (UPDATE if that row exists, otherwise INSERT).
   ------------------------------------------------------------ */
IF OBJECT_ID(N'dbo.EmailSettings', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.EmailSettings
    (
        ID                INT           NOT NULL CONSTRAINT PK_EmailSettings PRIMARY KEY,
        Host              NVARCHAR(255) NOT NULL CONSTRAINT DF_EmailSettings_Host DEFAULT (N''),
        Port              INT           NOT NULL CONSTRAINT DF_EmailSettings_Port DEFAULT (587),
        EnableSsl         BIT           NOT NULL CONSTRAINT DF_EmailSettings_EnableSsl DEFAULT (1),
        UserName          NVARCHAR(255) NOT NULL CONSTRAINT DF_EmailSettings_UserName DEFAULT (N''),
        PasswordEncrypted NVARCHAR(MAX) NOT NULL CONSTRAINT DF_EmailSettings_Password DEFAULT (N''),
        FromEmail         NVARCHAR(255) NOT NULL CONSTRAINT DF_EmailSettings_FromEmail DEFAULT (N''),
        FromName          NVARCHAR(150) NOT NULL CONSTRAINT DF_EmailSettings_FromName DEFAULT (N''),
        UpdatedAt         DATETIME2     NOT NULL CONSTRAINT DF_EmailSettings_UpdatedAt DEFAULT (SYSUTCDATETIME())
    );
END
GO

/* ------------------------------------------------------------
   2) SP: Ensure_EmailSettingsTable
   Creates the table when it is missing. The C# data-access
   class calls this before reading or saving, so the feature
   still works on an existing database even if this script has
   not been run yet. Same body as section 1 on purpose.
   ------------------------------------------------------------ */
CREATE OR ALTER PROCEDURE dbo.Ensure_EmailSettingsTable
AS
BEGIN
    SET NOCOUNT ON;

    IF OBJECT_ID(N'dbo.EmailSettings', N'U') IS NULL
    BEGIN
        CREATE TABLE dbo.EmailSettings
        (
            ID                INT           NOT NULL CONSTRAINT PK_EmailSettings PRIMARY KEY,
            Host              NVARCHAR(255) NOT NULL CONSTRAINT DF_EmailSettings_Host DEFAULT (N''),
            Port              INT           NOT NULL CONSTRAINT DF_EmailSettings_Port DEFAULT (587),
            EnableSsl         BIT           NOT NULL CONSTRAINT DF_EmailSettings_EnableSsl DEFAULT (1),
            UserName          NVARCHAR(255) NOT NULL CONSTRAINT DF_EmailSettings_UserName DEFAULT (N''),
            PasswordEncrypted NVARCHAR(MAX) NOT NULL CONSTRAINT DF_EmailSettings_Password DEFAULT (N''),
            FromEmail         NVARCHAR(255) NOT NULL CONSTRAINT DF_EmailSettings_FromEmail DEFAULT (N''),
            FromName          NVARCHAR(150) NOT NULL CONSTRAINT DF_EmailSettings_FromName DEFAULT (N''),
            UpdatedAt         DATETIME2     NOT NULL CONSTRAINT DF_EmailSettings_UpdatedAt DEFAULT (SYSUTCDATETIME())
        );
    END
END
GO

/* ------------------------------------------------------------
   3) SP: Get_EmailSettings
   Returns the single settings row for the given ID, or no row
   at all when nothing has been saved yet (C# then returns null
   and falls back to appsettings.json).
   ------------------------------------------------------------ */
CREATE OR ALTER PROCEDURE dbo.Get_EmailSettings
    @ID INT
AS
BEGIN
    SET NOCOUNT ON;

    SELECT
        Host,
        Port,
        EnableSsl,
        UserName,
        PasswordEncrypted,
        FromEmail,
        FromName
    FROM dbo.EmailSettings
    WHERE ID = @ID;
END
GO

/* ------------------------------------------------------------
   4) SP: Save_EmailSettings
   Upsert: updates the row when it exists, otherwise inserts it.
   NOTE: no SET NOCOUNT ON here, so ExecuteNonQuery() in C#
         receives the affected row count (1) and returns true.
   ------------------------------------------------------------ */
CREATE OR ALTER PROCEDURE dbo.Save_EmailSettings
    @ID                INT,
    @Host              NVARCHAR(255),
    @Port              INT,
    @EnableSsl         BIT,
    @UserName          NVARCHAR(255),
    @PasswordEncrypted NVARCHAR(MAX),
    @FromEmail         NVARCHAR(255),
    @FromName          NVARCHAR(150)
AS
BEGIN
    IF EXISTS (SELECT 1 FROM dbo.EmailSettings WHERE ID = @ID)
    BEGIN
        UPDATE dbo.EmailSettings
        SET Host = @Host,
            Port = @Port,
            EnableSsl = @EnableSsl,
            UserName = @UserName,
            PasswordEncrypted = @PasswordEncrypted,
            FromEmail = @FromEmail,
            FromName = @FromName,
            UpdatedAt = SYSUTCDATETIME()
        WHERE ID = @ID;
    END
    ELSE
    BEGIN
        INSERT INTO dbo.EmailSettings
            (ID, Host, Port, EnableSsl, UserName, PasswordEncrypted, FromEmail, FromName)
        VALUES
            (@ID, @Host, @Port, @EnableSsl, @UserName, @PasswordEncrypted, @FromEmail, @FromName);
    END
END
GO

/* ------------------------------------------------------------
   Optional check: the stored settings (run manually when testing)
   ------------------------------------------------------------
   EXEC dbo.Get_EmailSettings @ID = 1;
   ------------------------------------------------------------ */
