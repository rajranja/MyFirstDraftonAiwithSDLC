# Banking Transaction Fraud Monitoring

A web application for entering and uploading banking transactions, scoring them with configurable fraud rules, investigating flagged ones, and reporting on suspicious activity.

Built with ASP.NET Core MVC on .NET 8, EF Core and SQLite. What it is for and why is in [`docs/intent.md`](docs/intent.md); what it does, screen by screen, with acceptance criteria, is in [`docs/specs/feature.md`](docs/specs/feature.md).

## Features

- **Sign-in and roles:** cookie sign-in with lockout after repeated failures. Roles are Admin, Fraud Analyst and Auditor, enforced on the server.
- **Transactions:** manual entry with validation, a filterable and sortable list, and CSV upload with row-level error reporting. Every saved transaction is analysed by the rules.
- **Fraud rules:** large amount, repeated transaction, suspicious pattern and unusual location. Each rule has a weight and JSON parameters. The total score maps to Low, Medium or High risk using thresholds from the settings.
- **Investigations:** a review queue with notes, a status workflow with history, and assignment.
- **Dashboard and report:** totals, flagged share, risk and status breakdowns, a trend, top rules and accounts for a date range, plus a filterable suspicious-activity report with CSV export.
- **Admin:** users, fraud rules, categories and system settings.

Uploads accept CSV and Excel (`.xlsx`; first visible sheet, see ADR 0007).

## Roles

| | Admin | Fraud Analyst | Auditor |
|---|---|---|---|
| View dashboard, transactions, investigations, reports | Yes | Yes | Yes |
| Export report (CSV) | Yes | Yes | Yes |
| Add transactions, upload files, re-run rules | Yes | Yes | No |
| Investigate (notes, status, assign) | No | Yes | No |
| Manage users, rules, categories, settings | Yes | No | No |

The exact matrix is in `src/SampleApp.Core/Security/RolePermissions.cs`.

## Solution layout

```
src/
  SampleApp.Web             controllers, views, Program.cs, security wiring
  SampleApp.Core            entities, rule engine, validators, service interfaces (no EF, no ASP.NET)
  SampleApp.Infrastructure  DbContext, migrations, services, seeding, security middleware
tests/
  SampleApp.UnitTests       Core only, no database or web host
  SampleApp.IntegrationTests  WebApplicationFactory with in-memory SQLite
docs/
  intent.md, specs/, adr/, ui-reference/
```

Dependencies point inward: Web, then Infrastructure, then Core. The `WebApplication1` and `WebApplication2` folders are not part of `SampleApp.sln` and can be ignored.

## Prerequisites

- .NET 8 SDK
- The ASP.NET Core 8 runtime to run the app and tests. If only a newer runtime is installed, run commands with `DOTNET_ROLL_FORWARD=Major` (PowerShell: `$env:DOTNET_ROLL_FORWARD = "Major"`). The target framework is `net8.0`.
- A trusted local HTTPS development certificate: `dotnet dev-certs https --trust`

## Quick start (development)

Run everything from the repository root.

1. Restore packages and tools (the `dotnet-ef` tool is pinned in `dotnet-tools.json`):

   ```
   dotnet restore
   dotnet tool restore
   ```

2. Set the password for the dummy users. Dummy users and sample transactions are only created when `Seed:DefaultPassword` is set to at least 8 characters. Choose your own value and do not commit it. The simplest way is an environment variable:

   ```
   # bash
   export Seed__DefaultPassword='<your password>'
   # PowerShell
   $env:Seed__DefaultPassword = '<your password>'
   ```

   Alternatively use user-secrets. The project has no secrets id yet, so run `dotnet user-secrets init --project src/SampleApp.Web` once (this adds a `UserSecretsId` to the project file), then `dotnet user-secrets set "Seed:DefaultPassword" "<your password>" --project src/SampleApp.Web`.

3. Run the app. The `https` launch profile uses the Development environment, which creates and migrates the SQLite database and seeds it on startup:

   ```
   dotnet run --project src/SampleApp.Web --launch-profile https
   ```

4. Open <https://localhost:7076> and sign in as `admin`, `analyst` or `auditor` with the password you set.

The app runs over HTTPS only. There is no HTTP launch profile.

## Configuration

Settings live in `src/SampleApp.Web/appsettings.json`. Override them per environment with environment variables (use `__` for `:`) or user-secrets. Never commit secrets.

