# Security Notes — Medvero Clinic Management System

This document explains how secrets and configuration are handled in Medvero,
what is safe for local development, and what **must** be done before going to
production.

> Short version: **Development settings stay on your machine. Production
> secrets come from environment variables only and are never committed.**

---

## 1. Why `appsettings.Development.json` is gitignored

`appsettings.Development.json` contains two sensitive values:

- the **development SQL Server connection string** (currently using the `sa`
  account with a weak local password), and
- the **development JWT signing key** (`JWT:SECRET_KEY`), which is also present
  in `Properties/launchSettings.json` for local convenience.

Because this file holds real credentials it is listed in `.gitignore` and is
**not committed**. A fresh clone must create its own copy (see
[README.md](README.md#2-backend-api) and the template in `.env.example`).

`appsettings.Production.json` **is** committed because it contains only empty
placeholders (`""`). In Production those empty values are replaced at deploy
time by environment variables (see section 3).

> Before every commit, run `git status` and make sure
> `appsettings.Development.json` does **not** appear in the list of changes
> to be committed.

### If the file is already tracked in an existing repository

Adding a file to `.gitignore` does not stop Git from tracking a file that was
already committed earlier. To remove it from the index while keeping your
local copy:

```bash
git rm --cached appsettings.Development.json
git commit -m "Stop tracking local development config"
```

If the repository was already pushed to a shared remote, treat the old
`sa` password as exposed (see section 2) and consider removing the file from
history with a tool such as `git filter-repo` or BFG Repo-Cleaner.

---

## 2. Development credentials (`sa` / weak password)

The local connection string uses SQL Server's `sa` login with a short,
guessable password. This is acceptable **only for a local development
database** that is not reachable from the network.

Recommendations (in order of preference):

1. **Switch local development to Windows Authentication.** Replace the
   connection string in `appsettings.Development.json` with:

   ```
   Server=localhost;Database=DBClinic;Trusted_Connection=True;TrustServerCertificate=True;
   ```

   (This is the same example shown in `.env.example`.)

2. **Or rotate the `sa` password** to a strong value and update your local
   `appsettings.Development.json` accordingly.

3. **Never reuse** the `sa` account or its password on a production server.
   Use a dedicated least-privilege SQL login (only the permissions the
   `DBClinic` database needs) or a managed identity / Entra ID where available.

4. Restrict SQL Server to local connections (Shared Memory / Named Pipes /
   local TCP only) unless a firewall-protected remote connection is required.

---

## 3. Production secrets (REQUIRED environment variables)

In Production (`ASPNETCORE_ENVIRONMENT=Production`) the API **refuses to
start** if the connection string, the JWT secret, or the CORS allow-list is
missing. ASP.NET Core maps `__` (double underscore) to `:` in configuration,
so `ConnectionStrings__DefaultConnection` becomes
`ConnectionStrings:DefaultConnection`.

| Environment variable | Required | Notes |
|---|---|---|
| `ConnectionStrings__DefaultConnection` | Yes | SQL Server connection string. `appsettings.Production.json` leaves it empty. |
| `JWT__SECRET_KEY` | Yes | Signing key for access tokens. Must be at least 32 bytes (the app fails fast otherwise). Use **unique random 48 bytes** in production. |
| `JWT__ISSUER` | Recommended | `ClinicApi` (defaults to `ClinicApi` when empty). |
| `JWT__AUDIENCE` | Recommended | `ClinicApiUsers` (defaults to `ClinicApiUsers` when empty). |
| `JWT__EXPIRY_MINUTES` | Optional | Access-token lifetime, default `30`. |
| `Cors__AllowedOrigins__0` (and `__1`, ...) | Yes | Exact frontend origin(s), e.g. `https://clinic.example.com` — scheme + host (+ port), no trailing slash. |
| `ASPNETCORE_ENVIRONMENT` | Yes | Must be `Production` on the server. |
| `ASPNETCORE_FORWARDEDHEADERS_ENABLED` | Behind a proxy | Set to `true` on Azure App Service / IIS behind ARR so client IPs and HTTPS scheme are forwarded correctly. |

### Generating a production JWT secret

Run this in PowerShell and store the result in a secret manager (Azure Key
Vault, App Service settings, IIS configuration, etc.) — never in source code:

```powershell
[Convert]::ToBase64String((1..48 | ForEach-Object { Get-Random -Maximum 256 }))
```

Rules for `JWT__SECRET_KEY`:

- **Never reuse** the development key from `appsettings.Development.json` or
  `Properties/launchSettings.json` in production.
- Use a different key per environment (staging, production, ...).
- Changing the key immediately invalidates all existing access tokens, so
  plan rotations (users simply log in again).
- Treat the key like a database password — do not put it in `appsettings.Production.json`,
  screenshots, chat messages or commits.

### Other tracked placeholders to review

- **`Security:EncryptionKey` in `appsettings.json`** is a fixed development
  placeholder (it is used to AES-encrypt the stored SMTP password). Before
  storing real SMTP credentials in production, replace it with a strong random
  value and keep it secret. Note: `SecurityLayer/clsSecuritySettings.cs` reads
  this value directly from `appsettings.json`, so environment variables do not
  override it unless that helper is updated to use the application's
  configuration. (Do not reuse the development value in production.)
- **`Properties/launchSettings.json`** contains the development JWT key and is
  tracked in Git. It is only used by `dotnet run` on a developer machine and
  is never loaded in Production — never reuse its key in Production.
- **`.env` / `.env.example`**: `.env.example` is a safe template. The API does
  not bundle a dotenv loader, so a local `.env` file is only a reference for
  hosts that read environment files; set real environment variables on the
  server. `.env` and `.env.*` (except `.env.example`) are gitignored.

---

## 4. Security features already implemented

Keep these working when making future changes:

**Authentication & passwords**

- Passwords are stored as salted **PBKDF2-SHA256** hashes (16-byte random
  salt, 10,000 iterations, 32-byte derived key) — never plaintext.
- Access tokens are JWTs signed with HMAC-SHA256; issuer, audience, lifetime
  and signing key are validated on every request.
- **Refresh tokens are rotated**: each successful `/api/Auth/refresh` revokes
  the old token and issues a new one; revoked/expired tokens are rejected.
- Deactivated accounts receive `403` only after the password check, so the
  endpoint does not reveal which accounts exist.
- Password reset codes are 6 digits, expire after 10 minutes and allow at most
  5 attempts. They are stored **in memory** (demo implementation): a restart
  clears them, and the reset flow assumes a single API instance. Do not scale
  out to multiple instances without moving this storage to a shared store.
- The login page's "Remember me" stores **only the username** in
  `localStorage` — the password is never saved or pre-filled.

**Rate limiting (per client IP, fixed 1-minute window)**

| Endpoint | Policy | Limit |
|---|---|---|
| `POST /api/Auth/login` | `LoginPolicy` | 5 requests / minute |
| `POST /api/Auth/refresh` | `RefreshPolicy` | 10 requests / minute |
| `POST /api/Auth/forgot-password` | `ForgotPasswordPolicy` | 3 requests / minute |
| `POST /api/Auth/reset-password` | `ResetPasswordPolicy` | 5 requests / minute |

Rejections return `429 Too Many Requests` with `Retry-After: 60` and
`{ "message": "Too many attempts, wait 1 minute before trying again." }`.
Because limits are per IP, they depend on real client IPs being forwarded
correctly behind a proxy (`ASPNETCORE_FORWARDEDHEADERS_ENABLED=true`).

**Audit logs (`dbo.SecurityLogs`)**

The API writes an audit row (event type, user ID/username when known, IP
address, timestamp, details) for these events:

- **Auth events:** `LoginSuccess`, `LoginFail`, `RefreshSuccess`, `RefreshFail`, `AccountLocked`, `AccountUnlocked`, `PasswordChange`, `PasswordReset`, `AccountDeactivated`, `RateLimitExceeded`
- **CRUD events (24):** `PersonCreated`, `PersonUpdated`, `PersonDeleted`, `PatientCreated`, `PatientUpdated`, `PatientDeleted`, `DoctorCreated`, `DoctorUpdated`, `DoctorDeleted`, `AppointmentCreated`, `AppointmentUpdated`, `AppointmentDeleted`, `MedicalRecordCreated`, `MedicalRecordUpdated`, `MedicalRecordDeleted`, `InvoiceCreated`, `InvoiceUpdated`, `InvoiceDeleted`, `UserCreated`, `UserUpdated`, `UserDeleted`, `RoleCreated`, `RoleUpdated`, `RoleDeleted`
- **Admin ops (3):** `EmailSettingsUpdated`, `EmailSettingsTested`, `NotificationSent`

`DataBase/SecurityLogs.sql` creates the table and stored procedures
(`Insert_SecurityLog`, `GetRecent_SecurityLogs`, `DeleteOld_SecurityLogs`).
The cleanup procedure exists to delete rows older than a chosen number of days
(default 90) — schedule it or call it periodically if you need retention
limits. Keep the table out of reach of the public API: it contains usernames
and IP addresses.

**Production hardening**

- Swagger UI is enabled only in `Development`; in `Production` it returns 404.
- HSTS (`Strict-Transport-Security`) and HTTPS redirection are applied in
  `Production` — serve the API over HTTPS only.
- CORS in `Production` allows only the origins listed in `Cors:AllowedOrigins`;
  `Development` allows any origin so a local static frontend can call the API.
- Unhandled exceptions in `Production` are logged (Windows Event Log via
  `clsLogger`) and clients receive only `{ "message": "An error occurred." }`.

**General hygiene**

- Error messages returned by auth endpoints are intentionally generic for
  unexpected failures; stack traces are never returned in Production.
- When reporting bugs, never paste connection strings, JWT keys, `.env` files
  or real user data. Use placeholders such as `<your-password>`.

---

## 5. Checklist before every push and every deploy

- [ ] `git status` shows no `appsettings.Development.json`, `.env`, `.pem`,
      `.key`, `.pfx`, `.p12`, `secrets.json`, `*.bak`, logs, `bin/`, `obj/`,
      `publish/` or `.vs/` entries.
- [ ] `git ls-files | grep -i appsettings` lists only `appsettings.json` and
      `appsettings.Production.json` (plus any `.example` files).
- [ ] `appsettings.Production.json` still contains only empty placeholders.
- [ ] In Production, `ConnectionStrings__DefaultConnection`,
      `JWT__SECRET_KEY` and `Cors__AllowedOrigins__0` are set as server-side
      environment variables, and `ASPNETCORE_ENVIRONMENT=Production`.
- [ ] The production JWT key is different from every development key and is at
      least 32 bytes (48 random bytes recommended).
- [ ] The local `sa` password has been rotated or Windows authentication
      (`Trusted_Connection=True`) is used instead.
- [ ] HTTPS is enforced on the server and the production database is not
      publicly reachable.
