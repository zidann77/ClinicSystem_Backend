# Medvero — Clinic Management System

A complete, dependency-free clinic management system: an **ASP.NET Core 8** REST API backed by **SQL Server**, paired with a **Vanilla JavaScript** single-page frontend.

**`.NET 8`** · **`Vanilla JS`** · **`SQL Server`** · **`JWT Auth`** · **`Refresh Tokens`**

---

## Table of Contents

1. [Features](#features)
2. [Tech Stack](#tech-stack)
3. [Architecture](#architecture)
4. [Project Structure](#project-structure)
5. [Prerequisites](#prerequisites)
6. [Getting Started](#getting-started)
7. [Environment Variables](#environment-variables)
8. [API Overview](#api-overview)
9. [Security](#security)
10. [Deployment](#deployment)
11. [License](#license)
12. [Author](#author)

---

## Features

### Authentication & Account Management

- **JWT access tokens** (HMAC-SHA256, lifetime configured by `JWT:EXPIRY_MINUTES`, default 30 minutes).
- **Refresh tokens with rotation** — every refresh revokes the old token and issues a new one; revoked or expired tokens are rejected. Tokens are stored in the `RefreshTokens` table.
- **Automatic silent refresh** in the frontend: `apiRequest()` retries a request once after a `401` (except on the auth endpoints themselves) and stores the new tokens through `TokenStore`.
- **Rate limiting** on the auth endpoints (per client IP, fixed 1-minute window):

  | Endpoint | Limit |
  |---|---|
  | `POST /api/Auth/login` | 5 / minute |
  | `POST /api/Auth/refresh` | 10 / minute |
  | `POST /api/Auth/forgot-password` | 3 / minute |
  | `POST /api/Auth/reset-password` | 5 / minute |

- **Forgot password → reset password → change password** flows. Reset uses a 6-digit code valid for 10 minutes with at most 5 attempts (in-memory, demo implementation — see `SECURITY_NOTES.md`).
- Deactivated accounts are rejected with `403` after the password check.
- Passwords are stored as salted **PBKDF2-SHA256** hashes, never plaintext.
- "Remember me" stores **only the username** in `localStorage` — never the password.

### Security Hardening

- **Audit trail** in `dbo.SecurityLogs` covering **37 event types** (10 auth, 24 CRUD, 3 admin). See `SECURITY_NOTES.md` for the full list.
- **CORS** — Production uses an explicit allow-list (`Cors:AllowedOrigins`); Development allows any origin for local static frontends.
- **HSTS + HTTPS redirection** in Production.
- **Swagger UI only in Development** (returns 404 in Production).
- **Generic production errors** — unhandled exceptions are logged (Windows Event Log via `clsLogger`) and clients receive only `{ "message": "An error occurred." }`.
- **Secrets from configuration / environment variables**, never hardcoded in committed files. Production fails fast when the connection string is missing/empty, the JWT key is missing or shorter than 32 bytes, or the CORS allow-list is empty.
- Rate-limit rejections return `429` with `Retry-After: 60` and a JSON message.

### Clinic Modules

- **Dashboard** built from real API data: 8 KPI cards, 5-month appointments bar chart, patients-by-status donut chart, recent appointments and invoices, quick actions.
- **People** — central registry of patients, doctors and users.
- **Patients** — linked to a person, with status, age and medical notes.
- **Doctors** — linked to a person, with specialization and availability.
- **Appointments** — patient, doctor, date/time, status, notes, linked medical record and invoice.
- **Medical Records** — visit diagnosis, prescription and notes.
- **Invoices** — date, amount, payment method (Cash / Visa / Bank Transfer), status (Pending / Paid / Cancelled / Overdue), linked appointment.
- **Users** and **Roles** — administration (only the `Admin` role can open the Users and Roles pages).
- **Searchable appointment picker** when creating an invoice, and a **person picker** when creating a patient.
- **Email notifications** — SMTP status, send email, and email settings endpoints; when SMTP is not configured the frontend falls back to the user's default mail client.

### User Experience

- **CSV export** on People, Patients and Invoices — exports the *entire filtered list* (not just the current page) with a UTF-8 BOM and proper quoting.
- **Print / Save as PDF invoice** — opens a clean A4 layout in a new window and triggers the browser print dialog.
- Global search, status filters and pagination on every CRUD page.
- **Dark mode** (persisted in `localStorage`) and a responsive sidebar / layout.
- Modals, toast notifications and delete-confirmation dialogs.

---

## Tech Stack

| Layer | Technology | Version / Notes |
|---|---|---|
| Runtime | ASP.NET Core Web API | .NET 8 (`net8.0`) |
| Data access | ADO.NET — `Microsoft.Data.SqlClient` | 7.0.1 — stored procedures only, no ORM |
| Auth | `Microsoft.AspNetCore.Authentication.JwtBearer` | 8.0.0 |
| Tokens | `System.IdentityModel.Tokens.Jwt`, `Microsoft.IdentityModel.Tokens` | 8.16.0 |
| API docs | `Swashbuckle.AspNetCore` (Swagger UI) | 6.6.2 — Development only |
| Logging | Windows Event Log (`System.Diagnostics.EventLog`) | via `GlobalClasses/clsLogger.cs` |
| Database | SQL Server (Express, Developer or LocalDB) | SQL Server 2016 SP1+ (`CREATE OR ALTER`); database `DBClinic` |
| Frontend | HTML5, CSS3 (custom properties), Vanilla JavaScript (ES6+) | no framework, no bundler |
| CSS / icons / fonts | Lucide icons, Font Awesome 6.7.2, Google Fonts (Inter) | loaded from CDNs in `index.html` — no npm install required |
| Password hashing | PBKDF2-SHA256 (Rfc2898DeriveBytes) | 16-byte salt, 10,000 iterations (`SecurityLayer/clsPasswordHasher.cs`) |

---

## Architecture

```
┌──────────────────────────────┐        HTTPS / JSON        ┌──────────────────────────────┐        T-SQL (stored procedures)      ┌──────────────────────┐
│  ClinicWeb (browser SPA)     │  ───────────────────────▶  │  ASP.NET Core 8 Web API      │  ─────────────────────────────────▶  │  SQL Server          │
│  HTML + CSS + Vanilla JS     │  ◀───────────────────────  │  BackendClinicProject        │  ◀─────────────────────────────────  │  DBClinic            │
└──────────────────────────────┘   Bearer access token     └──────────────────────────────┘                                       └──────────────────────┘
```

**Backend layers**

```
Controllers  →  ClinicBusinessLogic  →  ClinicDataAccess  →  SQL Server (stored procedures)
     │                  │                       │
     └─────────────── ClinicDTO (shared data-transfer objects, data annotations)
```

- Controllers validate the request and call business-logic classes (e.g. `clsUser`, `clsRefreshToken`, `clsSecurityLog`).
- Business logic enforces rules (hashing, token generation/rotation, audit logging).
- Data access classes open a `SqlConnection` using `clsDataAccessSettings.ConnectionString`, which `Program.cs` fills from `ConnectionStrings:DefaultConnection` before the app starts.

**Frontend request pattern**

```
Page  →  DataAPI.getPatients()  →  apiRequest("/Patient/AllPatientsView")
                                           │
                                           ├─ adds  Authorization: Bearer <access token>
                                           ├─ on 401 (not an /Auth/* path): calls /Auth/refresh once,
                                           │   saves the new tokens in TokenStore, retries the request
                                           └─ if refresh fails: clears tokens and redirects to login.html
```

- `DataAPI` (`js/data/apiClient.js`) is the single place that knows every endpoint path.
- `apiRequest` (`js/auth/api.js`) is the single HTTP helper: base URL from `CONFIG.API_BASE`, 20-second timeout, JSON handling, bearer header, automatic refresh, normalised error objects.
- `TokenStore` keeps the access token and refresh token; `AuthAPI` exposes `login`, `refresh`, `logout`, `me` and `isAdmin`.
- `js/app.js` is a hash router (`#dashboard`, `#people`, `#patients`, …). `js/auth/guard.js` keeps unauthenticated visitors on `login.html` and non-admins out of `#users` / `#roles`.

**Request pipeline order in `Program.cs`**

1. Exception handler + HSTS (Production only)
2. `UseHttpsRedirection`
3. `UseCors`
4. `UseRouting`
5. `UseRateLimiter`
6. `UseAuthentication` → `UseAuthorization`
7. Controllers

---

## Project Structure

```
Medvero/                                  ← repository root (docs and git files live here)
├── .gitignore
├── .gitattributes
├── README.md
├── SECURITY_NOTES.md
├── DEPLOYMENT.md
├── LICENSE.txt
│
├── BackendClinicProject/                 ← ASP.NET Core solution
│   ├── BackendClinicProject.sln
│   ├── BackendClinicProject.csproj       ← Web API project (the .sln sits next to it)
│   ├── Program.cs
│   ├── appsettings.json                  ← logging, SMTP placeholders, shared settings
│   ├── appsettings.Development.json      ← gitignored: local connection string + dev JWT key
│   ├── appsettings.Production.json       ← tracked: empty placeholders only
│   ├── .env.example                      ← template for environment variables
│   ├── Controllers/                      ← Auth, People, Patient, Doctors, Appointments,
│   │                                       MedicalRecords, Invoices, Users, Roles,
│   │                                       Notifications, Settings
│   ├── ClinicDTO/                        ← request/response/data-transfer objects
│   ├── ClinicDataAccess/                 ← ADO.NET + stored procedure calls
│   ├── ClinicBusinessLogic/              ← business rules, validation, audit logging
│   ├── SecurityLayer/                    ← PBKDF2 password hasher, AES helper
│   ├── GlobalClasses/                    ← clsLogger, clsJWT
│   ├── Services/                         ← EmailService, EmailSettingsService
│   ├── DataBase/                         ← SQL setup scripts (tables + procedures)
│   ├── Properties/launchSettings.json
│   └── BackendClinicProject.http
│
└── ClinicWeb/                            ← Vanilla JS frontend (no build step)
    ├── login.html
    ├── forgot-password.html
    ├── index.html                        ← the SPA shell (loads every script)
    ├── css/
    │   ├── reset.css  variables.css  layouts.css
    │   ├── components.css  pages.css
    │   └── login.css  auth.css  forgot-password.css
    └── js/
        ├── config.js                     ← CONFIG.API_BASE, localStorage keys, theme
        ├── app.js                        ← hash router + page bootstrap
        ├── auth/                         ← api.js, login.js, forgot-password.js, guard.js
        ├── data/                         ← apiClient.js (DataAPI), mockData.js (legacy fixtures)
        ├── components/                   ← navbar.js, sidebar.js, modal.js, table.js, toast.js
        ├── pages/                        ← dashboard + 9 CRUD pages
        └── utils/                        ← enums.js, formatters.js, validators.js,
                                            csvExport.js, printInvoice.js
```

> **Note on the current development machine:** the backend and frontend currently
> live in two separate Git repositories (`ClinicSystem_Backend` and `ClinicWeb`).
> When assembling the single `Medvero/` delivery repository, place the five root
> files (`.gitignore`, `.gitattributes`, `README.md`, `SECURITY_NOTES.md`,
> `DEPLOYMENT.md`) at its root, copy the backend folder to `BackendClinicProject/`
> and the frontend folder to `ClinicWeb/`. **Remove any nested `.git` folders**
> from the copies before running `git init` at the root — otherwise Git treats
> them as embedded repositories and does not add their files.
> See the final git commit instructions in the delivery notes.

---

## Prerequisites

- **.NET 8 SDK** — `dotnet --version` should report `8.x`.
- **SQL Server** — Express, Developer or LocalDB (SQL Server 2016 SP1 or newer,
  because the scripts use `CREATE OR ALTER PROCEDURE`), plus SQL Server
  Management Studio (SSMS) or `sqlcmd`.
- A modern **browser** and a **static file server** — VS Code's
  [Live Server](https://marketplace.visualstudio.com/items?itemName=ritwickdey.LiveServer)
  extension is recommended (no Node.js or bundler is needed for the app itself).
- Optional: a trusted ASP.NET Core HTTPS development certificate
  (`dotnet dev-certs https --trust`).

---

## Getting Started

### 1. Database

1. Create (or restore) an empty database named **`DBClinic`** on your SQL Server
   instance.
2. Run the SQL scripts against `DBClinic` — in this order:
   - `BackendClinicProject/DataBase/Clinic_DataBase.sql` — tables
     (`People`, `Roles`, `Users`, `Doctors`, `Patients`, `Appointments`,
     `Invoices`, `MedicalRecords`) and their CRUD stored procedures.
   - `BackendClinicProject/DataBase/AccountLockout.sql` — lockout columns on
     `dbo.Users` plus the account-lockout stored procedures.
   - `BackendClinicProject/DataBase/SecurityLogs.sql` — `dbo.SecurityLogs`
     table plus `Insert_SecurityLog`, `GetRecent_SecurityLogs` and
     `DeleteOld_SecurityLogs`.
   - `BackendClinicProject/DataBase/RefreshTokens.sql` — `dbo.RefreshTokens`
     table plus `Insert_RefreshToken`, `Get_RefreshTokenByToken`,
     `Revoke_RefreshToken`, `RevokeAll_RefreshTokensForUser` and
     `DeleteExpired_RefreshTokens`.
   - `BackendClinicProject/DataBase/EmailSettings.sql` — SMTP settings table
     and its stored procedures.
   - `BackendClinicProject/DataBase/PatientByPersonId.sql` — patient lookup by
     `PersonID`.
   - `BackendClinicProject/DataBase/ServiceRunLogs.sql` — maintenance-service
     run-log table and cleanup procedure.
   All feature scripts are idempotent and safe to re-run.
3. **Users:** the project ships no default credentials. Use your existing
   `DBClinic` data, or — for a brand-new database — seed a role named `Admin`
   in `dbo.Roles` and one user in `dbo.Users` whose password is a PBKDF2 hash
   produced by `SecurityLayer.clsPasswordHasher.HashPassword(...)`
   (format `base64(salt):base64(hash)`). After that, sign in as that user and
   manage additional users and roles from the **Users** and **Roles** pages.
   Role names are compared case-insensitively; `Admin` unlocks the admin pages.

### 2. Backend (API)

```powershell
cd BackendClinicProject
dotnet restore
dotnet run
```

- The default **HTTPS** profile listens on `https://localhost:7037`
  (and `http://localhost:5130`). Swagger UI (Development only) is at
  `https://localhost:7037/swagger`.
- Configuration comes from **environment variables** (including the ones
  `Properties/launchSettings.json` sets for you) overriding
  `appsettings.Development.json`, which overrides `appsettings.json`.
- `appsettings.Development.json` is **gitignored** and must exist locally. On a
  fresh clone, create it with your own values (the values below are examples
  only — replace the password / key):

  ```json
  {
    "ConnectionStrings": {
      "DefaultConnection": "Server=.;Database=DBClinic;User Id=sa;Password=<your-local-password>;TrustServerCertificate=True;"
    },
    "JWT": {
      "SECRET_KEY": "<any random text of at least 32 bytes for local dev>",
      "ISSUER": "ClinicApi",
      "AUDIENCE": "ClinicApiUsers",
      "EXPIRY_MINUTES": 30
    }
  }
  ```

  Alternatively use Windows Authentication for the local database:
  `Server=localhost;Database=DBClinic;Trusted_Connection=True;TrustServerCertificate=True;`
  (see `.env.example`).
- The API **fails fast** at startup with a clear message if the connection
  string is missing/empty or if `JWT:SECRET_KEY` is missing or shorter than
  32 bytes.

### 3. Frontend (ClinicWeb)

1. Make sure `CONFIG.API_BASE` in `ClinicWeb/js/config.js` points at your API.
   The default is `https://localhost:7037/api`.
2. Serve the folder with a static server — for example, in VS Code right-click
   `login.html` → **Open with Live Server** (`http://localhost:5500/login.html`).
3. Trust the ASP.NET Core development HTTPS certificate once
   (`dotnet dev-certs https --trust`), or the browser will block calls to
   `https://localhost:7037` and the login page will report that it cannot reach
   the server.
4. Open `login.html` and sign in with a user from `dbo.Users`. On success you
   are redirected to `index.html#dashboard`. After the access token expires, the
   next API call refreshes it silently and retries.

---

## Environment Variables

ASP.NET Core maps `__` (double underscore) to `:` in configuration. Variables
are read from the real process environment; the `.env.example` file is only a
reference template (the app does not bundle a dotenv loader).

| Variable | Development | Production | Notes |
|---|---|---|---|
| `ConnectionStrings__DefaultConnection` | `appsettings.Development.json` (gitignored) | **Required** env var | SQL Server connection string (`appsettings.Production.json` leaves it `""`). App fails fast if empty. |
| `JWT__SECRET_KEY` | `appsettings.Development.json` / `Properties/launchSettings.json` | **Required** env var | HMAC-SHA256 signing key, minimum 32 bytes. Use **unique random 48 bytes** in production — never reuse the dev key. App fails fast if missing or too short. |
| `JWT__ISSUER` | `ClinicApi` | `ClinicApi` | Fixed; defaults to `ClinicApi` when empty. |
| `JWT__AUDIENCE` | `ClinicApiUsers` | `ClinicApiUsers` | Fixed; defaults to `ClinicApiUsers` when empty. |
| `JWT__EXPIRY_MINUTES` | `30` | `30` | Access-token lifetime in minutes (non-positive values fall back to 30). |
| `Cors__AllowedOrigins__0` (and `__1`, …) | Not used — Development allows any origin | **Required** (at least one) | Exact frontend origin: scheme + host (+ port), **no trailing slash**, e.g. `https://clinic.example.com`. App fails fast if the list is empty. |
| `ASPNETCORE_ENVIRONMENT` | `Development` | `Production` | Controls Swagger, HSTS, exception handling, CORS mode and the fail-fast checks. |
| `ASPNETCORE_FORWARDEDHEADERS_ENABLED` | Not needed | `true` behind Azure App Service / a proxy | Ensures the real client IP and HTTPS scheme are visible to rate limiting, audit logs and HTTPS redirection. |

> **`Security:EncryptionKey`** in `appsettings.json` is a development placeholder
> used to AES-encrypt the stored SMTP password. Replace it with a real secret
> before storing production SMTP credentials — see `SECURITY_NOTES.md`.

---

## API Overview

Base URL (development): `https://localhost:7037/api`

### Auth endpoints — `/api/Auth`

| Method | Endpoint | Auth | Rate limit | Body (JSON) | Success response |
|---|---|---|---|---|---|
| `POST` | `/api/Auth/login` | Anonymous | 5 / min | `{ "Username": "...", "Password": "..." }` | `200 { token, refreshToken, expiresIn }` |
| `POST` | `/api/Auth/refresh` | Refresh token in body | 10 / min | `{ "RefreshToken": "..." }` | `200 { token, refreshToken, expiresIn }` (old token revoked) |
| `POST` | `/api/Auth/forgot-password` | Anonymous | 3 / min | `{ "Email": "..." }` | `200` (demo flow returns a 6-digit code; 10-minute lifetime) |
| `POST` | `/api/Auth/reset-password` | Anonymous | 5 / min | `{ "Email": "...", "Code": "123456", "NewPassword": "..." }` | `200 { message }` |
| `POST` | `/api/Auth/change-password` | **Bearer** | — | `{ "CurrentPassword": "...", "NewPassword": "..." }` | `200 { message }` |

Common auth errors: `400` validation, `401` invalid credentials / invalid or
expired refresh token, `403` deactivated account (login) or forbidden
(change-password), `404` unknown email (forgot-password), `429` rate limit
exceeded, `500` generic server error. A `429` response includes
`Retry-After: 60` and `{ "message": "Too many attempts, wait 1 minute before trying again." }`.

### CRUD & other endpoints — all require `Authorization: Bearer <access token>`

List endpoints return JSON arrays; single-item endpoints accept/return the DTO
fields used by the frontend (camelCase or PascalCase are both handled by the
pages).

| Module | Base route | Endpoints used by the frontend |
|---|---|---|
| People | `/api/People` | `GET AllPeople`, `GET {id}`, `POST AddNew`, `PUT {id}`, `DELETE {id}` |
| Patients | `/api/Patient` | `GET AllPatientsView`, `GET {id}`, `POST AddNew`, `PUT {id}`, `DELETE {id}` |
| Doctors | `/api/Doctors` | `GET AllDoctorsView`, `GET {id}`, `POST AddNew`, `PUT {id}`, `DELETE {id}` |
| Appointments | `/api/Appointments` | `GET AllAppointments`, `GET {id}`, `POST AddNew`, `PUT {id}`, `DELETE {id}` |
| Medical Records | `/api/MedicalRecords` | `GET AllMedicalRecords`, `GET {id}`, `POST AddMedicalRecord`, `PUT {id}`, `DELETE {id}` |
| Invoices | `/api/Invoices` | `GET AllInvoices`, `GET {id}`, `POST AddNew`, `PUT {id}`, `DELETE {id}` |
| Users | `/api/Users` | `GET AllUsers`, `GET AllUsersFullData`, `POST AddNew`, `PUT {id}`, `DELETE {id}` |
| Roles | `/api/Roles` | `GET AllRoles`, `POST AddNew`, `PUT {id}`, `DELETE {id}` |
| Notifications | `/api/Notifications` | `GET EmailStatus`, `POST SendEmail` |
| Settings | `/api/Settings` | `GET Email`, `PUT Email`, `POST Email/Test` |

Explore the exact request/response schemas in **Swagger UI**
(`https://localhost:7037/swagger`) while running in Development.

---

## Security

Full details, production secret requirements and a pre-push checklist live in
**[SECURITY_NOTES.md](SECURITY_NOTES.md)**. Highlights:

- Rate limits: **5** login / **10** refresh / **3** forgot-password / **5**
  reset-password requests per minute per IP; rejections are logged as
  `RateLimitExceeded`.
- Refresh-token **rotation**: a refresh token can be used only once.
- All security events are written to `dbo.SecurityLogs` (37 event types: 10 auth, 24 CRUD, 3 admin).
- Production requires a unique ≥32-byte `JWT__SECRET_KEY` (48 random bytes
  recommended) and an explicit CORS allow-list; both are fail-fast.
- Development secrets (`appsettings.Development.json`, weak `sa` password) are
  **local only** — never commit them, never reuse them in production.
- The local `sa` password should be rotated, or local development switched to
  Windows authentication (`Trusted_Connection=True`).

---

## Deployment

Production deployment steps for **Azure App Service + Azure Static Web Apps**
(recommended) and for **IIS on Windows Server**, including a smoke-test
checklist, are in **[DEPLOYMENT.md](DEPLOYMENT.md)**.

Quick reference:

```powershell
# Publish the API
dotnet publish BackendClinicProject.csproj -c Release -o publish

# On the server, set at least:
#   ASPNETCORE_ENVIRONMENT=Production
#   ConnectionStrings__DefaultConnection=<connection string>
#   JWT__SECRET_KEY=<48-byte random key>
#   Cors__AllowedOrigins__0=https://<frontend-host>
```

Then point `CONFIG.API_BASE` in `ClinicWeb/js/config.js` to the production API
URL and deploy the `ClinicWeb` folder as a static site.

---

## License

**MIT** — see [LICENSE.txt](LICENSE.txt). Update the `[year] [fullname]`
placeholders in that file with your details.

---

## Author

- **Name:** `<Your Name>`
- **Email:** `<your.email@example.com>`
- **GitHub:** [`<username>`](https://github.com/<username>)
- **Project:** Medvero — Clinic Management System

---

## Not Included (Possible Future Work)

These items are intentionally out of scope for the current delivery: public
self sign-up, PWA/offline mode, soft delete, server-side pagination,
an audit-log viewer UI, multi-language support, and automated unit/integration
tests.
