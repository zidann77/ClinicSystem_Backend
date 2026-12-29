# Deployment Guide — Medvero Clinic Management System

This guide covers two ways to put Medvero into production:

- **Option A — Azure App Service (API) + Azure Static Web Apps (frontend)** — recommended, fully managed HTTPS and scaling.
- **Option B — IIS on Windows Server** — for on-premises or a single Windows VM.

Both paths end with the same **[Smoke Test Checklist](#smoke-test-checklist)**.

> **Before you deploy**, read [SECURITY_NOTES.md](SECURITY_NOTES.md) and make sure
> no real secrets are in the repository. Always deploy with
> `ASPNETCORE_ENVIRONMENT=Production`: the API then disables Swagger, enables
> HSTS, hides exception details, enforces the CORS allow-list and **refuses to
> start** if the connection string, JWT key or CORS origin list is missing.

---

## Prerequisites (both options)

1. A release build of the API:

   ```powershell
   cd BackendClinicProject
   dotnet publish BackendClinicProject.csproj -c Release -o publish
   ```

   `dotnet publish` copies every `appsettings*.json` that exists on disk. If
   your local `appsettings.Development.json` is present, **delete it from the
   publish folder before shipping the output** so local credentials never leave
   your machine:

   ```powershell
   Remove-Item .\publish\appsettings.Development.json -ErrorAction SilentlyContinue
   ```

2. All database objects created against the target database named **`DBClinic`**:
   - `DataBase/Clinic_DataBase.sql` (tables + CRUD stored procedures)
   - `DataBase/SecurityLogs.sql` (audit table + stored procedures)
   - The `RefreshTokens` table and its stored procedures
     (`Insert_RefreshToken`, `Get_RefreshTokenByToken`, `Revoke_RefreshToken`,
     `RevokeAll_RefreshTokensForUser`, `DeleteExpired_RefreshTokens`). There is
     **no checked-in SQL script for these yet** — generate it from your working
     local `DBClinic` database (SSMS → right-click → *Script … as → CREATE*) and
     run it on the production database before the first login.
   - At least one Admin user (see step 4 of [Getting Started](README.md#1-database) in the README).

3. A production JWT key. Generate it once and store it in a password manager
   or key vault (never in Git):

   ```powershell
   [Convert]::ToBase64String((1..48 | ForEach-Object { Get-Random -Maximum 256 }))
   ```

4. The production frontend URL, for example `https://clinic.example.com` or
   `https://<random-name>.azurestaticapps.net` (scheme + host, **no trailing
   slash**).

---

## Option A — Azure App Service + Azure Static Web Apps (recommended)

### A1. Azure SQL Database

1. In the Azure portal create an **Azure SQL** server and a database named
   **`DBClinic`** (Basic tier is enough for evaluation/small clinics; choose a
   higher tier if you need more storage or performance).
2. In the SQL server's **Networking** page enable **Allow Azure services and
   resources to access this server** (or add your App Service outbound IPs).
   Keep the firewall otherwise closed.
3. Run the SQL scripts against the new database with SSMS / Azure Data Studio or
   `sqlcmd`:

   ```powershell
   sqlcmd -S <sql-server>.database.windows.net -d DBClinic -U <sql-admin> -P "<sql-password>" `
          -i BackendClinicProject\DataBase\Clinic_DataBase.sql
   sqlcmd -S <sql-server>.database.windows.net -d DBClinic -U <sql-admin> -P "<sql-password>" `
          -i BackendClinicProject\DataBase\SecurityLogs.sql
   # ... then run the RefreshTokens script generated from your working database.
   ```

4. Copy the **ADO.NET connection string** from the portal (Overview → *Show
   database connection strings*). It looks like:

   ```
   Server=tcp:<sql-server>.database.windows.net,1433;Initial Catalog=DBClinic;Persist Security Info=False;User ID=<sql-admin>;Password=<sql-password>;MultipleActiveResultSets=False;Encrypt=True;TrustServerCertificate=False;Connection Timeout=30;
   ```

   Prefer a dedicated database login with access only to `DBClinic` rather than
   the server admin.

### A2. Generate the production JWT secret

Run the PowerShell snippet from the prerequisites and keep the result for step
A4. Use a different key for every environment.

### A3. Create the App Service and deploy the API

1. Create an **App Service** with the **.NET 8** runtime stack. A **Windows**
   plan is recommended because `clsLogger` writes to the Windows Event Log
   (on Linux the logger falls back to console output because its errors are
   caught). The **B1** tier or higher is sufficient; keep the instance count at
   **1** (the forgot-password reset codes are stored in memory per instance).
2. Deploy the `publish` folder — any of these works:
   - **Visual Studio:** right-click the project → *Publish* → *Azure App Service (Windows)*.
   - **GitHub Actions:** add the standard "Deploy .NET web app to Azure App Service" workflow.
   - **Zip deploy from the CLI** (after creating the zip):

     ```powershell
     Compress-Archive -Path .\publish\* -DestinationPath .\medvero-api.zip -Force
     az webapp deploy --resource-group <rg-medvero> --name <api-app-name> `
                      --src-path .\medvero-api.zip --type zip
     ```

3. In the App Service → **TLS/SSL settings** (or *Configuration → General
   settings*), turn **HTTPS Only** on.

### A4. App Service environment variables

Set these in **App Service → Configuration → Application settings** (or with
the CLI below). They override `appsettings.Production.json` at runtime.

```powershell
az webapp config appsettings set --resource-group <rg-medvero> --name <api-app-name> --settings `
  "ASPNETCORE_ENVIRONMENT=Production" `
  "ConnectionStrings__DefaultConnection=<azure-sql-connection-string>" `
  "JWT__SECRET_KEY=<generated-48-byte-key>" `
  "JWT__ISSUER=ClinicApi" `
  "JWT__AUDIENCE=ClinicApiUsers" `
  "JWT__EXPIRY_MINUTES=30" `
  "Cors__AllowedOrigins__0=https://<your-frontend-host>" `
  "ASPNETCORE_FORWARDEDHEADERS_ENABLED=true"
```

> The connection string can also be added under **Configuration → Connection
> strings** with the name `DefaultConnection` and type `SQLAzure` — Azure maps
> it to `ConnectionStrings:DefaultConnection`. Use one method, not both.

Optional: add `Smtp__Host`, `Smtp__Port`, `Smtp__UserName`, `Smtp__Password`,
`Smtp__FromEmail`, `Smtp__FromName` (and `Security:EncryptionKey`, see
SECURITY_NOTES.md) if you want the server to send email.

Save and **restart** the App Service. The API base URL is now
`https://<api-app-name>.azurewebsites.net/api`.

### A5. Point the frontend at the production API

Edit `ClinicWeb/js/config.js`:

```js
API_BASE: "https://<api-app-name>.azurewebsites.net/api",
```

### A6. Deploy the frontend to Azure Static Web Apps

1. Create an **Azure Static Web App** (Free tier is sufficient) and connect it
   to the repository/folder that contains `ClinicWeb/` — **GitHub Actions**
   (portal-generated workflow) is the simplest route. Use these settings:
   - **App location:** `ClinicWeb`
   - **API location:** *(leave empty)*
   - **Output location:** *(leave empty — there is no build step)*
2. Manual alternative with the [SWA CLI](https://azure.github.io/static-web-apps-cli/):

   ```powershell
   swa deploy .\ClinicWeb --deployment-token <deployment-token> --env production
   ```

3. Copy the Static Web App URL (for example
   `https://<random-name>.azurestaticapps.net`). Add it (and any custom domain
   you attach later) to the API's CORS list, then restart the App Service:

   ```powershell
   az webapp config appsettings set --resource-group <rg-medvero> --name <api-app-name> --settings `
     "Cors__AllowedOrigins__0=https://<your-static-web-app-host>" `
     "Cors__AllowedOrigins__1=https://<custom-domain-if-any>"
   ```

4. Open `https://<your-static-web-app-host>/login.html` and run the
   [Smoke Test Checklist](#smoke-test-checklist).

---

## Option B — IIS on Windows Server

### B1. Install the .NET 8 Hosting Bundle

1. Download and install the **.NET 8 Hosting Bundle** (ASP.NET Core Runtime 8 +
   ASP.NET Core Module for IIS) on the server.
2. Restart IIS:

   ```powershell
   iisreset
   ```

### B2. Publish the API to the server

```powershell
dotnet publish BackendClinicProject.csproj -c Release -o C:\inetpub\medvero-api
Remove-Item C:\inetpub\medvero-api\appsettings.Development.json -ErrorAction SilentlyContinue
```

(Earlier versions of the appsettings files are not needed in the publish folder;
keep `appsettings.json` and `appsettings.Production.json`.)

### B3. Create the IIS site and application pool

1. In **IIS Manager → Application Pools** create a pool named
   `<medvero-api-pool>` with **.NET CLR version: No Managed Code** and
   **Managed pipeline mode: Integrated**.
2. In **Sites** create a new site (or add an application):
   - **Physical path:** `C:\inetpub\medvero-api`
   - **Application pool:** `<medvero-api-pool>`
   - **Binding:** HTTPS on port 443 with your certificate (add an HTTP binding on
     port 80 if you want the app to redirect it to HTTPS).
3. Make sure the application pool identity (`IIS AppPool\<medvero-api-pool>`) has
   **read** access to `C:\inetpub\medvero-api`.
4. Optional but recommended: create the Windows Event Log source once as an
   administrator so the app pool does not need to create it itself:

   ```powershell
   New-EventLog -LogName Application -Source "ClinicSystemAPI"
   ```

### B4. Set the environment variables on the site

Edit the `web.config` that `dotnet publish` generated in
`C:\inetpub\medvero-api` and add an `<environmentVariables>` block inside
`<aspNetCore>` (or use IIS Manager → *Configuration Editor* →
`system.webServer/aspNetCore/environmentVariables`):

```xml
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <location path="." inheritInChildApplications="false">
    <system.webServer>
      <handlers>
        <add name="aspNetCore" path="*" verb="*" modules="AspNetCoreModuleV2" resourceType="Unspecified" />
      </handlers>
      <aspNetCore processPath="dotnet" arguments=".\BackendClinicProject.dll"
                  stdoutLogEnabled="false" stdoutLogFile=".\logs\stdout" hostingModel="inprocess">
        <environmentVariables>
          <environmentVariable name="ASPNETCORE_ENVIRONMENT" value="Production" />
          <environmentVariable name="ConnectionStrings__DefaultConnection" value="Server=.;Database=DBClinic;User Id=<app-login>;Password=<strong-password>;TrustServerCertificate=True;" />
          <environmentVariable name="JWT__SECRET_KEY" value="<generated-48-byte-key>" />
          <environmentVariable name="JWT__ISSUER" value="ClinicApi" />
          <environmentVariable name="JWT__AUDIENCE" value="ClinicApiUsers" />
          <environmentVariable name="JWT__EXPIRY_MINUTES" value="30" />
          <environmentVariable name="Cors__AllowedOrigins__0" value="https://<frontend-origin>" />
          <!-- Only needed behind ARR / a reverse proxy / load balancer: -->
          <environmentVariable name="ASPNETCORE_FORWARDEDHEADERS_ENABLED" value="true" />
        </environmentVariables>
      </aspNetCore>
    </system.webServer>
  </location>
</configuration>
```

> The server's `web.config` now contains secrets. Keep it out of source control
> (the repo does not ship one) and restrict NTFS permissions on the publish
> folder. If you prefer, set the same values as **system environment variables**
> on the server instead and remove the block from `web.config`.

### B5. Recycle the application pool

```powershell
Restart-WebAppPool -Name "<medvero-api-pool>"
```

### B6. Serve the frontend

Copy the `ClinicWeb` folder to the web server (for example
`C:\inetpub\medvero-web`) and serve it as a static site (a second IIS site or a
sub-application). Set `CONFIG.API_BASE` in `js/config.js` to your API's public
HTTPS URL (for example `https://api.<your-clinic-domain>/api`), and make sure
that frontend origin is the one in `Cors__AllowedOrigins__0`.

---

## Smoke Test Checklist

Run these after every deployment. Replace `<api>` with the production API base
URL (`https://<api-app-name>.azurewebsites.net` or your IIS HTTPS host) and
`<frontend-origin>` with the deployed frontend URL.

### API hardening

- [ ] `GET <api>/swagger/index.html` and `GET <api>/swagger/v1/swagger.json` return **404** (Swagger is Development-only).
- [ ] The API starts with `ASPNETCORE_ENVIRONMENT=Production` **only** when `ConnectionStrings__DefaultConnection`, `JWT__SECRET_KEY` and `Cors__AllowedOrigins__0` are all set. Remove each one in turn on a staging slot and confirm the app refuses to start with a clear message, then restore it.
- [ ] Calling the HTTP URL (if an HTTP binding exists) redirects to HTTPS (**307/308**), and HTTPS responses include the `Strict-Transport-Security` header (test with a non-localhost host name).
- [ ] Triggering a server error returns only `{ "message": "An error occurred." }` — no stack trace or exception details. Check that the full error is written to the Windows Event Log / App Service log stream instead.

### Auth, rate limits and audit logs

- [ ] `POST <api>/api/Auth/login` with a valid user returns `200` with `{ token, refreshToken, expiresIn }`; a protected endpoint (for example `GET <api>/api/Patient/AllPatientsView`) returns `401` without a token and `200` with `Authorization: Bearer <token>`.
- [ ] **Login rate limit:** 5 wrong-password requests within one minute return `401`; the 6th request returns **429** with `Retry-After: 60` and `{ "message": "Too many attempts, wait 1 minute before trying again." }`.
- [ ] **Refresh rate limit:** 10 bad `POST /api/Auth/refresh` requests → the 11th returns `429`.
- [ ] **Forgot-password rate limit:** 3 requests → the 4th returns `429`.
- [ ] **Reset-password rate limit:** 5 requests → the 6th returns `429`. (Wait one minute between rate-limit checks, or use another client IP.)
- [ ] Refresh rotation: a successful `/api/Auth/refresh` returns a new token pair, and reusing the previous refresh token returns `401`.
- [ ] `SecurityLogs` receives rows for login success/failure, refresh success/failure, password change/reset, deactivated-account attempts and rate-limit rejections. Check in SSMS:

  ```sql
  SELECT TOP (20) ID, EventType, Username, IPAddress, [Timestamp], Details
  FROM dbo.SecurityLogs
  ORDER BY ID DESC;
  ```

  The recorded `IPAddress` should be the real client IP (not the proxy), which confirms forwarded headers are configured correctly.

### CORS

- [ ] A request to `<api>/api/Auth/login` with header `Origin: <frontend-origin>` returns `Access-Control-Allow-Origin: <frontend-origin>`.
- [ ] A request with `Origin: https://not-allowed.example` returns **no** `Access-Control-Allow-Origin` header (the browser blocks it).

### Frontend and all 9 pages

- [ ] Open `https://<frontend-origin>/login.html` in a private window, sign in, and confirm the redirect to `index.html#dashboard`.
- [ ] Dashboard loads real data (patients, doctors, appointments, invoices, charts, recent lists) with no console errors.
- [ ] Each CRUD page loads, searches/filters, and can create, edit and delete a test record: **People, Patients, Doctors, Appointments, Medical Records, Invoices, Users, Roles**.
- [ ] A non-admin user cannot open `#users` or `#roles` (an "Access denied" toast appears and the user is sent back to the dashboard).
- [ ] "Remember me" pre-fills only the username; the password field is empty after reload.
- [ ] **Export CSV** on People, Patients and Invoices downloads a file that opens correctly in Excel and contains all filtered rows.
- [ ] **Invoices → view → Print / Save as PDF** opens the A4 invoice with the Medvero header and `Prepared by: <username>`.
- [ ] Logout returns to `login.html`; opening `index.html` while logged out redirects to login.
- [ ] Dark-mode toggle works and survives a page reload.

---

## Troubleshooting

| Symptom | Likely cause | Fix |
|---|---|---|
| API exits immediately at startup with `ConnectionStrings:DefaultConnection is not configured` | No connection string in the current environment | Set `ConnectionStrings__DefaultConnection` (Production) or create `appsettings.Development.json` (Development). |
| API exits with `JWT configuration error` | `JWT__SECRET_KEY` missing or shorter than 32 bytes | Set a unique key of at least 32 bytes (48 recommended). |
| API exits with `CORS configuration error` | Production with no `Cors:AllowedOrigins` | Set `Cors__AllowedOrigins__0` to the exact frontend origin. |
| Browser shows "Can't reach the server" on login | HTTPS certificate not trusted (dev) or wrong `API_BASE` | Run `dotnet dev-certs https --trust` locally; check `CONFIG.API_BASE` in `js/config.js`. |
| Browser blocks calls with a CORS error | Frontend origin not in the allow-list (exact scheme/host/port, no trailing slash) | Add it as `Cors__AllowedOrigins__N` and restart the API. |
| Login returns `500` only on a fresh database | `RefreshTokens` table/procedures missing | Run the `RefreshTokens` script generated from your working database. |
| All users share the same rate limit / audit IP behind a proxy | Forwarded headers disabled | Set `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` and restart. |
| Forgot-password code "disappears" after a restart or on another instance | Reset codes are kept in memory (demo) | Use a single API instance, or plan to move reset codes to a shared store. |

---

## Post-Deployment Housekeeping

- Schedule `dbo.DeleteOld_SecurityLogs` (default: older than 90 days) or call
  it from a scheduled job to keep the audit table small.
- Back up the `DBClinic` database regularly.
- Rotate the production `JWT__SECRET_KEY` and database password periodically;
  when the JWT key changes, users simply sign in again.
- Never reuse the development `sa` password or the development JWT key in
  production.
