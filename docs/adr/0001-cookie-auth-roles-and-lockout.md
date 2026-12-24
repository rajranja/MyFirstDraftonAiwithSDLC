# ADR 0001: Cookie authentication, role permissions and lockout

Status: Accepted

## Context
The spec (AC-A1..A4) needs sign-in, three roles (Admin, FraudAnalyst, Auditor) and a fixed permission matrix. Every endpoint must require authorization unless explicitly anonymous.

## Decision
- ASP.NET Core cookie authentication (`.SampleApp.Auth`: Secure, HttpOnly, SameSite=Lax, session cookie). Passwords hashed with `IPasswordHasher<User>`.
- Authorize by default through a fallback policy. Only `Account/Login`, `Account/AccessDenied`, `Home/Error` and `Home/Status` are `[AllowAnonymous]`. Anonymous requests for unknown URLs therefore go to sign-in rather than a 404.
- Permissions are an enum in Core (`Permission`) mapped to roles by `RolePermissions.Can`, a pure function that mirrors the spec matrix and is unit tested. One named policy per permission; a handler evaluates it against the role claim.
- `CookieSessionValidator` re-reads the user on every request, so deactivation, role changes and deletion take effect immediately.
- Failed sign-ins always show one generic message. One password verification always runs (a decoy hash for unknown or inactive users) to equalise timing.
- Lockout after 5 failures for 15 minutes (`LoginPolicy` configuration), stored on `User` (`FailedLoginCount`, `LockoutEndUtc`, migration `AddUserLockout`).
- Global `AutoValidateAntiforgeryToken` filter; sign-out is POST only. Sign-in and sign-out clear the session so the CSP nonce rotates.
- XHR and JSON requests receive 401/403 instead of redirects.

## Consequences
- One request-time database read per authenticated request (acceptable for SQLite at this scale).
- Dev seed users are created only when `Seed:DefaultPassword` is configured.
