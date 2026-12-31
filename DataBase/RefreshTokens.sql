/* ============================================================
   Medvero - Refresh Tokens
   Run this script in SSMS against the DBClinic database.
   It is IDEMPOTENT: safe to run more than once.
   Requires SQL Server 2016 SP1+ (uses CREATE OR ALTER).
   ============================================================ */

USE [DBClinic];
GO

/* ------------------------------------------------------------
   1) TABLE: dbo.RefreshTokens
   ------------------------------------------------------------ */
IF OBJECT_ID(N'dbo.RefreshTokens', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.RefreshTokens (
        ID              INT IDENTITY(1,1) NOT NULL
                            CONSTRAINT PK_RefreshTokens PRIMARY KEY,
        UserID          INT               NOT NULL,
        Token           NVARCHAR(1000)    NOT NULL,
        ExpiresAt       DATETIME          NOT NULL,
        CreatedAt       DATETIME          NULL
                            CONSTRAINT DF_RefreshTokens_CreatedAt DEFAULT (GETDATE()),
        RevokedAt       DATETIME          NULL,
        ReplacedByToken NVARCHAR(1000)    NULL,
        CONSTRAINT FK_RefreshTokens_Users
            FOREIGN KEY (UserID) REFERENCES dbo.Users(ID)
    );
END
GO

/* ------------------------------------------------------------
   2) INDEXES
      Created separately so an existing table is also repaired.
   ------------------------------------------------------------ */
IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = N'IX_RefreshTokens_Token'
      AND object_id = OBJECT_ID(N'dbo.RefreshTokens')
)
BEGIN
    CREATE NONCLUSTERED INDEX IX_RefreshTokens_Token
        ON dbo.RefreshTokens (Token);
END
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = N'IX_RefreshTokens_UserID'
      AND object_id = OBJECT_ID(N'dbo.RefreshTokens')
)
BEGIN
    CREATE NONCLUSTERED INDEX IX_RefreshTokens_UserID
        ON dbo.RefreshTokens (UserID);
END
GO

/* ------------------------------------------------------------
   3) SP: Insert_RefreshToken
      Inserts one refresh token and returns its new ID.
   ------------------------------------------------------------ */
CREATE OR ALTER PROCEDURE [dbo].[Insert_RefreshToken]
    @UserID INT,
    @Token NVARCHAR(500),
    @ExpiresAt DATETIME,
    @NewID INT OUTPUT
AS
BEGIN
    SET NOCOUNT ON;

    INSERT INTO dbo.RefreshTokens (UserID, Token, ExpiresAt)
    VALUES (@UserID, @Token, @ExpiresAt);

    SET @NewID = SCOPE_IDENTITY();
END
GO

/* ------------------------------------------------------------
   4) SP: Get_RefreshTokenByToken
   ------------------------------------------------------------ */
CREATE OR ALTER PROCEDURE [dbo].[Get_RefreshTokenByToken]
    @Token NVARCHAR(500)
AS
BEGIN
    SET NOCOUNT ON;

    SELECT ID, UserID, Token, ExpiresAt, CreatedAt, RevokedAt
    FROM dbo.RefreshTokens
    WHERE Token = @Token;
END
GO

/* ------------------------------------------------------------
   5) SP: Revoke_RefreshToken
   ------------------------------------------------------------ */
CREATE OR ALTER PROCEDURE [dbo].[Revoke_RefreshToken]
    @ID INT
AS
BEGIN
    SET NOCOUNT ON;

    UPDATE dbo.RefreshTokens
    SET RevokedAt = GETDATE()
    WHERE ID = @ID AND RevokedAt IS NULL;
END
GO

/* ------------------------------------------------------------
   6) SP: RevokeAll_RefreshTokensForUser
   ------------------------------------------------------------ */
CREATE OR ALTER PROCEDURE [dbo].[RevokeAll_RefreshTokensForUser]
    @UserID INT
AS
BEGIN
    SET NOCOUNT ON;

    UPDATE dbo.RefreshTokens
    SET RevokedAt = GETDATE()
    WHERE UserID = @UserID AND RevokedAt IS NULL;
END
GO

/* ------------------------------------------------------------
   7) SP: DeleteExpired_RefreshTokens
      Deletes expired and already-revoked refresh tokens.
   ------------------------------------------------------------ */
CREATE OR ALTER PROCEDURE [dbo].[DeleteExpired_RefreshTokens]
AS
BEGIN
    SET NOCOUNT ON;

    DELETE FROM dbo.RefreshTokens
    WHERE ExpiresAt < GETDATE() OR RevokedAt IS NOT NULL;
END
GO
