# Medvero - Clinic Management Backend

Backend-only repository for the Medvero clinic management system: an **ASP.NET Core 8 Web API** backed by **SQL Server** (`DBClinic`) and a separate **.NET 8 Worker Service** (`Medvero.Maintenance`) for database backups and cleanup. The paired frontend is a separate repository (`ClinicWeb`), a no-build vanilla JavaScript single-page app that consumes this API.

> This README describes the repository as it actually exists today: verified paths, endpoints, configuration, SQL scripts, and known gaps. The backend is a standalone Git repository (`ClinicSystem_Backend`), not the nested `Medvero/BackendClinicProject/` layout referenced by older notes. Some helper documents (`DEPLOYMENT.md`, `SECURITY_NOTES.md`) predate the current code and contain stale statements; see [Related Documentation](#18-related-repositories-and-documentation).

**`.NET 8` | `ASP.NET Core Web API` | `SQL Server (ADO.NET)` | `JWT Bearer + Refresh Tokens` | `Worker Service`**

---

## Table of Contents

1. [Overview](#1-overview)
2. [Features](#2-features)
3. [Tech Stack](#3-tech-stack)
4. [Architecture](#4-architecture)
5. [Project Structure](#5-project-structure)
6. [Prerequisites](#6-prerequisites)
7. [Getting Started](#7-getting-started)
8. [Configuration Reference](#8-configuration-reference)
9. [Authentication and Tokens](#9-authentication-and-tokens)
10. [API Reference](#10-api-reference)
11. [Database Reference](#11-database-reference)
12. [Security and Audit](#12-security-and-audit)
13. [Maintenance Worker](#13-maintenance-worker)
14. [Deployment](#14-deployment)
15. [Testing and Verification Status](#15-testing-and-verification-status)
16. [Limitations and Known Gaps](#16-limitations-and-known-gaps)
17. [Troubleshooting](#17-troubleshooting)
18. [Related Repositories and Documentation](#18-related-repositories-and-documentation)
19. [License](#19-license)

---

## 1. Overview

`ClinicSystem_Backend` provides:

- JWT-authenticated REST endpoints for **People, Patients, Doctors, Appointments, Medical Records, Invoices, Users, Roles, Email Settings, and Notifications**.
- Account security features: PBKDF2 password hashing, a database-backed account lockout, per-IP rate limiting on auth endpoints, refresh tokens with rotation, a demo in-memory password-reset flow, and an audit trail in `dbo.SecurityLogs`.
- Admin-only SMTP configuration and plain-text email notifications to registered users.
- A separate Windows-capable maintenance worker (`Medvero.Maintenance`) that runs daily database backups, rotates old `.bak` files, and cleans up expired refresh tokens and old log rows.
- SQL setup scripts under `DataBase/` (manual execution; there is no migration framework).

The solution targets `net8.0`, uses controllers and static business/data-access classes, and currently builds with `dotnet build BackendClinicProject.sln` (0 errors in the checked-in tree). There are **no automated test projects** and **no CI workflow** in the repository.

---

## 2. Features

### Authentication and Account Management

- **JWT access tokens** signed with HMAC-SHA256. Issuer, audience, lifetime, and signing key are validated on every request.
- **JWT claims** set by `GlobalClasses/clsJWT.cs`: `NameIdentifier` (user ID), `Name` (username), `Role` (derived from numeric `RoleID`, see [Role mapping](#role-mapping-and-authorization)), and custom `PersonID`.
- **Refresh tokens**: 64 random bytes rendered as 128-hex-character strings, valid for 7 days, stored in `dbo.RefreshTokens`. A successful `POST /api/Auth/refresh` revokes the old token and issues a new JWT and refresh token.
- **Account lockout**: 5 consecutive wrong passwords lock the account for 15 minutes. State is stored in `dbo.Users.FailedLoginCount` and `dbo.Users.LockedUntil` (UTC), so it survives API restarts. While locked, login returns `423 Locked` with `Retry-After`.
- **Deactivated accounts** are rejected with `403` on login only after the password is verified.
- **Password hashing**: PBKDF2-SHA256 via `Rfc2898DeriveBytes` (16-byte random salt, 10,000 iterations, 32-byte hash), stored as `base64(salt):base64(hash)`. Comparison uses `CryptographicOperations.FixedTimeEquals`.
- **Forgot/reset password (demo)**: a 6-digit code valid for 10 minutes and up to 5 verification attempts, held in an in-memory `ConcurrentDictionary`. The code is **returned in the API response** (`"demo": true`) and is **not sent by email**. It is lost on restart and is not shared between instances.
- **Change password** for any authenticated user: requires the current password and a new password of at least 8 characters, different from the current one.
- **Rate limiting** on auth endpoints: fixed 1-minute window per client IP, implemented with ASP.NET Core rate limiting. Rejections return `429` with `Retry-After: 60`, a JSON message, and a `RateLimitExceeded` audit row.

| Endpoint | Policy | Limit |
|---|---|---|
| `POST /api/Auth/login` | `LoginPolicy` | 5 requests / minute / IP |
| `POST /api/Auth/refresh` | `RefreshPolicy` | 10 requests / minute / IP |
| `POST /api/Auth/forgot-password` | `ForgotPasswordPolicy` | 3 requests / minute / IP |
| `POST /api/Auth/reset-password` | `ResetPasswordPolicy` | 5 requests / minute / IP |

### Clinic Modules

- **People**: central person registry; first name, second name, last name, phone, and email. Phone/email are encrypted by the data-access layer before storage and decrypted on read.
- **Patients**: linked to an existing person; status, age, notes. A duplicate patient for the same `PersonID` is rejected with `409` by the controller (via a stored procedure).
- **Doctors**: linked to an existing person; specialization, notes, availability. A duplicate doctor for the same `PersonID` is rejected with `409` by the controller (via a stored procedure).
- **Appointments**: patient, doctor, date, status, notes, optional medical-record and invoice links. Business status values in `clsAppointment`: `Pending = 1`, `Cancelled = 2`, `Completed = 3`.
- **Medical Records**: linked to an appointment; diagnosis, prescription, notes.
- **Invoices**: date, amount, payment method, status. Business values in `clsInvoice`: payment method `NotSet = 0`, `Cash = 1`, `CreditCard = 2`, `Insurance = 3`; status `Pending = 1`, `Paid = 2`, `Cancelled = 3`, `Overdue = 4`.
- **Users and Roles**: admin management of accounts and role rows.

### Email and Notifications (Admin Only)

- **Email settings** stored in the single-row `dbo.EmailSettings` table (always `ID = 1`). The SMTP password is encrypted with AES before storage and is never returned by the API; the client sees `hasPassword` and `configured` instead.
- Database settings take precedence over the `Smtp` section in `appsettings.json`. The API supports testing the SMTP configuration by sending a test message.
- **Email Users** sends plain-text email (recipients in BCC) to email addresses that belong to existing users only; subject is limited to 150 characters and message to 2,000 characters; maximum 100 recipients.
- SMTP sends use `System.Net.Mail.SmtpClient` with a 25-second timeout. Port `465` with SSL enabled is explicitly rejected (use port `587` with STARTTLS).

### Audit and Operations

- **Audit trail** in `dbo.SecurityLogs` with **37 event types**: 10 authentication/account events, 24 CRUD events (8 entities x Created/Updated/Deleted), and 3 admin events. Audit write failures are swallowed so they never break the main request.
- **Production hardening in `Program.cs`**: Swagger UI is registered and mapped only in `Development`; non-Development environments get a global exception handler returning `{ "message": "An error occurred." }`, HSTS, explicit CORS origins, and HTTPS redirection is always registered.
- **Maintenance Worker** (`Medvero.Maintenance`): daily full backup of `DBClinic` with retention rotation, plus 55-minute cleanup cycles for expired refresh tokens, old security logs, and old service-run logs. Every run is logged to `dbo.ServiceRunLogs`.

---

## 3. Tech Stack

| Layer | Technology | Verified Details |
|---|---|---|
| Runtime | ASP.NET Core Web API | `net8.0`; SDK-style project `BackendClinicProject.csproj` |
| API surface | MVC controllers | `[ApiController]`, `[Route("api/[controller]")]`, Swashbuckle |
| API docs | Swashbuckle.AspNetCore | `6.6.2`; Swagger UI mapped only when environment is `Development` |
| Authentication | `Microsoft.AspNetCore.Authentication.JwtBearer` | `8.0.0` |
| JWT | `System.IdentityModel.Tokens.Jwt`, `Microsoft.IdentityModel.Tokens` | `8.16.0` |
| Data access | `Microsoft.Data.SqlClient` | `7.0.1`; ADO.NET, mostly stored procedures, one inline parameterized password `UPDATE`, no ORM |
| Password hashing | `Rfc2898DeriveBytes` (PBKDF2) | SHA-256, 16-byte salt, 10,000 iterations, 32-byte hash (`SecurityLayer/clsPasswordHasher.cs`) |
| AES encryption | `System.Security.Cryptography.Aes` | AES-CBC with random IV; key = SHA-256 of UTF-8 passphrase; stored as `base64(iv):base64(ciphertext)` |
| API exception logging | Windows Event Log via `System.Diagnostics.EventLog` | `GlobalClasses/clsLogger.cs`, source `ClinicSystemAPI`; logs `Console.WriteLine` on failure |
| Maintenance worker | .NET Worker Service + `Microsoft.Extensions.Hosting` | `8.0.0`; `Microsoft.Extensions.Hosting.WindowsServices` `8.0.0`; service name `MedveroMaintenance` |
| Database | SQL Server database `DBClinic` | Base script generated from SQL Server 2022 (`COMPATIBILITY_LEVEL = 160`); feature scripts use `CREATE OR ALTER` (SQL Server 2016 SP1+) |
| Frontend (separate repo) | Vanilla JavaScript SPA | `ClinicWeb`; default API base `https://localhost:7037/api` |

---

## 4. Architecture

```
ClinicWeb (browser SPA)                 Medvero.Maintenance (Worker Service)
        |                                           |
        | HTTPS / JSON + Bearer JWT                 | SQL Server connection
        v                                           v
ASP.NET Core 8 Web API  ----------------------->  SQL Server DBClinic
  Controllers -> Business Logic -> Data Access     tables, views, stored procedures
        \             \               /
         \             ClinicDTO ----+
          \            SecurityLayer (PBKDF2, AES)
           GlobalClasses (JWT creation, Event Log logger)
```

### Backend layers

```
Controllers (HTTP, authorization attributes, ownership checks, audit calls)
    -> ClinicBusinessLogic (entity/static classes: rules, hashing, lockout, token creation)
        -> ClinicDataAccess (static ADO.NET classes calling stored procedures)
            -> SQL Server DBClinic
ClinicDTO: request/response/data-transfer objects shared across projects
SecurityLayer: PBKDF2 password hasher, AES encryption helper, config key helper
GlobalClasses: clsJWT, clsLogger
Services: EmailService, EmailSettingsService (DI-registered as scoped)
```

Important architectural facts:

- There is **no Repository pattern**, no Unit of Work, no EF Core, and no DI registration for the business or data-access layers. `Program.cs` sets a static connection string on `clsDataAccessSettings.ConnectionString` and configures `clsJWT` once at startup.
- Data access uses `Microsoft.Data.SqlClient` directly. Nearly all calls use `CommandType.StoredProcedure`; the exception is `ClinicDataAccess/clsUserDataAccess.cs`, where `UpdateUserPassword` runs the inline parameterized statement `UPDATE dbo.Users SET Password = @Password WHERE ID = @ID`.
- Most controller and business classes are static or manually constructed; only `EmailSettingsService`, `EmailService`, and the maintenance worker services use DI.
- The API project (`BackendClinicProject.csproj`) references `ClinicBusinessLogic` and `ClinicDTO`; `ClinicBusinessLogic` references `ClinicDataAccess` and `ClinicDTO`; `ClinicDataAccess` references `ClinicDTO` and `SecurityLayer`. `Medvero.Maintenance` is independent of the API project and is included only in the solution.

### Request pipeline order (`Program.cs`)

1. `Development` only: `UseSwagger`, `UseSwaggerUI`
2. Non-`Development` only: `UseExceptionHandler` (logs the exception and writes `{ "message": "An error occurred." }`, HTTP 500), then `UseHsts`
3. `UseHttpsRedirection` (always)
4. `UseCors("ClinicApiCorsPolicy")`
5. `UseRouting`
6. `UseRateLimiter`
7. `UseAuthentication`
8. `UseAuthorization`
9. `MapControllers`

Startup configuration checks (before the app starts listening):

- `JWT:SECRET_KEY` must be present and at least 32 UTF-8 bytes, otherwise startup throws `InvalidOperationException` (`JWT configuration error`). `clsJWT.Configure` repeats the validation.
- `ConnectionStrings:DefaultConnection` must be non-empty, otherwise startup throws `ConnectionStrings:DefaultConnection is not configured`.
- In non-Development environments, if `Cors:AllowedOrigins` is empty, startup throws `CORS configuration error`. **Caveat:** the tracked `appsettings.Production.json` already contains one placeholder origin, so this check does not fire unless that placeholder is removed and replaced with an empty list.

CORS behavior:

- `Development`: `AllowAnyOrigin()`, `AllowAnyHeader()`, `AllowAnyMethod()`.
- Non-`Development`: `WithOrigins(...)` using the exact entries from `Cors:AllowedOrigins`; methods and headers are still any.

---

## 5. Project Structure

```
ClinicSystem_Backend/                      repository root (separate backend repo)
|-- BackendClinicProject.sln               solution: 6 projects
|-- BackendClinicProject.csproj             Web API project (net8.0)
|-- BackendClinicProject.http               default WeatherForecast template request; not API documentation
|-- Program.cs                              startup checks, DI for email services, auth, CORS, rate limiting, pipeline
|-- appsettings.json                        logging, Security:EncryptionKey placeholder, empty Smtp fallback
|-- appsettings.Development.json            TRACKED in Git despite .gitignore -- contains local dev connection string and JWT key
|-- appsettings.Production.json             committed placeholders: empty connection string/JWT key, CORS placeholder origin
|-- .env.example                            reference template only (no dotenv loader in the app)
|-- Properties/launchSettings.json          local profiles (`http`, `https`, `IIS Express`); tracked and includes a dev JWT key
|-- Controllers/
|   |-- AuthController.cs                   login, refresh, forgot-password, reset-password, change-password
|   |-- PeopleController.cs                 /api/People
|   |-- PatientController.cs                /api/Patient
|   |-- DoctorsController.cs                /api/Doctors
|   |-- AppointmentsController.cs           /api/Appointments
|   |-- MedicalRecordsController.cs         /api/MedicalRecords
|   |-- InvoicesController.cs               /api/Invoices
|   |-- UsersController.cs                  /api/Users
|   |-- RolesController.cs                  /api/Roles
|   |-- SettingsController.cs               /api/Settings (SMTP settings and test email)
|   |-- NotificationsController.cs          /api/Notifications (email status and send to users)
|-- ClinicDTO/                              DTO classes (LoginRequestDTO, UserDTO, PatientDTO, etc.)
|-- ClinicBusinessLogic/                    clsUser, clsPerson, clsPatient, clsDoctor, clsAppointment,
|                                           clsMedicalRecord, clsInvoice, clsRole, clsRefreshToken,
|                                           clsSecurityLog, clsEmailSettings
|-- ClinicDataAccess/                       static ADO.NET classes (cls*DataAccess.cs) + clsDataAccessSettings.cs
|-- SecurityLayer/                          clsPasswordHasher, clsAesEncryptionService, clsSecuritySettings
|-- GlobalClasses/                          clsJWT.cs, clsLogger.cs
|-- Services/                               EmailService.cs, EmailSettingsService.cs
|-- DataBase/
|   |-- Clinic_DataBase.sql                 base database, schemas, 8 tables, 3 views, 47 procedures (not idempotent)
|   |-- AccountLockout.sql                  Users lockout columns + 4 procedures
|   |-- SecurityLogs.sql                    SecurityLogs table + 3 procedures
|   |-- RefreshTokens.sql                   RefreshTokens table + indexes + 5 procedures
|   |-- EmailSettings.sql                   EmailSettings table + 3 procedures
|   |-- PatientByPersonId.sql               pat.Get_PatientByPersonID procedure
|   `-- ServiceRunLogs.sql                  ServiceRunLogs table + index + DeleteOld_ServiceRunLogs procedure
|-- Medvero.Maintenance/                    separate Worker Service project (net8.0)
|   |-- Program.cs                          worker host, fail-fast connection-string check, DI
|   |-- appsettings.json                    empty connection string + Maintenance defaults
|   |-- appsettings.Development.json        present locally but gitignored; not in a fresh clone
|   |-- Options/MaintenanceOptions.cs
|   |-- Services/DatabaseBackupService.cs
|   |-- Services/MaintenanceTasksService.cs
|   |-- Services/ServiceRunLogger.cs
|   |-- Services/SqlConnectionFactory.cs
|   `-- Workers/MaintenanceWorker.cs
|-- DEPLOYMENT.md                           deployment guide (Azure App Service + SWA and IIS); authored doc, no live deployment
|-- SECURITY_NOTES.md                       security notes; partially outdated against current code
|-- LICENSE.txt                             MIT (contains `[year] [fullname]` placeholders)
`-- README.md                               this file
```

Ignored/untracked build output and local state (`bin/`, `obj/`, `publish/`, `.vs/`, `*.user`) are not shown. `.github/` exists locally with an empty `workflows/` folder; no workflow files are checked in.

---

## 6. Prerequisites

- **.NET 8 SDK** (or a newer SDK capable of building `net8.0`; this tree was verified building locally with SDK `11.0.100` targeting `net8.0`). Also keep a .NET 8 runtime capable of running the built app.
- **SQL Server** with a database named **`DBClinic`** and permissions to create tables/procedures and run backups (for the worker). The base script was generated from SQL Server 2022 (compatibility level 160, default instance path `MSSQL16.MSSQLSERVER`); the feature scripts use `CREATE OR ALTER` and require SQL Server 2016 SP1 or newer.
- **SSMS**, Azure Data Studio, or `sqlcmd` to run the SQL scripts.
- Optional: Visual Studio 2022 / VS Code; a trusted ASP.NET Core HTTPS development certificate (`dotnet dev-certs https --trust`) if you use the HTTPS launch profile.
- Optional (worker only): a Windows Service host or console host, plus a SQL Server login with backup permission and a backup folder writable by the SQL Server service account.

---

## 7. Getting Started

### 7.1 Database setup

All scripts are under `DataBase/` and most assume the database name is **`DBClinic`** (hardcoded in `USE [DBClinic]` and in the maintenance backup command). Run them in this order:

| # | Script | What it creates | Safe to re-run? |
|---|---|---|---|
| 1 | `DataBase/Clinic_DataBase.sql` | `USE master`, `CREATE DATABASE [DBClinic]` (with hardcoded MDF/LDF paths for `MSSQL16.MSSQLSERVER`), compatibility level 160, schemas `app`, `doc`, `inv`, `med`, `pat`, `ppl`, `rol`, `usr`; 8 tables; 3 views; 47 stored procedures | **No.** `CREATE DATABASE` / `CREATE TABLE` / `CREATE PROCEDURE` without existence checks or `DROP`; fails if the database or objects already exist. Run once against a fresh instance/DB or adapt it before running. |
| 2 | `DataBase/AccountLockout.sql` | `Users.FailedLoginCount`, `Users.LockedUntil`, and `usr.Get_AccountLockout`, `usr.Increment_FailedLogin`, `usr.Reset_FailedLogins`, `usr.Lock_Account` | Yes (uses `IF COL_LENGTH` and `CREATE OR ALTER`); requires the base schema. |
| 3 | `DataBase/SecurityLogs.sql` | `dbo.SecurityLogs`, indexes, `Insert_SecurityLog`, `GetRecent_SecurityLogs`, `DeleteOld_SecurityLogs` | Yes; requires the database. |
| 4 | `DataBase/RefreshTokens.sql` | `dbo.RefreshTokens` (FK to `dbo.Users`), indexes `IX_RefreshTokens_Token` and `IX_RefreshTokens_UserID`, and 5 procedures | Yes; requires `dbo.Users` from the base script. |
| 5 | `DataBase/EmailSettings.sql` | `dbo.EmailSettings` (single-row table, `ID = 1`) and `Ensure_EmailSettingsTable`, `Get_EmailSettings`, `Save_EmailSettings` | Yes; requires the database. |
| 6 | `DataBase/PatientByPersonId.sql` | `pat.Get_PatientByPersonID` | Yes. |
| 7 | `DataBase/ServiceRunLogs.sql` | `dbo.ServiceRunLogs`, `IX_ServiceRunLogs_RunAt`, `DeleteOld_ServiceRunLogs` | Yes; needed by `Medvero.Maintenance`, not by the API. |

The base script has **no `DROP` statements**; the six feature scripts are idempotent against the same database on SQL Server 2016 SP1+. `EmailSettings.sql` is still required because the API calls `dbo.Ensure_EmailSettingsTable` before reading or writing settings; creating the table alone is not enough.

#### Critical script gaps: missing procedures and PatientsView columns

The API expects the following database objects that are **not present in any checked-in SQL script**:

- `[doc].[Check_Doctor_Exists]` - called by `DoctorsController.AddDoctor` (`clsDoctor.IsDoctorExists`).
- `[pat].[Check_Patient_Exists]` - called by `PatientController.AddPatient` (`clsPatient.IsExist`).
- Two columns on `dbo.PatientsView`: the checked-in view selects only `FirstName`, `SecondName`, `LastName`, `Phone`, `Email`, `Status`, `Age`, and `Notes`, but `clsPatientDataAccess.GetAllPatientsView` reads `ID` and `PersonID` from the view result (and the live local database has those two columns appended). On a database built only from `Clinic_DataBase.sql`, `GET /api/Patient/AllPatientsView` fails with an index-out-of-range error (HTTP 500).

The two procedures exist in the local working database, and its `PatientsView` includes `PersonID` and `ID`. Apply the following repair SQL against a database created from the checked-in scripts before using those features:

```sql
USE [DBClinic];
GO

CREATE OR ALTER PROCEDURE [doc].[Check_Doctor_Exists]
    @PersonID INT,
    @Exists BIT OUTPUT
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM dbo.Doctors WHERE PersonID = @PersonID)
        SET @Exists = 1;
    ELSE
        SET @Exists = 0;
END
GO

CREATE OR ALTER PROCEDURE [pat].[Check_Patient_Exists]
    @PersonID INT,
    @Exists BIT OUTPUT
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM dbo.Patients WHERE PersonID = @PersonID)
        SET @Exists = 1;
    ELSE
        SET @Exists = 0;
END
GO

CREATE OR ALTER VIEW [dbo].[PatientsView]
AS
SELECT p.FirstName, p.SecondName, p.LastName, p.Phone, p.Email,
       pt.Status, pt.Age, pt.Notes, pt.PersonID, pt.ID
FROM dbo.Patients AS pt
INNER JOIN dbo.People AS p ON pt.PersonID = p.ID;
GO
```

The procedure bodies match the logic of the two procedures found in the working local database (the local versions omit `SET NOCOUNT ON`; the API reads only the output parameter). The view definition reproduces the 10 columns present in the local database.

#### Schema drift note

The checked-in scripts are the reference for a fresh install, but the existing local working database has manual drift from them (for example, both missing procedures and the extra `PatientsView` columns exist only there, and some column lengths differ). Do not assume an existing database matches the scripts exactly; back up and compare before upgrading.

### 7.2 Seed the first administrator

No roles, users, or other seed data are included in the scripts. Login requires a row in `dbo.Users` whose `Password` uses the application's PBKDF2 format, and authorization requires the numeric `RoleID` to map to the expected role name. See [Role mapping](#role-mapping-and-authorization) for why **Admin must have `RoleID = 1`**.

1. Generate a PBKDF2-SHA256 hash (16-byte salt, 10,000 iterations, 32-byte hash, `base64(salt):base64(hash)`) for the first password. The API also AES-encrypts People phone/email values, so a seeded `People.Phone` must be ciphertext (`base64(iv):base64(ciphertext)` using the current `Security:EncryptionKey` from `appsettings.json`). These PowerShell helpers match `SecurityLayer/clsPasswordHasher.cs` and `SecurityLayer/clsAesEncryptionService.cs`:

   ```powershell
   function New-ClinicPasswordHash {
       param([Parameter(Mandatory)][string]$Password)
       $salt = New-Object byte[] 16
       $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
       try { $rng.GetBytes($salt) } finally { $rng.Dispose() }
       $kdf = [System.Security.Cryptography.Rfc2898DeriveBytes]::new(
           $Password, $salt, 10000, [System.Security.Cryptography.HashAlgorithmName]::SHA256)
       try { $hash = $kdf.GetBytes(32) } finally { $kdf.Dispose() }
       "{0}:{1}" -f [Convert]::ToBase64String($salt), [Convert]::ToBase64String($hash)
   }

   function ConvertTo-ClinicCipherText {
       param(
           [Parameter(Mandatory)][AllowEmptyString()][string]$PlainText,
           [Parameter(Mandatory)][string]$Key
       )
       $sha = [System.Security.Cryptography.SHA256]::Create()
       try { $keyBytes = $sha.ComputeHash([System.Text.Encoding]::UTF8.GetBytes($Key)) }
       finally { $sha.Dispose() }
       $aes = [System.Security.Cryptography.Aes]::Create()
       try {
           $aes.Key = $keyBytes
           $aes.GenerateIV()
           $encryptor = $aes.CreateEncryptor()
           try {
               $data = [System.Text.Encoding]::UTF8.GetBytes($PlainText)
               $cipher = $encryptor.TransformFinalBlock($data, 0, $data.Length)
           } finally { $encryptor.Dispose() }
           "{0}:{1}" -f [Convert]::ToBase64String($aes.IV), [Convert]::ToBase64String($cipher)
       } finally { $aes.Dispose() }
   }

   # Run from the repository root (reads the committed Security:EncryptionKey value)
   $key = (Get-Content .\appsettings.json -Raw | ConvertFrom-Json).Security.EncryptionKey
   New-ClinicPasswordHash 'Replace-With-A-Strong-Password'
   ConvertTo-ClinicCipherText '' $key
   ```

2. Insert the role, person, and user. Replace `<password-hash>` and `<phone-ciphertext>` with the outputs from step 1. Roles use an `IDENTITY` key, so inserting `Admin` first into an empty `Roles` table gives it `ID = 1`:

   ```sql
   USE [DBClinic];
   GO

   INSERT INTO dbo.Roles (RoleName) VALUES (N'Admin');
   IF NOT EXISTS (SELECT 1 FROM dbo.Roles WHERE ID = 1 AND RoleName = N'Admin')
       THROW 50000, 'Roles.ID 1 must be the Admin role; authorization uses numeric RoleID.', 1;

   DECLARE @PersonID INT;
   INSERT INTO dbo.People (FirstName, SecondName, LastName, Phone, Email)
   VALUES (N'Clinic', N'System', N'Administrator', N'<phone-ciphertext>', NULL);
   SET @PersonID = SCOPE_IDENTITY();

   INSERT INTO dbo.Users (PersonID, UserName, Password, Active, RoleID)
   VALUES (@PersonID, N'admin', N'<password-hash>', 1, 1);
   ```

   Keep `People.Phone` as ciphertext: read paths such as `GetAll_UsersView` and `GetAll_PatientsView` decrypt it unconditionally, so a plaintext or empty `Phone` value will cause decrypt errors in those features. If your `Roles` table already contains other rows, make sure the Admin role gets `ID = 1` (use `SET IDENTITY_INSERT dbo.Roles ON` if needed) rather than relying on the role name.

3. Sign in through the API (or the frontend) as `admin` with the chosen password. Additional roles should be inserted in enum order if you want them to work: `1 = Admin`, `2 = Doctor`, `3 = Receptionist`, `5 = Patient` (`4 = Accountant` is defined in the enum but no endpoint authorizes it). `User` is enum value `0`, represented either by `Users.RoleID = 0` (with a `Roles` row `ID = 0`, inserted using `IDENTITY_INSERT`) or `RoleID = NULL`; users with `NULL`/`0` RoleID can authenticate as `User`, but `dbo.UsersView` inner-joins `Roles`, so they are omitted from `AllUsersFullData` (and therefore from lookups such as forgot-password and notification recipient validation) unless a matching `Roles` row exists.

### 7.3 Local configuration

- The repository **tracks** `appsettings.Development.json` and `Properties/launchSettings.json`. The `.gitignore` lists `appsettings.Development.json`, but Git continues to track files that are already committed (`git ls-files` includes it). Do not assume a fresh clone lacks local dev credentials.
- `appsettings.Development.json` supplies a local SQL Server connection string and a development JWT key. Treat those values as exposed; do not reuse them for production or share them in issues/logs.
- `Properties/launchSettings.json` defines:
  - `http`: `http://localhost:5130`
  - `https`: `https://localhost:7037;http://localhost:5130`
  - `IIS Express`: `http://localhost:13445` with SSL `44355`
  and sets `ASPNETCORE_ENVIRONMENT=Development` plus a development `JWT__SECRET_KEY` for all profiles.
- To override configuration locally without editing tracked files, use environment variables (see [Configuration Reference](#8-configuration-reference)). `.env.example` is a template only; the API does **not** bundle a dotenv loader, so a `.env` file is not read automatically.

### 7.4 Build and run the API

```powershell
cd C:\path\to\ClinicSystem_Backend
dotnet restore BackendClinicProject.sln
dotnet build BackendClinicProject.sln
dotnet run --launch-profile https
```

Verified launch behavior:

- `dotnet run --launch-profile https` uses the `https` profile and listens on `https://localhost:7037` and `http://localhost:5130`. Swagger UI is at `https://localhost:7037/swagger` (Development only). This is the profile that matches the paired frontend's default `CONFIG.API_BASE = "https://localhost:7037/api"`.
- `dotnet run` with no profile arguments selects the first profile in `launchSettings.json`, which is `http`; the API then listens only on `http://localhost:5130`, with Swagger at `http://localhost:5130/swagger`. Use `--launch-profile https` (or change the frontend's API base) if you need port `7037`.
- The API requires a reachable SQL Server `DBClinic` and the base + feature scripts plus the two missing procedures above. If `dotnet run` fails immediately with a startup exception, see [Troubleshooting](#17-troubleshooting).
- For a trusted local HTTPS certificate: `dotnet dev-certs https --trust`.

Useful first request:

```powershell
$body = @{ username = 'admin'; password = 'Replace-With-A-Strong-Password' } | ConvertTo-Json
$login = Invoke-RestMethod -Method Post -Uri 'https://localhost:7037/api/Auth/login' `
    -ContentType 'application/json' -Body $body
$login.token       # JWT access token
$login.refreshToken
$login.expiresIn   # seconds
```

Then call protected endpoints with `Authorization: Bearer <token>`.

### 7.5 Run the Maintenance Worker

`Medvero.Maintenance` is a separate executable in the solution. It is **not** referenced by the API project and does not start with the API.

```powershell
cd C:\path\to\ClinicSystem_Backend\Medvero.Maintenance
$env:ConnectionStrings__DefaultConnection = 'Server=localhost;Database=DBClinic;Trusted_Connection=True;TrustServerCertificate=True;'
dotnet run
```

- On this machine, `Medvero.Maintenance/appsettings.Development.json` exists locally (gitignored) and contains a local connection string and backup path. A fresh clone does **not** contain it, so create it or set `ConnectionStrings__DefaultConnection` (or `ConnectionStrings__DefaultConnection` in that project's `appsettings.json`). Without a non-empty connection string the worker throws at startup.
- `Medvero.Maintenance/Properties/launchSettings.json` runs with `DOTNET_ENVIRONMENT=Development`. `appsettings.json` contains an empty connection string and the default `Maintenance` options.
- See [Maintenance Worker](#13-maintenance-worker) for configuration and scheduling details.

### 7.6 Connect the frontend

The paired `ClinicWeb` repository is a static SPA served separately (for example via VS Code Live Server). Its `js/config.js` defaults `CONFIG.API_BASE` to `https://localhost:7037/api`, so run this API with `dotnet run --launch-profile https` and trust the HTTPS dev certificate. Development CORS allows any origin; Production/non-Development requires explicit origins. See the separate frontend README for frontend setup and behavior.

---

## 8. Configuration Reference

ASP.NET Core maps double underscores to configuration colons: `JWT__SECRET_KEY` -> `JWT:SECRET_KEY`, `Cors__AllowedOrigins__0` -> `Cors:AllowedOrigins:0`. Environment variables override JSON files. The API reads configuration from `appsettings.json`, `appsettings.{Environment}.json`, and environment variables (plus `launchSettings.json` only for local `dotnet run`).

### API configuration

| Setting / Environment variable | Development default in repo | Production / non-Development requirement | Notes |
|---|---|---|---|
| `ConnectionStrings__DefaultConnection` | In tracked `appsettings.Development.json` (local SQL Server connection string) | **Required** env var | Startup fails fast if missing/empty. Set on `clsDataAccessSettings.ConnectionString` once at startup. |
| `JWT__SECRET_KEY` | In tracked `appsettings.Development.json` and `launchSettings.json` | **Required** env var | Must be at least 32 UTF-8 bytes; HMAC-SHA256 signing key. Startup fails fast if missing/too short. Use a unique random value (48 bytes recommended) in production; never reuse the dev key. |
| `JWT__ISSUER` | `ClinicApi` | Defaults to `ClinicApi` when empty | Validated on every request. |
| `JWT__AUDIENCE` | `ClinicApiUsers` | Defaults to `ClinicApiUsers` when empty | Validated on every request. |
| `JWT__EXPIRY_MINUTES` | `30` | Defaults to `30`; non-positive values fall back to `30` | Access-token lifetime in minutes. `expiresIn` response is minutes x 60. |
| `Cors__AllowedOrigins__0`, `__1`, ... | Not used; Development allows any origin | **Required** non-empty list in non-Development | Exact origins (scheme + host + optional port, no trailing slash). `appsettings.Production.json` currently contains the placeholder `https://clinic.example.com`, so the empty-list fail-fast check will not catch an unconfigured deployment; override this value. |
| `ASPNETCORE_ENVIRONMENT` | `Development` (from launchSettings) | `Production` (or another non-Development name) | Controls Swagger, the global exception handler/HSTS, CORS mode, and CORS fail-fast check. |
| `ASPNETCORE_FORWARDEDHEADERS_ENABLED` | Not set | `true` behind a reverse proxy / Azure App Service / IIS ARR | Hosting-level setting used to honor forwarded client IP and scheme. Not referenced directly in `Program.cs`; rate limiting and audit IPs use `HttpContext.Connection.RemoteIpAddress`. |
| `Security__EncryptionKey` / `Security:EncryptionKey` | Fixed placeholder in `appsettings.json`; `EmailSettingsService` falls back to `clinic-default-key` if missing | Should be replaced with a strong secret before storing real SMTP passwords | **Inconsistent override behavior:** `EmailSettingsService` reads `IConfiguration`, but `SecurityLayer/clsSecuritySettings.cs` reads `appsettings.json` directly from the current directory (ignoring environment variables), and data-access classes use that key for People phone/email encryption. Changing the key makes previously encrypted People fields undecryptable and silently blanks the saved SMTP password. |
| `Smtp__Host`, `Smtp__Port`, `Smtp__EnableSsl`, `Smtp__UserName`, `Smtp__Password`, `Smtp__FromEmail`, `Smtp__FromName` | `appsettings.json` has empty host/email and port `587`, `EnableSsl: true`, `FromName: Clinic System` | Optional fallback | Used only when no `dbo.EmailSettings` row exists. A saved DB row (even an incomplete one) takes precedence over this fallback. The Settings API stores the password encrypted; the config fallback stores it in plain configuration. |

### API `appsettings` files

- **`appsettings.json`** (tracked): logging levels, `Security:EncryptionKey` development placeholder, empty `Smtp` fallback section, `AllowedHosts: "*"`.
- **`appsettings.Development.json`** (tracked, despite `.gitignore`): local SQL connection string, `JWT:SECRET_KEY`, `JWT:ISSUER`, `JWT:AUDIENCE`, `JWT:EXPIRY_MINUTES`, and logging. Do not print or reuse its values.
- **`appsettings.Production.json`** (tracked): logging, empty `ConnectionStrings:DefaultConnection`, empty `JWT:SECRET_KEY` with `ClinicApi`/`ClinicApiUsers`/30 defaults, and `Cors:AllowedOrigins: ["https://clinic.example.com"]` placeholder.
- **`.env.example`** (tracked): documentation template illustrating connection string, JWT, environment, and CORS variables. The app does not load `.env` files.

### Maintenance worker configuration

| Setting / Environment variable | Default | Notes |
|---|---|---|
| `ConnectionStrings__DefaultConnection` | Empty in `Medvero.Maintenance/appsettings.json` | Worker fails fast if empty. `Medvero.Maintenance/appsettings.Development.json` exists only locally (gitignored). |
| `Maintenance__BackupFolder` | `C:\MedveroBackups` | Must be an absolute path. Must not contain `'`, `;`, `--`, or control characters. Created if missing. SQL Server writes the backup file, so the SQL Server service account needs write access to this folder (or a share it can write to). |
| `Maintenance__BackupRetentionCount` | `14` | Number of newest `DBClinic_*.bak` files kept after each backup; values below 1 are treated as 1. |
| `Maintenance__BackupHour` | `2` | Local server hour (0-23, clamped) at/after which the daily scheduled backup runs. A startup backup runs regardless of the hour if no backup for today exists. |
| `Maintenance__SecurityLogsRetentionDays` | `90` | Passed to `dbo.DeleteOld_SecurityLogs @OlderThanDays`; values below 1 are treated as 1. |
| `Maintenance__ServiceRunLogsRetentionDays` | `30` | Passed to `dbo.DeleteOld_ServiceRunLogs @OlderThanDays`; values below 1 are treated as 1. |
| `DOTNET_ENVIRONMENT` | `Development` via the worker's `launchSettings.json` when run with `dotnet run` | Selects the worker's `appsettings.{Environment}.json` and logging behavior. Not set for a Windows Service unless configured. |

---

## 9. Authentication and Tokens

### Login flow (`POST /api/Auth/login`)

Implemented in `Controllers/AuthController.cs`:

1. Look up the user by username via `clsUser.Login` (`usr.GetUserByUserName`). If not found: log `LoginFail` ("Unknown username") and return `401` with message `Invalid credentials`.
2. Check lockout state (`usr.Get_AccountLockout`) **before** verifying the password. If `LockedUntil` is in the future (compared with `DateTime.UtcNow`): set `Retry-After` to remaining seconds, log `LoginFail` ("Login attempt while account is locked"), and return `423 Locked` with `Account locked. Try again in N minute(s).`.
3. Verify password with PBKDF2. On failure: call `usr.Increment_FailedLogin` (atomic `UPDLOCK` transaction in SQL; increments `FailedLoginCount`; on reaching `MaxFailedAttempts = 5` sets `LockedUntil = SYSUTCDATETIME() + 15 minutes`), log `LoginFail`, and if the account is now locked also log `AccountLocked`. The response is still `401 Invalid credentials` (the lock takes effect on subsequent requests).
4. If the password is correct but `Active` is false: log `AccountDeactivated` and return `403` (`This account is deactivated. Please contact your administrator.`).
5. On success: clear the failed-login counter/lock via `usr.Reset_FailedLogins`; if `LockedUntil` had a value (even an expired lock), log `AccountUnlocked`; generate JWT; create a 7-day refresh token; log `LoginSuccess` with role; return `200`:

   ```json
   {
     "token": "<jwt>",
     "refreshToken": "<128 hex chars>",
     "expiresIn": 1800
   }
   ```

Constants: `clsUser.MaxFailedAttempts = 5`, `clsUser.LockoutMinutes = 15`. Lockout state is stored in the database and survives API restarts. Rate limiting is separate and counts all requests to the login endpoint per IP.

### JWT access tokens

- Generated by `GlobalClasses/clsJWT.cs` with `HmacSha256` using `JWT:SECRET_KEY`.
- Claims:
  - `ClaimTypes.NameIdentifier` = `Users.ID`
  - `ClaimTypes.Name` = `Users.UserName`
  - `ClaimTypes.Role` = `((enRole)(RoleID ?? 0)).ToString()`
  - `PersonID` = `People.ID`
- Validated with `ValidateIssuer = true`, `ValidateAudience = true`, `ValidateLifetime = true`, `ValidateIssuerSigningKey = true`, using `JWT:ISSUER` / `JWT:AUDIENCE` / expiry settings.
- Access tokens are stateless; there is no denylist or token revocation endpoint. Rotating `JWT:SECRET_KEY` immediately invalidates all existing access tokens.

### Role mapping and authorization

**Critical:** authorization uses the **numeric `Users.RoleID`** mapped through `clsUser.enRole`, written into the JWT as the role claim. It does **not** use `dbo.Roles.RoleName`. Controllers use `[Authorize(Roles = "...")]` string matching against that claim.

| `Users.RoleID` | JWT role claim (`enRole`) | Notes |
|---|---|---|
| `NULL` or `0` | `User` | `RoleID ?? 0`; `User` endpoints exist (`/api/Users/{id}` GET/PUT self, some CRUD roles). |
| `1` | `Admin` | Required for all `/api/Roles/*`, `/api/Settings/*`, `/api/Notifications/*` and many delete/user-management actions. |
| `2` | `Doctor` | Doctor-specific read/update and clinical create/update endpoints. |
| `3` | `Receptionist` | CRUD and reception workflows; no admin endpoints. |
| `4` | `Accountant` | Defined in the enum, but **no controller authorizes `Accountant`**. |
| `5` | `Patient` | Read-only self-scoped access to own patient record, appointments, medical records, and invoices (see API notes). |
| any other number (e.g. `15`) | The decimal number as a string (e.g. `"15"`) | Matches no `[Authorize(Roles = ...)]` list, so access to protected endpoints is denied (`403`), even if `Roles.RoleName` is `Admin` or similar. |

Additional role facts:

- `Roles.ID` is an `IDENTITY` column; IDs are assigned by insertion order. Seed or create roles so that the IDs above line up with the names you expect. `Roles.RoleName` has no unique constraint.
- `dbo.UsersView` inner-joins `Users`, `People`, and `Roles`. A user with a `NULL` `RoleID` or a `RoleID` missing from `Roles` still authenticates (as `User` for `NULL`/`0`), but does not appear in `AllUsersFullData`. That affects the Users admin list, forgot-password lookup, notification recipient validation, and Settings test-email recipient checks.
- Role claims are fixed in the access token at login/refresh time. Changing a user's `RoleID` only affects requests after they obtain a new token (refresh or login).
- **Privilege-escalation caveat:** `PUT /api/Users/{id}` allows roles `Admin,User`; for a `User` caller the controller only checks that `id` equals the caller's `NameIdentifier`, then assigns `UserName`, `Active`, `LastSeen`, and `RoleID` from the request body. A user with the `User` role can therefore set their own `RoleID = 1` (and/or `Active = true`), obtain a new token, and become `Admin`. See [Security and Audit](#12-security-and-audit).

### Refresh token flow

- Creation (`clsRefreshToken.Create(userId)`): 64 cryptographically random bytes from `RandomNumberGenerator`, converted to uppercase hex (128 characters); `ExpiresAt = DateTime.Now.AddDays(7)` (local server time); stored via `dbo.Insert_RefreshToken` in `dbo.RefreshTokens` (the token value itself is stored, not a hash).
- `POST /api/Auth/refresh`:
  1. Missing token -> `401` (`Refresh token is required.`), logs `RefreshFail`.
  2. Token not found -> `401` (`Invalid or expired refresh token.`), logs `RefreshFail`.
  3. `IsValid()` false (`RevokedAt != null` or `ExpiresAt <= DateTime.Now`) -> `401`, logs `RefreshFail`.
  4. User missing or inactive -> `401` (`User not found or inactive.`), logs `RefreshFail`.
  5. Calls `stored.Revoke()` (`UPDATE dbo.RefreshTokens SET RevokedAt = GETDATE() WHERE ID = @ID AND RevokedAt IS NULL`); its boolean return value is ignored.
  6. Generates a new JWT and new 7-day refresh token, logs `RefreshSuccess`, returns `{ token, refreshToken, expiresIn }`.
- Expiry uses local server time (`DateTime.Now` in C# and `GETDATE()` in SQL), not UTC.
- `RevokeAllForUser` / `dbo.RevokeAll_RefreshTokensForUser` exist in the business/data layers and SQL script, but **no controller calls them**. There is no logout or "revoke all sessions" endpoint; changing or resetting a password does not revoke existing refresh tokens.
- Rotation is not an atomic single-use consume: the validity read, revoke, and new-token insert are separate operations, and errors from `Revoke()` are ignored. Concurrent refresh requests using the same token can both pass validation before either revoke commits. After a normal rotation, reusing the old token returns `401`.

### Forgot password and reset password (demo)

`POST /api/Auth/forgot-password`:

- Requires `email`.
- Finds a user through `clsUser.GetAllUsers_FullDAata()` (which reads `dbo.UsersView`, including decrypted email) whose email matches case-insensitively. Not found -> `404 No account is registered with this email.` (this reveals whether an email is registered). Inactive -> `403`.
- Generates a 6-digit numeric code via `RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6")` and stores an entry in a static `ConcurrentDictionary<string, ResetCodeEntry>` keyed by email (case-insensitive): `UserID`, `Code`, `ExpiresAtUtc = DateTime.UtcNow + 10 minutes`, `Attempts = 0`. Re-requesting a code overwrites the entry for that email.
- Returns `200`:

  ```json
  {
    "email": "user@example.com",
    "code": "123456",
    "expiresInMinutes": 10,
    "demo": true
  }
  ```

- The code is **not sent by email**; SMTP is not involved. Storage is in-memory only: codes are lost on restart and are not shared across multiple API instances.

`POST /api/Auth/reset-password`:

- Requires `email`, `code`, `newPassword`. Code must be exactly 6 digits; new password must be at least 8 characters.
- Missing/expired entry -> `400`; expired entries are removed.
- Each attempt increments `Attempts`; on `Attempts > 5` (i.e. after 5 verification attempts) the entry is removed and the endpoint returns `429 Too many attempts. Please request a new code.`.
- Code comparison uses `CryptographicOperations.FixedTimeEquals`; mismatch -> `400 Incorrect verification code.`.
- On match, updates `Users.Password` via `clsUser.UpdatePassword` -> inline parameterized `UPDATE dbo.Users SET Password = @Password WHERE ID = @ID` with a new PBKDF2 hash; logs `PasswordReset` (username field is the email); removes the entry; returns `200 { "message": "Password updated successfully." }`.
- Does not revoke existing refresh tokens and does not clear an account lockout.

`POST /api/Auth/change-password` (`[Authorize]`, any authenticated role):

- Requires `currentPassword` and `newPassword`; new password must be at least 8 characters and differ from the current password.
- Requires a valid `NameIdentifier` claim, loads the user, rejects inactive accounts (`403`), verifies the current password (`400` if incorrect), updates the password hash, logs `PasswordChange`, and returns `200 { "message": "Password updated successfully." }`.
- Not covered by a rate-limiter policy and does not revoke refresh tokens.

---

## 10. API Reference

Base URL (local HTTPS profile): `https://localhost:7037/api`  
Base URL (default `dotnet run` HTTP profile): `http://localhost:5130/api`  
Swagger UI (Development only): `https://localhost:7037/swagger` or `http://localhost:5130/swagger`

General conventions:

- Request/response JSON uses the default ASP.NET Core camelCase naming; model binding is case-insensitive for input.
- Protected endpoints require `Authorization: Bearer <access token>`.
- List endpoints in the CRUD controllers return `404` with a plain message when there are no rows, rather than `200 []`.
- Many success/error responses in CRUD controllers are plain message strings, not JSON objects; check the HTTP status and body content accordingly.
- Several controllers include `ex.Message` in `500` responses (see [Known Gaps](#16-limitations-and-known-gaps)).

### 10.1 Auth endpoints - `/api/Auth`

| Method | Route | Auth / limit | Request body | Success | Common errors |
|---|---|---|---|---|---|
| `POST` | `/api/Auth/login` | Anonymous; 5/min/IP | `{ "username": "...", "password": "..." }` | `200 { token, refreshToken, expiresIn }` | `401` invalid credentials / unknown user / wrong password; `403` deactivated after correct password; `423` locked (with `Retry-After`); `429` rate limit; `500` generic |
| `POST` | `/api/Auth/refresh` | Anonymous; 10/min/IP | `{ "refreshToken": "..." }` | `200 { token, refreshToken, expiresIn }` (old refresh token revoked) | `401` missing/not found/expired/revoked token, user missing/inactive; `429`; `500` |
| `POST` | `/api/Auth/forgot-password` | Anonymous; 3/min/IP | `{ "email": "..." }` | `200 { email, code, expiresInMinutes: 10, demo: true }` | `400` missing email; `404` no account with email; `403` inactive; `429`; `500` |
| `POST` | `/api/Auth/reset-password` | Anonymous; 5/min/IP | `{ "email": "...", "code": "123456", "newPassword": "..." }` | `200 { message }` | `400` validation / no code / expired / incorrect code; `429` rate limit or > 5 code attempts; `500` |
| `POST` | `/api/Auth/change-password` | Bearer (any role); no rate limit policy | `{ "currentPassword": "...", "newPassword": "..." }` | `200 { message }` | `400` validation or incorrect current password; `401` invalid session; `403` inactive; `500` |

Rate-limit rejection (`429`, all four policies): `Retry-After: 60` header and JSON body `{ "message": "Too many attempts, wait 1 minute before trying again." }`; also writes a `RateLimitExceeded` row to `dbo.SecurityLogs`.

### 10.2 CRUD and admin endpoints

Notation: roles are the exact role claim names from the JWT. "All" means the listed roles can access any record subject to the controller's own checks; ownership rules are listed in the Notes column.

#### People - `/api/People`

DTO fields: `ID`, `FirstName`, `SecondName`, `LastName`, `Phone`, `Email`.

| Method | Route | Authorized roles | Notes |
|---|---|---|---|
| `GET` | `/api/People/AllPeople` | Admin, User, Receptionist | `404` if no people. |
| `GET` | `/api/People/{id}` | Admin, User, Receptionist, Doctor, Patient | Non-Admin callers may only read the person whose `PersonID` matches their JWT `PersonID`; otherwise `403`. |
| `POST` | `/api/People/AddNew` | Admin, User, Receptionist | First and last name required; returns `201` with created `PeopleDTO` and `Location` (`GetPersonByID`). Phone/email encrypted by data access. |
| `PUT` | `/api/People/{id}` | Admin, User, Receptionist, Doctor, Patient | Non-Admin callers may only update their own `PersonID`; updates name, phone, email; returns `200` DTO. |
| `DELETE` | `/api/People/{id}` | Admin | Returns `200` message; FK references from Users/Doctors/Patients may cause a `500` database error. |

#### Patients - `/api/Patient`

DTO fields: `ID`, `PersonID`, `Status`, `Age` (nullable), `Notes`.

| Method | Route | Authorized roles | Notes |
|---|---|---|---|
| `GET` | `/api/Patient/AllPatients` | Admin, Doctor, User, Receptionist | No Patient role. `404` if none. |
| `GET` | `/api/Patient/AllPatientsView` | Admin, Doctor, User, Receptionist | Full view (joins People; decrypts phone/email). No Patient role. Requires `ID`/`PersonID` columns on `PatientsView` - see [script gaps](#critical-script-gaps-missing-procedures-and-patientsview-columns). |
| `GET` | `/api/Patient/{id}` | Admin, Doctor, User, Receptionist, Patient | Patient callers may only read the patient row linked to their JWT `PersonID`; otherwise `403`. |
| `POST` | `/api/Patient/AddNew` | Admin, User, Receptionist | `Status` must be non-zero; duplicate `PersonID` -> `409 Conflict` (calls missing `pat.Check_Patient_Exists`); `201` on success. |
| `PUT` | `/api/Patient/{id}` | Admin, User, Receptionist, Patient | Patient callers may only update their own record. Updates `Status`, `Age`, `Notes` (not `PersonID`). Returns `200` plain message `"Patient updated successfully."`. |
| `DELETE` | `/api/Patient/{id}` | Admin | Returns `200` message. |

#### Doctors - `/api/Doctors`

DTO fields: `ID`, `PersonID`, `Specialization`, `Notes`, `Available`.

| Method | Route | Authorized roles | Notes |
|---|---|---|---|
| `GET` | `/api/Doctors/AllDoctors` | Admin, User, Receptionist, Doctor, Patient | Includes Patient. `404` if none. |
| `GET` | `/api/Doctors/AllDoctorsView` | Admin, User, Receptionist, Doctor | No Patient role. View joins People and decrypts contact fields. |
| `GET` | `/api/Doctors/{id}` | Admin, User, Receptionist, Doctor | A caller with role `Doctor` may only read their own profile (`PersonID` claim must match doctor's `PersonID`); otherwise `403`. |
| `POST` | `/api/Doctors/AddNew` | Admin, User | Requires `PersonID > 0`; duplicate `PersonID` -> `409` (calls missing `doc.Check_Doctor_Exists`); `201` on success. |
| `PUT` | `/api/Doctors/{id}` | Admin, User, Doctor | Body `ID` must equal route `id`; Doctor callers limited to their own profile; updates `PersonID`, `Specialization`, `Notes`, `Available`; returns `200` DTO. |
| `DELETE` | `/api/Doctors/{id}` | Admin | Returns `200` message. |

#### Appointments - `/api/Appointments`

DTO fields: `ID`, `PatientID`, `Datetime`, `Status`, `Notes`, `DoctorID`, `MedicalRecordID` (nullable), `InvoiceID` (nullable).

| Method | Route | Authorized roles | Notes |
|---|---|---|---|
| `GET` | `/api/Appointments/AllAppointments` | Admin, Doctor, User, Receptionist | No Patient role. `404` if none. |
| `GET` | `/api/Appointments/{id}` | Admin, Doctor, User, Receptionist, Patient | Patient callers may only read appointments whose `PatientID` matches their own patient row (JWT `PersonID` -> `pat.Get_PatientByPersonID`); otherwise `403`. |
| `POST` | `/api/Appointments/AddNew` | Admin, Doctor, User, Receptionist | `201` with `Location` (`GetAppointmentById`). |
| `PUT` | `/api/Appointments/{id}` | Admin, Doctor, User, Receptionist | Updates all appointment fields; returns `200` DTO. |
| `DELETE` | `/api/Appointments/{id}` | Admin, User, Receptionist | **Doctor role is not authorized to delete.** Returns `200` message. |

Schema note: `Appointments.Datetime` is SQL Server type `date`; the time portion sent by clients is not persisted.

#### Medical Records - `/api/MedicalRecords`

DTO fields: `ID`, `AppointmentID`, `Diagnosis`, `Prescription`, `Notes`.

| Method | Route | Authorized roles | Notes |
|---|---|---|---|
| `GET` | `/api/MedicalRecords/AllMedicalRecords` | Admin, User, Receptionist, Doctor | No Patient role. `404` if none. |
| `GET` | `/api/MedicalRecords/{id}` | Admin, User, Receptionist, Doctor, Patient | Patient callers may only read records whose appointment belongs to their patient row; otherwise `403`. |
| `POST` | `/api/MedicalRecords/AddMedicalRecord` | Admin, User, Receptionist, Doctor | `201` with `Location` (`GetMedicalRecordById`). |
| `PUT` | `/api/MedicalRecords/{id}` | Admin, User, Doctor | Receptionist is not authorized for updates. Returns `200` DTO. |
| `DELETE` | `/api/MedicalRecords/{id}` | Admin | Returns `200` message. |

#### Invoices - `/api/Invoices`

DTO fields: `ID`, `Date`, `Amount` (`decimal(8,2)`), `Method` (byte), `Status` (byte).

| Method | Route | Authorized roles | Notes |
|---|---|---|---|
| `GET` | `/api/Invoices/AllInvoices` | Admin, User, Receptionist | No Patient role. `404` if none. |
| `GET` | `/api/Invoices/{id}` | Admin, User, Receptionist, Patient | Patient callers may only read an invoice linked to one of their appointments (`Appointments.InvoiceID == invoice.ID` and appointment's `PatientID` matches); otherwise `403`. |
| `POST` | `/api/Invoices/AddNew` | Admin, User, Receptionist | `201` with `Location` (`GetInvoiceById`). |
| `PUT` | `/api/Invoices/{id}` | Admin, User, Receptionist | Updates `Date`, `Amount`, `Method`, `Status`; returns `200` DTO. |
| `DELETE` | `/api/Invoices/{id}` | Admin | Returns `200` message; linked appointments (`FK_Appointments_Invoices`) may block deletion. |

Business enum values: payment method `NotSet = 0`, `Cash = 1`, `CreditCard = 2`, `Insurance = 3`; invoice status `Pending = 1`, `Paid = 2`, `Cancelled = 3`, `Overdue = 4`.

#### Users - `/api/Users`

DTO fields: `ID`, `PersonID`, `UserName`, `Password` (write-only on create), `Active`, `LastSeen`, `RoleID`.

| Method | Route | Authorized roles | Notes |
|---|---|---|---|
| `GET` | `/api/Users/AllUsers` | Admin | Returns `UserDTO` list (`Password` empty). `404` if none. |
| `GET` | `/api/Users/AllUsersFullData` | Admin | Reads `dbo.UsersView` (People + Roles); returns `UserFullDTO` with decrypted phone/email, `RoleID`, and `RoleName`. |
| `GET` | `/api/Users/{id}` | Admin, User | `User` callers only own `NameIdentifier`; otherwise `Forbid()`. Response includes `ID`, `PersonID`, `UserName`, `Active`, `LastSeen` (not `RoleID`). |
| `POST` | `/api/Users/AddNew` | Admin | Requires `PersonID > 0`, non-empty `UserName` and `Password`; duplicate username -> `400`; hashes password via PBKDF2; `201`. A valid existing `PersonID` is required. |
| `PUT` | `/api/Users/{id}` | Admin, User | `User` callers only own `NameIdentifier`; updates `UserName`, `Active`, `LastSeen`, `RoleID` from body (`PersonID` cannot be changed). **Security caveat:** a `User` can change their own `RoleID`/`Active`; see [Role mapping](#role-mapping-and-authorization). |
| `DELETE` | `/api/Users/{id}` | Admin | Returns `204 No Content` on success; returns `500` if database constraints (e.g., refresh tokens or other references) block deletion. |

#### Roles - `/api/Roles`

DTO fields: `ID`, `RoleName`.

| Method | Route | Authorized roles | Notes |
|---|---|---|---|
| `GET` | `/api/Roles/AllRoles` | Admin | `404` if none. |
| `GET` | `/api/Roles/{id}` | Admin | `404` if missing. |
| `POST` | `/api/Roles/AddNew` | Admin | `RoleName` required; no duplicate-name check; returns `201` created DTO. |
| `PUT` | `/api/Roles/{id}` | Admin | `RoleName` required; returns `200` DTO. Renaming role ID 1 does not change JWT authorization (numeric enum mapping). |
| `DELETE` | `/api/Roles/{id}` | Admin | Returns `200` message or `404`; FK from `Users.RoleID` can cause a `500` database error. |

#### Email Settings - `/api/Settings` (all endpoints Admin only)

| Method | Route | Request body | Success | Notes |
|---|---|---|---|---|
| `GET` | `/api/Settings/Email` | None | `200 { host, port, enableSsl, userName, fromEmail, fromName, hasPassword, configured }` | Never returns the SMTP password. Reads DB settings (via `dbo.Ensure_EmailSettingsTable` + `dbo.Get_EmailSettings`), falling back to `Smtp` config only when no DB row exists. |
| `PUT` | `/api/Settings/Email` | `EmailSettingsDTO`: `host`, `port`, `enableSsl`, `userName`, `password` (optional), `clearPassword` (optional), `fromEmail`, `fromName` (optional) | `200` same shape as GET | Validations: host required <= 255 chars; port 1-65535; port 465 rejected when `enableSsl` is true; valid `fromEmail` required; username <= 255; fromName <= 150 (defaults to `Clinic System` when blank). Empty password keeps existing; `clearPassword: true` clears it. Password is AES-encrypted before save. Logs `EmailSettingsUpdated` (without password). |
| `POST` | `/api/Settings/Email/Test` | Optional `{ "email": "..." }`; defaults to configured `fromEmail` | `200 { sent: true, to, message }` | Recipient must be the configured sender address or an email of a user returned by `UsersView`. If SMTP is not configured -> `400` and logs `EmailSettingsTested` failure. Invalid recipient/not allowed -> `400`. SMTP rejection -> `502` with `ex.Message`; email service unavailable -> `503`; unexpected -> `500`. Logs `EmailSettingsTested` on attempts. |

If `DataBase/EmailSettings.sql` was not run, the API cannot create the table because `dbo.Ensure_EmailSettingsTable` itself is missing; these endpoints will fail with `500` until the script is run.

#### Notifications - `/api/Notifications` (all endpoints Admin only)

| Method | Route | Request body | Success | Notes |
|---|---|---|---|---|
| `GET` | `/api/Notifications/EmailStatus` | None | `200 { configured, host, fromEmail }` | Reads effective SMTP settings. |
| `POST` | `/api/Notifications/SendEmail` | `{ "emails": ["user@example.com"], "subject": "...", "message": "..." }` | `200 { sent: <count>, recipients: [...] }` | Subject required, <= 150 chars, no CR/LF; message required, <= 2000 chars; valid email addresses; duplicates removed case-insensitively; max 100 recipients; every recipient must belong to an existing user (`UsersView`). If SMTP is not configured -> `503`. SMTP failure -> `502` with `ex.Message`. Sends plain text with recipients in BCC; logs `NotificationSent` with recipient count and subject only (no message body or recipient addresses). |

---

## 11. Database Reference

Database name: **`DBClinic`** (hardcoded in scripts and in the maintenance backup command).

### Tables created by `DataBase/Clinic_DataBase.sql`

| Table | Key columns | Relationships / notes |
|---|---|---|
| `dbo.People` | `ID` identity PK, `FirstName`, `SecondName`, `LastName`, `Phone`, `Email` (nullable) | `Phone` is `NOT NULL`; the API encrypts phone and email before insert/update and decrypts on read. |
| `dbo.Roles` | `ID` identity PK, `RoleName` | No unique constraint on `RoleName`; role IDs drive JWT role claims (see [Role mapping](#role-mapping-and-authorization)). |
| `dbo.Users` | `ID` identity PK, `PersonID`, `UserName` (unique `UC_Username`), `Password`, `Active`, `LastSeen` (nullable), `RoleID` (nullable) | FK `PersonID` -> `People.ID`; FK `RoleID` -> `Roles.ID`. `Password` stores PBKDF2 hash. `AccountLockout.sql` adds `FailedLoginCount` and `LockedUntil`. |
| `dbo.Doctors` | `ID` identity PK, `PersonID`, `Specialization`, `Notes`, `Available` | FK `PersonID` -> `People.ID`; no database unique constraint on `PersonID` (duplicate check is in the controller/`Check_Doctor_Exists`, which is missing from scripts). |
| `dbo.Patients` | `ID` identity PK, `PersonID`, `Status`, `Age` (tinyint, nullable), `Notes` | FK `PersonID` -> `People.ID`; no database unique constraint on `PersonID` (duplicate check via missing `Check_Patient_Exists`). |
| `dbo.Appointments` | `ID` identity PK, `PatientID`, `Datetime` (**SQL `date`**), `status` (tinyint), `Notes`, `DoctorID`, `MedicalRecordID` (nullable), `InvoiceID` (nullable) | FKs: `PatientID` -> `Patients.ID`, `DoctorID` -> `Doctors.ID`, `InvoiceID` -> `Invoices.ID`; `MedicalRecordID` is not FK-constrained in the checked-in schema. `Datetime` stores date only; time is discarded. |
| `dbo.Invoices` | `ID` identity PK, `Date` (`date`), `Amount` (`decimal(8,2)`), `Method` (tinyint), `Status` (tinyint) | Referenced by `Appointments.InvoiceID`. |
| `dbo.MedicalRecords` | `ID` identity PK, `AppointmentID`, `Diagnosis` (not null), `Prescription` (nullable), `Notes` (nullable) | FK `AppointmentID` -> `Appointments.ID`. |

### Tables created by feature scripts

| Table | Script | Key columns / notes |
|---|---|---|
| `dbo.SecurityLogs` | `SecurityLogs.sql` | `ID` identity PK, `EventType`, `UserID` (nullable), `Username` (nullable), `IPAddress`, `Timestamp` (default `GETDATE()`), `Details`; indexes on `Timestamp` and `EventType`. |
| `dbo.RefreshTokens` | `RefreshTokens.sql` | `ID` identity PK, `UserID` (FK -> `Users.ID`), `Token` (raw token), `ExpiresAt`, `CreatedAt` (default `GETDATE()`), `RevokedAt` (nullable), `ReplacedByToken` (nullable, not populated by current API code); indexes `IX_RefreshTokens_Token` (non-unique) and `IX_RefreshTokens_UserID`. |
| `dbo.EmailSettings` | `EmailSettings.sql` | Single-row table (`ID = 1`): `Host`, `Port`, `EnableSsl`, `UserName`, `PasswordEncrypted`, `FromEmail`, `FromName`, `UpdatedAt`. |
| `dbo.ServiceRunLogs` | `ServiceRunLogs.sql` | `ID` identity PK, `TaskName`, `RunAt` (default `SYSUTCDATETIME()`), `DurationMs`, `Success`, `Message`; index `IX_ServiceRunLogs_RunAt`. Used by `Medvero.Maintenance`. |

### Views

- `dbo.UsersView`: `Users` inner join `People` inner join `Roles` (includes `RoleID`, `RoleName`, contact columns).
- `dbo.DoctorsView`: `Doctors` inner join `People`.
- `dbo.PatientsView`: `Patients` inner join `People`. The checked-in `Clinic_DataBase.sql` version has only `FirstName`, `SecondName`, `LastName`, `Phone`, `Email`, `Status`, `Age`, and `Notes`; the API expects `ID` and `PersonID` as well (the live local database has those two extra columns). See [script gaps](#critical-script-gaps-missing-procedures-and-patientsview-columns) for the updated view definition.

### Stored procedures and SQL script completeness

- `Clinic_DataBase.sql` creates **47** stored procedures across schemas `app`, `doc`, `inv`, `med`, `pat`, `ppl`, `rol`, and `usr`.
- The six feature scripts add **17** more procedures (`AccountLockout.sql` 4, `SecurityLogs.sql` 3, `RefreshTokens.sql` 5, `EmailSettings.sql` 3, `PatientByPersonId.sql` 1, `ServiceRunLogs.sql` 1).
- The API's data access references **two procedures not present in any script**: `doc.Check_Doctor_Exists` and `pat.Check_Patient_Exists` (add them using the SQL in [Database setup](#71-database-setup)).
- The checked-in `PatientsView` view is also missing the `ID` and `PersonID` columns read by `clsPatientDataAccess.GetAllPatientsView`; the repair SQL above fixes both the view and the two procedures.
- `clsUserDataAccess.UpdateUserPassword` does **not** use a stored procedure: it executes parameterized inline SQL `UPDATE dbo.Users SET Password = @Password WHERE ID = @ID`.
- `Medvero.Maintenance` calls `dbo.DeleteExpired_RefreshTokens`, `dbo.DeleteOld_SecurityLogs`, and `dbo.DeleteOld_ServiceRunLogs`; it writes `dbo.ServiceRunLogs` rows with an inline parameterized `INSERT` (not a stored procedure).
- Unused in current API controllers: `usr.GetUserPassword` (exists in base script), `dbo.RevokeAll_RefreshTokensForUser` / `clsRefreshToken.RevokeAllForUser`, `clsSecurityLog.GetRecentLogs`/`DeleteOldLogs`, and `usr.Lock_Account` (available but no API endpoint calls it).
- `Clinic_DataBase.sql` is a SQL Server Management Studio "Generate Scripts" style database script: `USE [master]`, `CREATE DATABASE [DBClinic]` with explicit data/log file paths, `ALTER DATABASE ... SET COMPATIBILITY_LEVEL = 160`, and no `DROP` or existence guards. Adapt paths/compatibility if your SQL Server instance/version differs. The feature scripts are idempotent against `DBClinic` and require SQL Server 2016 SP1+.

---

## 12. Security and Audit

### Implemented controls

- **Password storage**: PBKDF2-SHA256, per-password random 16-byte salt, 10,000 iterations, 32-byte derived key, fixed-time comparison.
- **JWT validation**: issuer, audience, lifetime, and signing key are validated; `JWT:SECRET_KEY` must be >= 32 bytes and startup fails otherwise.
- **Account lockout**: 5 failed passwords -> 15-minute DB-backed lockout using atomic `UPDLOCK` increment; locked attempts return `423` with `Retry-After`.
- **Rate limits**: login 5/min, refresh 10/min, forgot-password 3/min, reset-password 5/min per client IP; `429` includes `Retry-After: 60`; rejections are audited.
- **Refresh token rotation**: successful refresh revokes the old token and issues a new pair; expired/revoked tokens are rejected.
- **Audit logging**: 37 event types written to `dbo.SecurityLogs`; insert failures are swallowed intentionally.
- **Role-based authorization**: `[Authorize(Roles = ...)]` on protected controllers, plus per-record ownership checks for Patient/Doctor/User self-access.
- **SMTP settings**: admin-only; password AES-encrypted at rest and never returned; test/send endpoints restricted to registered user addresses to avoid an open relay; subject CR/LF rejected.
- **Transport/runtime hardening**: Swagger only in Development; global exception handler + HSTS in non-Development; HTTPS redirection; explicit CORS allow-list in non-Development.
- **Contact encryption**: `People.Phone` / `People.Email` are AES-CBC encrypted by data access using the `Security:EncryptionKey` value (SHA-256 derived key, random IV, `base64(iv):base64(ciphertext)`).

### Audit events (37 event types)

- **Auth/account (10):** `LoginSuccess`, `LoginFail`, `RefreshSuccess`, `RefreshFail`, `PasswordChange`, `PasswordReset`, `AccountDeactivated`, `RateLimitExceeded`, `AccountLocked`, `AccountUnlocked`.
- **CRUD (24):** for each entity `Person`, `Patient`, `Doctor`, `Appointment`, `MedicalRecord`, `Invoice`, `User`, `Role`: `<Entity>Created`, `<Entity>Updated`, `<Entity>Deleted` (logged only after successful controller operations).
- **Admin (3):** `EmailSettingsUpdated`, `EmailSettingsTested`, `NotificationSent`.

`dbo.SecurityLogs` stores `EventType`, `UserID` (when known), `Username` (when known; for failed logins can be the attempted username), `IPAddress`, `Timestamp` (default `GETDATE()`), and `Details`. There is **no API endpoint or UI for viewing logs**; query the table directly in SSMS. `GetRecent_SecurityLogs` and `DeleteOld_SecurityLogs` exist as procedures; the API business layer has wrappers but controllers do not expose them. The maintenance worker calls `DeleteOld_SecurityLogs` during cleanup.

### Security caveats and risks

1. **Tracked development secrets:** `appsettings.Development.json` and `Properties/launchSettings.json` are tracked in Git and contain a development JWT signing key and local SQL connection string. Treat both as exposed; rotate them where relevant, untrack local-only configuration if the repo is shared, and never reuse those values in production. The `.gitignore` entry does not remove already-tracked files.
2. **Fixed `Security:EncryptionKey`:** `appsettings.json` contains a committed placeholder key. It encrypts People contact data and the stored SMTP password. The data-access `clsSecuritySettings` reads `appsettings.json` directly (environment overrides do not apply), while `EmailSettingsService` reads `IConfiguration` (where an override would apply). Changing the key makes existing encrypted People values fail to decrypt and causes the saved SMTP password to decrypt to empty; plan key rotation/migration carefully.
3. **Role self-escalation via `PUT /api/Users/{id}`:** a caller with the `User` role may update their own user record and supply `RoleID`/`Active`; the controller does not restrict those fields to Admins. This can elevate a `User` to `Admin` and should be fixed before exposing multi-user access.
4. **Role-name vs RoleID mismatch:** authorization ignores `dbo.Roles.RoleName` and uses the numeric `RoleID` cast to `clsUser.enRole`. Custom roles or role rows with unexpected IDs do not work for authorization; `Accountant` (4) is unauthorized everywhere; `Roles.RoleName` is not unique. Users with `NULL` or missing role rows are hidden from `UsersView`-based features.
5. **Refresh token handling:** tokens are stored raw in the database; there is no logout/revocation endpoint and password changes/resets do not revoke refresh tokens; rotation is not atomic across concurrent requests; expiry uses local server time, not UTC.
6. **Password reset is a demo:** reset codes live in memory, vanish on restart, are not shared across instances, and are returned in the HTTP response instead of being emailed. Forgot-password returns `404` for unknown emails (account enumeration). Reset does not unlock locked accounts or revoke tokens. Do not deploy this flow as production self-service password recovery without replacing the storage/delivery.
7. **Error detail leakage:** the non-Development global exception handler returns a generic message for unhandled exceptions, but several controllers catch exceptions and include `ex.Message` directly in responses in both Development and Production: `AppointmentsController`, `DoctorsController`, `InvoicesController`, `PatientController`, and `RolesController` return `$"An error occurred: {ex.Message}"` in `500` responses; `NotificationsController` and `SettingsController` include `ex.Message` in SMTP `502`/`503` responses (`"The mail server rejected the message: ..."` / service-unavailable message). These handled paths bypass the generic handler and may expose SQL/schema/SMTP details.
8. **CORS placeholder:** `appsettings.Production.json` includes the origin `https://clinic.example.com`, so non-Development startup does not fail on an empty CORS list even if you forget to configure real origins. Override `Cors__AllowedOrigins__0` (and additional origins) with the actual frontend origin(s) in every real deployment. Development allows any origin.
9. **SQL scripts incomplete / not reproducible:** two required stored procedures (`doc.Check_Doctor_Exists`, `pat.Check_Patient_Exists`) are missing from checked-in scripts, and the checked-in `PatientsView` lacks the `ID`/`PersonID` columns the API reads; the base script is not idempotent and contains machine-specific paths; the working local database has manual drift from the scripts. There are no EF migrations or schema-version tooling.
10. **Inconsistent encryption-key access:** as noted above, data access ignores environment overrides for `Security:EncryptionKey`, while email settings honor `IConfiguration`. Keep the key stable between the two paths or refactor both to one configuration source.
11. **SMTP limitations:** port 465 implicit SSL is unsupported; email bodies are plain text; `SmtpClient` is used; configuration fallback stores SMTP credentials in plain config when no DB row is saved.
12. **No automated security regression tests or CI:** all checks are manual.

> `SECURITY_NOTES.md` covers much of the security design but contains outdated claims (for example, that `appsettings.Development.json` is not committed and that no RefreshTokens SQL script exists). Where it conflicts with this README or the current source, follow the current source behavior documented here.

---

## 13. Maintenance Worker

`Medvero.Maintenance` is an independent `net8.0` Worker Service project included in the solution. It is not referenced by the API project and must be run/deployed separately.

### Hosting and configuration

- Host built with `Host.CreateDefaultBuilder(args)`, `.UseWindowsService(options => options.ServiceName = "MedveroMaintenance")`, and simple console logging (`ClearProviders`, `AddSimpleConsole` with timestamp, single line).
- Fail-fast startup check: throws if `ConnectionStrings:DefaultConnection` is missing/empty (after loading `appsettings.json`, `appsettings.{DOTNET_ENVIRONMENT}.json`, environment variables).
- Bind `Maintenance` section to `MaintenanceOptions`. Defaults: `BackupFolder = C:\MedveroBackups`, `BackupRetentionCount = 14`, `BackupHour = 2`, `SecurityLogsRetentionDays = 90`, `ServiceRunLogsRetentionDays = 30`.
- The worker's own `appsettings.Development.json` is ignored by Git and exists only locally; a fresh clone requires creating the file or supplying `ConnectionStrings__DefaultConnection` (and optionally `Maintenance__*` variables).
- Can run as a console app (`dotnet run`) or be installed as a Windows Service. If installing as a service, publish the project and register the published executable with the service name `MedveroMaintenance` (for example with `sc.exe create MedveroMaintenance binPath= "<path-to>\Medvero.Maintenance.exe"`), and provide `ConnectionStrings__DefaultConnection` in the service environment or an `appsettings.Production.json`/environment-specific file.

### Scheduling behavior

All scheduling uses **local server time** (`DateTime.Now`). The worker loop wakes every 1 minute.

- **Startup backup check:** if `BackupFolder` already contains a file matching `DBClinic_yyyyMMdd_*.bak` for today, the startup backup is skipped and today's date is marked as backed up. Otherwise a backup is run immediately on startup, regardless of `BackupHour` (the hour check applies only to scheduled non-startup runs).
- **Daily backup:** each loop checks whether the date changed and the current local hour is at or after `BackupHour` (clamped 0-23). If so, it runs the `DatabaseBackup` task once for that date. The attempt is marked before awaiting, so a failed backup is not retried every minute; it retries on the next day's due check.
- **Maintenance batch:** runs when no batch has run yet or at least **55 minutes** have elapsed since the last one (`MaintenanceInterval`). It runs three cleanup procedures in sequence through `MaintenanceTasksService`:
  1. `dbo.DeleteExpired_RefreshTokens` (no parameters) - deletes refresh tokens where `ExpiresAt < GETDATE()` or `RevokedAt IS NOT NULL`.
  2. `dbo.DeleteOld_SecurityLogs @OlderThanDays = max(1, SecurityLogsRetentionDays)` (default 90) - deletes `SecurityLogs` older than the retention period.
  3. `dbo.DeleteOld_ServiceRunLogs @OlderThanDays = max(1, ServiceRunLogsRetentionDays)` (default 30) - deletes `ServiceRunLogs` older than the retention period.

### Backup behavior

`DatabaseBackupService`:

- Validates `BackupFolder`: non-empty, fully qualified absolute path; rejects paths containing `'`, `;`, `--`, or control characters. Creates the folder if needed.
- Builds the backup path `DBClinic_yyyyMMdd_HHmmss.bak` under the backup folder and validates it with the same character rules.
- Executes SQL: `BACKUP DATABASE [DBClinic] TO DISK = N'<path>' WITH INIT, COMPRESSION, STATS = 50;` using the configured connection string, with command timeout disabled (0). Requires the SQL login to have backup permission; SQL Server writes the file, so the SQL Server service account must be able to write to the folder.
- Confirms the `.bak` file exists after the command; if not, the task fails.
- Rotates files matching `DBClinic_*.bak` in the folder by newest last-write time, keeping at least `max(1, BackupRetentionCount)` newest files and deleting the rest (deletion failures are logged as warnings and do not fail the backup).
- Returns a summary message such as `Backup OK: DBClinic_yyyymmdd_HHmmss.bak (size KB), kept=N, deleted=M`.

### Service run logging

- Every `DatabaseBackup` and `MaintenanceHourly` run is wrapped by `ServiceRunLogger.RunAndLogAsync`, which measures duration, catches task exceptions (recording `Success = 0`), truncates messages to 500 characters, and inserts one row into `dbo.ServiceRunLogs` via inline parameterized SQL:
  `INSERT INTO dbo.ServiceRunLogs (TaskName, DurationMs, Success, Message) VALUES (...)`.
- `RunAt` is filled by SQL Server's `SYSUTCDATETIME()` default (UTC); scheduling uses local time.
- Errors while writing `ServiceRunLogs` are caught and logged locally only, so the service keeps running even if the table is missing or SQL Server is unavailable. No stored procedure is used for the insert.
- Task names written: `DatabaseBackup` and `MaintenanceHourly`.

---

## 14. Deployment

The repository contains **deployment documentation only** (`DEPLOYMENT.md`); there is no checked-in CI/CD pipeline, no live deployment configuration, and no evidence of an active Azure deployment. `DEPLOYMENT.md` describes two options (Azure App Service + Azure Static Web Apps, and IIS on Windows Server), but parts of it are outdated against the current tree (for example it lists only three SQL scripts, refers to generating a RefreshTokens script that is now checked in, and uses the old nested folder layout). Use the current setup in this README when preparing a deployment.

Minimum production checklist:

- Publish the API (`dotnet publish BackendClinicProject.csproj -c Release -o publish`) and **delete `publish/appsettings.Development.json` before shipping**. Because that file is tracked in Git, it will be copied by publish and contains local development credentials.
- Set environment variables at the host:
  - `ASPNETCORE_ENVIRONMENT=Production`
  - `ConnectionStrings__DefaultConnection=<production SQL connection string>`
  - `JWT__SECRET_KEY=<random key of at least 32 bytes; 48 bytes recommended, unique per environment>`
  - `Cors__AllowedOrigins__0=<exact frontend origin>` (plus additional indexes if needed) - **must override** the committed placeholder
  - optional: `JWT__ISSUER`, `JWT__AUDIENCE`, `JWT__EXPIRY_MINUTES`, `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` (behind proxy), `Smtp__*`
- Run all seven SQL scripts in order against `DBClinic`, add the two missing stored procedures, and seed at least one Admin account with `RoleID = 1`; set a strong `Security:EncryptionKey` before storing real SMTP/contact data and keep it stable. Note that data access reads the key from `appsettings.json` in the current directory, so changing it via environment variable alone is not consistently honored.
- Use a dedicated least-privilege SQL login for the API (and backup permissions for the maintenance worker).
- Serve the API over HTTPS; `UseHttpsRedirection` is always registered and HSTS + the global exception handler apply in non-Development.
- Keep the forgotten-password demo limitation in mind: single API instance only, codes are in memory and returned to the caller. If deploying multiple instances, replace the reset-code store/delivery first.
- Deploy the frontend (`ClinicWeb`, separate repository) as static files and point its `CONFIG.API_BASE` at the production API URL.
- Deploy `Medvero.Maintenance` separately if backups/cleanup are required; configure its connection string, backup folder, retention settings, and SQL Server backup permissions/folder access.
- Restrict access to the SQL server/database and back up `DBClinic` regularly.

Backup and log retention operations are handled by `Medvero.Maintenance` when deployed; otherwise schedule `dbo.DeleteOld_SecurityLogs` / `dbo.DeleteOld_ServiceRunLogs` / `dbo.DeleteExpired_RefreshTokens` and database backups manually.

---

## 15. Testing and Verification Status

- **Automated tests:** none. There are no test projects, test packages, or test commands in the repository.
- **CI/CD:** none. The local `.github/workflows` folder is empty; no workflow files are tracked.
- **Build:** verified locally with `dotnet build BackendClinicProject.sln --no-incremental` (SDK `11.0.100` building `net8.0`) - succeeded with **0 errors and 11 warnings**: `CA1416` platform warnings in `GlobalClasses/clsLogger.cs` (Windows Event Log APIs reachable on all platforms) and `CS8600` nullable warnings in `ClinicDataAccess/clsMedicalRecordDataAccess.cs`. The solution builds all six projects (`BackendClinicProject`, `ClinicBusinessLogic`, `ClinicDataAccess`, `SecurityLayer`, `ClinicDTO`, `Medvero.Maintenance`). The checked-in code was not modified for this README.
- **Launch behavior:** verified `dotnet run --no-build` (default profile) listens on `http://localhost:5130` and reports `Hosting environment: Development`. `--launch-profile https` uses `https://localhost:7037;http://localhost:5130` per `launchSettings.json`.
- **Database scripts:** script structure, procedure coverage, and live local database objects were checked with `sqlcmd`; this is how the two missing procedures, the `PatientsView` column differences, and the schema drift were identified. No end-to-end API test suite was run as part of this README update.

---

## 16. Limitations and Known Gaps

- **No default users/roles/seed data**; seeding requires generating a PBKDF2 hash (and encrypted phone value for a directly inserted person) and ensuring `RoleID = 1` for Admin.
- **Missing SQL objects in scripts:** `doc.Check_Doctor_Exists` and `pat.Check_Patient_Exists` break doctor/patient creation, and `PatientsView` lacks `ID`/`PersonID` (breaking `GET /api/Patient/AllPatientsView`), on a database built solely from checked-in scripts.
- **Base SQL script is not idempotent** and embeds SQL Server 2022 default-instance file paths and compatibility level 160; no migrations exist.
- **No Repository pattern, ORM, or data-layer interfaces/DI**; one inline password `UPDATE` remains in `clsUserDataAccess`.
- **No logout/revoke endpoint**; refresh tokens are stored raw; rotation is not atomic; password changes/resets do not invalidate existing refresh tokens.
- **Password reset is a demo** (in-memory, single-instance, code returned in response, no SMTP delivery); forgot-password reveals unknown emails via `404`.
- **Role self-escalation** for users with the `User` role through `PUT /api/Users/{id}`.
- **Role names are ignored for authorization**; only numeric `RoleID` enum values 0-5 work; custom/unmapped role IDs get no access; `Accountant` has no endpoints; `Roles.RoleName` is not unique.
- **Tracked dev configuration** (`appsettings.Development.json` and `launchSettings.json` with dev JWT key/connection string) despite `.gitignore`.
- **Fixed development `Security:EncryptionKey`** with inconsistent configuration override behavior between data access and email settings.
- **Production CORS placeholder** in `appsettings.Production.json` can mask missing origin configuration because the list is non-empty.
- **Handled controller exceptions may expose `ex.Message`** in `500`/`502` responses in several modules.
- **`Appointments.Datetime` is a SQL `date`** - time-of-day values are not stored.
- **`UsersView` inner-joins `Roles`**, hiding users with `NULL`/unmapped RoleID from the admin full list, forgot-password, notification recipient checks, and test-email recipient checks.
- **No audit-log viewer API/UI**, no automated tests, no CI, no rate limiter on `change-password`, and SMTP port 465 implicit SSL is unsupported.
- **`BackendClinicProject.http`** is still the default WeatherForecast template and does not contain usable API requests.
- **Docs drift:** `DEPLOYMENT.md`, `SECURITY_NOTES.md`, and comments in some source files describe earlier layouts/behavior; use current source and this README as the reference.

---

## 17. Troubleshooting

| Symptom | Likely cause | Fix |
|---|---|---|
| API exits at startup with `JWT configuration error` | `JWT:SECRET_KEY` missing or under 32 UTF-8 bytes | Set `JWT__SECRET_KEY` (or local `appsettings.Development.json`) to a long random value; use a unique production key. |
| API exits with `ConnectionStrings:DefaultConnection is not configured` | Connection string missing/empty for the active environment | Set `ConnectionStrings__DefaultConnection`, or for local dev ensure `appsettings.Development.json` exists/has a valid connection string. |
| API exits with `CORS configuration error` | Non-Development environment and `Cors:AllowedOrigins` is empty | Add at least one exact frontend origin via `Cors__AllowedOrigins__0` or config. |
| Browser CORS error in Production/non-Development | Frontend origin not in `Cors:AllowedOrigins`, or placeholder origin still in use | Set the exact scheme/host/port origins (no trailing slash), restart the API; Development allows any origin. |
| `dotnet run` listens only on `http://localhost:5130` and frontend cannot connect to `https://localhost:7037` | `dotnet run` picked the first profile, `http` | Run `dotnet run --launch-profile https` or update the frontend's `CONFIG.API_BASE`. |
| HTTPS calls fail in browser / certificate warning | Dev certificate not trusted | Run `dotnet dev-certs https --trust` and restart the API/browser. |
| Swagger returns `404` | Running in non-Development environment, or wrong URL/port | Run with `ASPNETCORE_ENVIRONMENT=Development`; check `/swagger` on the active listening port. |
| Login returns `500` on a fresh database | `RefreshTokens` table/procs missing, `AccountLockout` script not applied, or other missing schema object | Run all scripts in the order in [Database setup](#71-database-setup). Check Event Log (source `ClinicSystemAPI`) or the response for the underlying error. |
| Creating a doctor or patient returns `500` / "Could not find stored procedure" | Missing `doc.Check_Doctor_Exists` or `pat.Check_Patient_Exists` | Run the repair SQL in [Critical script gaps](#critical-script-gaps-missing-procedures-and-patientsview-columns). |
| `GET /api/Patient/AllPatientsView` returns `500` / index-out-of-range | Checked-in `PatientsView` lacks `ID` and `PersonID` columns read by the data access layer | Recreate the view with the repair SQL in [Critical script gaps](#critical-script-gaps-missing-procedures-and-patientsview-columns). |
| `/api/Settings/Email` or `/api/Notifications/*` fails with missing `Ensure_EmailSettingsTable`/other proc | `EmailSettings.sql` not run | Run `DataBase/EmailSettings.sql`; then save SMTP settings as Admin. |
| Login returns `423 Locked` | 5 consecutive wrong passwords in 15 minutes, or still within lockout window | Wait until `Retry-After`/lockout expires, or reset lockout in SQL (`EXEC usr.Reset_FailedLogins @ID = <user id>;`). Check `Users.FailedLoginCount`/`LockedUntil`. |
| `429 Too many attempts` | Auth endpoint per-IP rate limit exceeded (or >5 reset-code attempts) | Wait for the 1-minute window (or request a new reset code). Behind a proxy, set `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` so real client IPs are seen. |
| Forgot-password code stops working after API restart or on another instance | In-memory demo reset store | Use a single API instance for testing; request a new code. Replace the store/delivery for real multi-instance use. |
| Admin user gets `403` on `/api/Users/*`, `/api/Roles/*`, `/api/Settings/*` | User's `RoleID` is not `1` (role name is irrelevant to authorization) or token was issued before the role change | Set `Users.RoleID = 1` for the Admin role row with `ID = 1`; obtain a new token (login or refresh). |
| Existing user is missing from `AllUsersFullData`, forgot-password says no account, or notification says email does not belong to a user | User's `RoleID` is `NULL` or references a missing `Roles` row, so `UsersView` inner join excludes them (or email differs/empty) | Give the user a valid `RoleID` existing in `Roles`, ensure the person has the expected email, and re-test. |
| 500 response contains raw SQL/SMTP details | Handled controller exceptions return `ex.Message` | Look at the message to fix the underlying issue; treat responses as sensitive. This is a known code gap, not the production generic handler. |
| SMTP test fails / password disappears after changing `Security:EncryptionKey` | Key change prevents decrypting stored SMTP password; data access reads key from `appsettings.json` only | Restore the original key or re-enter the SMTP password in Settings; align configuration sources before rotating keys. |
| Test email or notification recipient rejected | Recipient must be the configured sender or an email belonging to a user in `UsersView` | Use the sender address or a registered user's email; ensure that user's `RoleID` maps to an existing role. |
| Patient sees `403` on own appointment/invoice/record | `PersonID` claim does not map to a `Patients` row via `pat.Get_PatientByPersonID`, or record belongs to another patient | Ensure a `Patients` row exists with `PersonID` equal to the user's `PersonID`, and that the record is linked to that patient. |
| Maintenance worker exits immediately | `ConnectionStrings:DefaultConnection` empty/missing (worker has its own appsettings, and `appsettings.Development.json` there is not committed) | Set `ConnectionStrings__DefaultConnection` or create `Medvero.Maintenance/appsettings.Development.json`; verify the worker path/folder is the current directory. |
| Maintenance backup fails | `BackupFolder` not absolute or contains forbidden characters; SQL login lacks backup permission; SQL Server service account cannot write to folder; database is not named `DBClinic` | Fix `Maintenance:BackupFolder`, grant backup rights, grant folder write access to the SQL Server service account, ensure database name `DBClinic`; inspect `dbo.ServiceRunLogs` and worker console logs. |
| `dotnet publish` output contains local credentials | `appsettings.Development.json` is tracked and copied on publish | Delete `publish/appsettings.Development.json` before packaging/deploying, and never deploy development keys/connection strings. |

---

## 18. Related Repositories and Documentation

- **Frontend repository:** `ClinicWeb` (`https://github.com/zidann77/ClinicWeb.git`), a separate repo containing the vanilla JavaScript SPA; it talks to this API using `CONFIG.API_BASE` (default `https://localhost:7037/api`). See the frontend README for frontend setup, pages, and client-side behavior.
- **Backend repository:** `ClinicSystem_Backend` (`https://github.com/zidann77/ClinicSystem_Backend.git`).
- **`DEPLOYMENT.md`:** authored deployment guide covering Azure App Service + Azure Static Web Apps and IIS. Treat as deployment guidance, not evidence of a live deployment; update for the current script list/layout as needed.
- **`SECURITY_NOTES.md`:** security design notes; several statements are stale relative to current code (tracked development config, RefreshTokens script availability, CORS placeholder behavior, handled-exception error leakage). Use this README and the current source as the reference.
- **`BackendClinicProject.http`:** default template file (WeatherForecast sample); not an API request collection.
- **`LICENSE.txt`:** MIT license text with `[year] [fullname]` placeholders still to be filled in.

---

## 19. License

MIT - see [LICENSE.txt](LICENSE.txt). Replace the `[year] [fullname]` placeholders in that file with the appropriate copyright details.
