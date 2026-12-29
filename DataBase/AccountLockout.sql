/* ============================================================
   Medvero — Account Lockout (Gap 2: second layer against brute force)
   Run this script in SSMS against the DBClinic database.
   It is IDEMPOTENT: safe to run more than once.
   Requires SQL Server 2016 SP1+ (uses CREATE OR ALTER).

   Design choice: two new columns on dbo.Users instead of a separate
   table. One account = one row, so the lockout state lives right next
   to the account and is loaded with it (no joins, no orphan rows).
   ============================================================ */

USE [DBClinic];
GO

/* ------------------------------------------------------------
   1) Users.FailedLoginCount  (consecutive wrong passwords, resets on success)
   ------------------------------------------------------------ */
IF COL_LENGTH(N'dbo.Users', N'FailedLoginCount') IS NULL
BEGIN
    ALTER TABLE dbo.Users
        ADD FailedLoginCount INT NOT NULL
            CONSTRAINT DF_Users_FailedLoginCount DEFAULT (0);
END
GO

/* ------------------------------------------------------------
   2) Users.LockedUntil  (UTC time when the lock ends, NULL = not locked)
   ------------------------------------------------------------ */
IF COL_LENGTH(N'dbo.Users', N'LockedUntil') IS NULL
BEGIN
    ALTER TABLE dbo.Users
        ADD LockedUntil DATETIME2 NULL;
END
GO

/* ------------------------------------------------------------
   3) SP: Get_AccountLockout
   Returns the current lockout state of one account.
   ------------------------------------------------------------ */
CREATE OR ALTER PROCEDURE usr.Get_AccountLockout
    @ID INT
AS
BEGIN
    SET NOCOUNT ON;

    SELECT FailedLoginCount, LockedUntil
    FROM dbo.Users
    WHERE ID = @ID;
END
GO

/* ------------------------------------------------------------
   4) SP: Increment_FailedLogin
   Counts one wrong password. When the counter reaches
   @MaxFailedAttempts, the account is locked for @LockoutMinutes.
   All in one atomic transaction (UPDLOCK) so parallel guesses on
   several servers cannot skip a count.
   Returns the new FailedLoginCount and LockedUntil.
   ------------------------------------------------------------ */
CREATE OR ALTER PROCEDURE usr.Increment_FailedLogin
    @ID               INT,
    @MaxFailedAttempts INT = 5,
    @LockoutMinutes   INT = 15
AS
BEGIN
    SET NOCOUNT ON;

    IF @MaxFailedAttempts IS NULL OR @MaxFailedAttempts < 1 SET @MaxFailedAttempts = 5;
    IF @LockoutMinutes IS NULL OR @LockoutMinutes < 1 SET @LockoutMinutes = 15;

    DECLARE @Now DATETIME2 = SYSUTCDATETIME();
    DECLARE @FailedLoginCount INT;
    DECLARE @LockedUntil DATETIME2;

    BEGIN TRANSACTION;

    SELECT @FailedLoginCount = FailedLoginCount,
           @LockedUntil = LockedUntil
    FROM dbo.Users WITH (UPDLOCK, ROWLOCK)
    WHERE ID = @ID;

    IF @FailedLoginCount IS NOT NULL
    BEGIN
        -- An expired lockout starts a fresh count from zero.
        IF @LockedUntil IS NOT NULL AND @LockedUntil <= @Now
        BEGIN
            SET @FailedLoginCount = 0;
            SET @LockedUntil = NULL;
        END

        -- Only count the failure while the account is not locked.
        -- (If it is already locked, leave the existing lock untouched.)
        IF @LockedUntil IS NULL
        BEGIN
            SET @FailedLoginCount = @FailedLoginCount + 1;

            -- Reaching the limit starts a new lockout window.
            IF @FailedLoginCount >= @MaxFailedAttempts
                SET @LockedUntil = DATEADD(MINUTE, @LockoutMinutes, @Now);

            UPDATE dbo.Users
            SET FailedLoginCount = @FailedLoginCount,
                LockedUntil = @LockedUntil
            WHERE ID = @ID;
        END
    END

    COMMIT TRANSACTION;

    SELECT FailedLoginCount, LockedUntil
    FROM dbo.Users
    WHERE ID = @ID;
END
GO

/* ------------------------------------------------------------
   5) SP: Reset_FailedLogins
   Called after a successful login (or when an admin unlocks the
   account): counter back to 0 and LockedUntil cleared.
   NOTE: no SET NOCOUNT ON, so ExecuteNonQuery() in C# gets the
         affected row count (1 = reset worked).
   ------------------------------------------------------------ */
CREATE OR ALTER PROCEDURE usr.Reset_FailedLogins
    @ID INT
AS
BEGIN
    UPDATE dbo.Users
    SET FailedLoginCount = 0,
        LockedUntil = NULL
    WHERE ID = @ID;
END
GO

/* ------------------------------------------------------------
   6) SP: Lock_Account
   Explicitly locks an account for @LockoutMinutes minutes
   (for example if an administrator wants to lock it by hand).
   NOTE: no SET NOCOUNT ON, so ExecuteNonQuery() in C# gets the
         affected row count.
   ------------------------------------------------------------ */
CREATE OR ALTER PROCEDURE usr.Lock_Account
    @ID             INT,
    @LockoutMinutes INT = 15
AS
BEGIN
    IF @LockoutMinutes IS NULL OR @LockoutMinutes < 1 SET @LockoutMinutes = 15;

    UPDATE dbo.Users
    SET LockedUntil = DATEADD(MINUTE, @LockoutMinutes, SYSUTCDATETIME())
    WHERE ID = @ID;
END
GO

/* ------------------------------------------------------------
   Optional check (run manually when testing):
   ------------------------------------------------------------
   SELECT ID, UserName, FailedLoginCount, LockedUntil FROM dbo.Users;
   ------------------------------------------------------------ */