| Key | Purpose |
|---|---|
| `ConnectionStrings:Default` | SQLite database, default `Data Source=App_Data/app.db`. The `.db` files are git-ignored. |
| `DataSettings:Environment` | `Dev` or `Prod`. Only `Dev` runs migrations and seeding on startup, and only `Dev` skips the CSP and origin checks. `appsettings.Development.json` sets `Dev`. |
| `AllowedOrigins:Origins` | Comma-separated exact origins (scheme, host and port) allowed to POST and use CORS. **Empty by default.** |
| `ContentSecurityPolicy:*` | One key per CSP directive. `{0}` is the per-session script nonce. |
| `LoginPolicy:MaxFailedAttempts`, `LoginPolicy:LockoutMinutes` | Lockout after repeated failed sign-ins (5 and 15 by default). |
| `Seed:DefaultPassword` | Password for the dummy users in Dev. No default. |

Business settings (risk thresholds, upload limits, default dashboard range) are edited in the app under Admin, Settings.

## Running outside development

1. Set `DataSettings:Environment` to `Prod` (the default in `appsettings.json`).
2. **Set `AllowedOrigins:Origins`** to the site's real origin, for example `https://fraud.example.com`. While it is empty, browsers' form posts are rejected with 403. Never use `*`.
3. **Apply migrations yourself** before the first start. Production does not migrate or seed on startup:

   ```
   dotnet ef database update --project src/SampleApp.Infrastructure --startup-project src/SampleApp.Web
   ```

4. Create the first Admin user. The seeded dummy users exist only in Dev.
5. Serve over HTTPS. Auth, session and antiforgery cookies are Secure-only.

## Commands

| Task | Command |
|---|---|
| Build | `dotnet build SampleApp.sln --no-restore -warnaserror` |
| Test | `dotnet test SampleApp.sln --no-build` |
| One test | `dotnet test SampleApp.sln --filter "FullyQualifiedName~<TestName>"` |
| Format check | `dotnet format SampleApp.sln --verify-no-changes` |
| New migration | `dotnet ef migrations add <Name> --project src/SampleApp.Infrastructure --startup-project src/SampleApp.Web` |
| Apply migrations | `dotnet ef database update --project src/SampleApp.Infrastructure --startup-project src/SampleApp.Web` |
| Vulnerability check | `dotnet list SampleApp.sln package --vulnerable --include-transitive` |

Use `SampleApp.sln` explicitly: the folder contains more than one solution file.

## Security notes

The organisation security policy is applied throughout:

- Every `<script>` carries the per-session nonce, with no inline handlers, inline styles or `Html.Raw` on user data.
- A Content Security Policy from configuration, plus `X-Content-Type-Options`, `X-XSS-Protection`, `Cache-Control`, `Pragma`, `Referrer-Policy` and `Strict-Transport-Security` on every response. `Server` and `X-Powered-By` are removed.
- POSTs from origins that are not allowed are rejected, antiforgery is validated on every form post, and every route requires sign-in unless marked anonymous.
- File names from requests go through `PathSecurity`, and uploads are processed in memory, never saved under a client-supplied name.
- Account ids are masked in logs, and notes and passwords are never logged.

## Documentation

- [`docs/intent.md`](docs/intent.md): purpose and scope
- [`docs/specs/feature.md`](docs/specs/feature.md): the approved spec and acceptance criteria
- [`docs/adr/`](docs/adr): decisions on authentication, the rule engine, CSV upload, the investigation workflow, the admin screens, and the dashboard and report
- [`docs/ui-reference/design-notes.md`](docs/ui-reference/design-notes.md): the shared look and feel

## Known limitations

- `.xlsx` upload reads cached cell values only (no formulas evaluated), accepts `.xlsx` but not `.xls` or `.xlsm`, and rounds numbers to the 15 digits Excel keeps. Format long numeric ids as text.
- Two admins acting at the same moment could both pass the "last active Admin" check.
- Password rules are length only (8 to 128 characters), with no confirmation field.
- Exports are capped at 50,000 rows.
- The two test projects reference packages with known High advisories (`System.Net.Http` and `System.Text.RegularExpressions` 4.3.0, through `Microsoft.NET.Test.Sdk`). Nothing shipped is affected. Fixing it needs a package upgrade.
