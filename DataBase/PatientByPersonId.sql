/* ============================================================
   Medvero — Patient lookup by PersonID (Gap 1: ownership checks)
   Run this script in SSMS against the DBClinic database.
   It is IDEMPOTENT: safe to run more than once.
   Requires SQL Server 2016 SP1+ (uses CREATE OR ALTER).

   The JWT only stores the PersonID claim. To check whether a logged-in
   Patient owns a record, the API must translate PersonID -> Patient.ID,
   which this stored procedure does.
   ============================================================ */

USE [DBClinic];
GO

CREATE OR ALTER PROCEDURE pat.Get_PatientByPersonID
    @PersonID INT
AS
BEGIN
    SET NOCOUNT ON;

    SELECT ID, Notes, PersonID, Status, Age
    FROM dbo.Patients
    WHERE PersonID = @PersonID;
END
GO

/* ------------------------------------------------------------
   Optional check (run manually when testing):
   ------------------------------------------------------------
   EXEC pat.Get_PatientByPersonID @PersonID = 7;
   ------------------------------------------------------------ */
