# Spec: Banking Transaction Fraud Monitoring

Status: **Draft, awaiting approval** (no production code until approved)
Source: `docs/intent.md`

## 1. Decisions taken

| Topic | Decision |
|---|---|
| Style | ASP.NET Core 8 MVC, server-rendered Razor views, cookie authentication |
| UI reference | `docs/ui-reference/Isak - Personal Portfolio.html` (see section 9) |
| Upload formats | CSV and Excel (.xlsx) |
| Scope | Whole of `intent.md` in this one spec; build in the slice order in section 11 |

## 2. Open items (must be resolved before the related slice)

1. **NuGet approval for .xlsx.** CSV is parsed in-house. .xlsx needs a package (proposed: ClosedXML). Per project rules this needs explicit approval. Until approved, the Excel criteria (AC-U3) are blocked and CSV ships first.
2. **UI reference is a portfolio page**, not an app shell. It has no tables, forms, modals, charts or pagination. These will be composed from its existing colours, type and spacing and flagged (section 9). `reference.html` and `design-notes.md` do not exist yet; the file must be copied/renamed to `reference.html` and `design-notes.md` written and confirmed by you before any view is built.
3. **Charts.** Dashboard charts need either a chart library (external host or package, both need approval) or pure server-rendered HTML/CSS bars. Proposed default: CSS/SVG bars, no new dependency.
4. **Assumed defaults** (change if wrong): single currency (USD, stored as `long` cents); passwords for dummy users come from configuration/user-secrets, not source; no email sending; no real bank integration.

## 3. Scope

In scope:
- Cookie login/logout with seeded dummy users and three roles
- Transaction intake by manual form and CSV/.xlsx upload
- Rule-based analysis producing flags and a risk level (Low/Medium/High)
- Analyst review: flagged list, detail, investigation notes, status changes
- Admin management of users, roles, fraud rules, transaction categories, system configuration
- Dashboard with statistics and a suspicious-activity report
- Validation, success/error messages, delete confirmation

Out of scope:
- Real fraud/ML models, external data feeds, real bank or payment integrations
- Email/SMS notifications, SSO, MFA, password reset by email
- Multi-currency conversion, multi-tenancy, real-time streaming
- Editing a transaction after it is saved (re-analysis happens only via explicit "Re-run rules")

## 4. Roles and permissions

| Capability | Admin | Fraud Analyst | Auditor |
|---|---|---|---|
| View dashboard and reports | Yes | Yes | Yes |
| View transactions and flags | Yes | Yes | Yes |
| Add transaction / upload file | Yes | Yes | No |
| Add notes, change investigation status | No | Yes | No |
| View notes and status history | Yes | Yes | Yes |
| Manage users, roles, rules, categories, config | Yes | No | No |
| Export report (CSV) | Yes | Yes | Yes |

All endpoints require authorization. Only `Account/Login` (and the access-denied/error pages) are `[AllowAnonymous]`; reason: a user must reach the login form.

## 5. Data model (EF Core, SQLite)

Money is `long` minor units; timestamps are UTC `DateTime`. Configuration classes live in Infrastructure as `IEntityTypeConfiguration<T>`.

- **User**: Id, UserName (unique), DisplayName, PasswordHash, Role (Admin | FraudAnalyst | Auditor), IsActive, CreatedUtc
- **TransactionCategory**: Id, Name (unique), Description, IsActive
- **Transaction**: Id, ExternalRef (optional, unique per source), AccountId, CounterpartyName, CategoryId, AmountMinor, Currency, TransactionUtc, Location (country/city text), Channel (e.g. Online, ATM, Branch), Source (Manual | Upload), UploadBatchId (nullable), CreatedByUserId, CreatedUtc
- **UploadBatch**: Id, FileName (display only, never used as a path), UploadedByUserId, UploadedUtc, RowsTotal, RowsAccepted, RowsRejected
- **FraudRule**: Id, Code (unique), Name, Description, Type (LargeAmount | RepeatedTransaction | SuspiciousPattern | UnusualLocation), Parameters (JSON validated per type), Weight (points), IsEnabled
- **TransactionFlag**: Id, TransactionId, FraudRuleId, Reason (text), Points
- **Investigation**: Id, TransactionId (unique), RiskScore, RiskLevel (Low | Medium | High), Status (New | InReview | Escalated | ConfirmedFraud | FalsePositive | Closed), AssignedToUserId (nullable), UpdatedUtc
- **InvestigationNote**: Id, InvestigationId, AuthorUserId, Text, CreatedUtc
- **StatusChange**: Id, InvestigationId, FromStatus, ToStatus, ChangedByUserId, ChangedUtc
- **SystemSetting**: Key (unique), Value, Description. Initial keys: `Risk.MediumThreshold`, `Risk.HighThreshold`, `Upload.MaxFileSizeMb`, `Upload.MaxRows`, `Dashboard.DefaultRangeDays`

A migration is added, reviewed, and applied locally. Seed data (dummy users, categories, rules, settings) is applied via a seeding service that runs only when `DataSettings:Environment` is `Dev`, using migrations, never `EnsureCreated()`.

## 6. Fraud detection (dummy rules)

Each enabled rule that matches adds a `TransactionFlag` with its weight. `RiskScore` is the sum of points. Level: score below `Risk.MediumThreshold` is Low, at or above `Risk.HighThreshold` is High, otherwise Medium. A transaction with no flags gets no Investigation (it is "clean").

| Rule | Logic | Default parameters |
|---|---|---|
| LargeAmount | Amount at or above threshold | Threshold 10,000.00 |
| RepeatedTransaction | Same account, same amount, same counterparty at least N times within a window | N=3, 10 minutes |
| SuspiciousPattern | Several just-below-threshold amounts (structuring) from one account within a window; or round-amount burst | 3 txns between 90% and 99.99% of the large threshold within 24 h |
| UnusualLocation | Location differs from the account's usual (most frequent) location, or is on a high-risk list | High-risk list: configurable, seeded with dummy values |

Rules run on save (manual) and per row (upload), and on explicit "Re-run rules" by Admin or Analyst. Rule logic lives in Core services with no database dependency (input: transaction plus recent history supplied by an interface). Disabled rules are skipped; changing a rule does not rewrite past flags unless re-run.

## 7. Screens and endpoints

All screens use the shared `_Layout.cshtml` and partials. State-changing posts use antiforgery. Errors return `ProblemDetails` for non-view endpoints; views show inline validation and an alert.

| Screen | Route | Roles | Notes |
|---|---|---|---|
| Login | `/Account/Login` (GET/POST), `/Account/Logout` (POST) | Anonymous | Lockout message generic; no user enumeration |
| Dashboard | `/` | All | Totals, flagged count, risk-level breakdown, status breakdown, trend over time, top rules triggered, top flagged accounts, date-range filter |
| Transactions list | `/Transactions` | All | Search, filter (date, amount, category, risk, flagged only), sort, pagination |
| Transaction detail | `/Transactions/{id}` | All | Fields, flags with reasons, risk, link to investigation |
| New transaction | `/Transactions/Create` | Admin, Analyst | Validated form |
| Upload | `/Transactions/Upload` | Admin, Analyst | File picker, template download, result summary with per-row errors |
| Flagged review queue | `/Investigations` | All | Filter by risk/status/assignee; default sort risk desc |
| Investigation detail | `/Investigations/{id}` | All view; Analyst edits | Notes list, add note, change status, assign to self |
| Reports | `/Reports/Suspicious` | All | Filterable suspicious-activity report, CSV export |
| Admin: Users | `/Admin/Users` (+ Create/Edit/Delete) | Admin | Role, active flag, password set |
| Admin: Rules | `/Admin/Rules` (+ Create/Edit/Delete/Toggle) | Admin | Parameters validated per rule type |
| Admin: Categories | `/Admin/Categories` (+ CRUD) | Admin | |
| Admin: Settings | `/Admin/Settings` | Admin | Edit thresholds and limits |
| Access denied / Error / 404 | standard | Anonymous | Friendly pages, no stack traces |

## 8. Upload rules

- Accepted extensions: `.csv`, `.xlsx` (checked by extension and content signature; .xlsx is a zip signature). Max size and row count from `Upload.MaxFileSizeMb` / `Upload.MaxRows`.
- The file is read from the request stream and processed in memory. It is **not** saved under its client-supplied name, so no user-supplied path touches the filesystem. If a temp file is ever needed, its name is a server-generated GUID checked with `PathSecurity.IsSafeToken`. The original name is stored only as display text (HTML-encoded on output).
- Required columns: `AccountId, TransactionDate, Amount, Currency, Category, Location, Channel`; optional: `ExternalRef, Counterparty`. Unknown categories are rejected for that row.
- Row-level validation: bad rows are rejected with row number and reason; good rows are saved. The import is all-or-nothing only for structural errors (missing header, wrong file type, over limits).
- CSV cells beginning with `=`, `+`, `-`, `@` are stored as text and neutralised on CSV export (formula injection).
- Tests cover `..`, absolute, UNC and encoded-separator file names for the upload endpoint.

## 9. UI reference mapping

Reference: `docs/ui-reference/Isak - Personal Portfolio.html` and its `_files` folder.

Prerequisite (needs your confirmation before building): copy the page to `docs/ui-reference/reference.html`, then write `design-notes.md` (shell, palette, typography, spacing, component markup). Reference scripts are design data only; they are not copied. Any script used by the app gets a nonce and is self-hosted.

| Need | Source in reference | Status |
|---|---|---|
| Header/nav/footer shell | Site header and footer | Map to `_Layout.cshtml` |
| Palette, fonts, spacing | Reference CSS variables | Reuse exactly |
| Buttons, cards, section headings | Present | Reuse |
| Data tables, forms, validation messages, alerts, modals (delete confirm), tabs, pagination, badges for risk level, empty/error states, charts | **Not in reference** | Compose from existing colours/type/spacing; flagged for your review |

Responsive: all screens must work at mobile, tablet and desktop widths; tables scroll or collapse at narrow widths. Risk level is never conveyed by colour alone (text label included).

## 10. Dummy users (seeded in Dev only)

| UserName | Role |
|---|---|
| admin | Admin |
| analyst | Fraud Analyst |
| auditor | Auditor |

Passwords are read from user-secrets/configuration and hashed with ASP.NET Core `PasswordHasher`. They are not committed and not shown in docs. Seed also includes sample categories (e.g. Groceries, Travel, Transfers, Cash Withdrawal, Online Shopping), the four rules with defaults above, system settings, and a small set of sample transactions that trigger each rule.

## 11. Acceptance criteria

Each criterion needs a passing test (unit for Core, integration for HTTP).

**Auth and roles**
- AC-A1: Unauthenticated requests to any non-anonymous route redirect to login (views) or return 401 (non-view).
- AC-A2: Valid login signs in; invalid login shows a generic error and does not reveal whether the user exists; inactive users cannot sign in.
- AC-A3: Role rules in section 4 are enforced server-side (a forbidden role gets 403/access denied, not just hidden buttons).
- AC-A4: Auth, session and antiforgery cookies are Secure; antiforgery is validated on all form posts.

**Transactions**
- AC-T1: Manual form validates required fields, positive amount, valid date (not in the future), valid category, max lengths; errors shown inline.
- AC-T2: A valid transaction is saved, analysed, and the user sees a success message including its risk result.
- AC-T3: List supports filter, sort and pagination and uses `AsNoTracking` with DTO projection.

**Upload**
- AC-U1: A valid CSV imports all rows and shows a summary (total, accepted, rejected).
- AC-U2: Invalid rows are rejected with row number and reason; valid rows still import; structural errors reject the whole file with a clear message.
- AC-U3: A valid .xlsx imports identically to CSV (blocked until package approval).
- AC-U4: Wrong type, oversize, over-row-limit and path-traversal file names are rejected with 400 and nothing is saved.

**Fraud rules and risk**
- AC-F1: Each rule type flags a matching transaction and does not flag a non-matching one (boundary values tested).
- AC-F2: Score sums flag weights and maps to Low/Medium/High per the configured thresholds; clean transactions get no investigation.
- AC-F3: Disabled rules do not fire; changed parameters take effect on the next analysis.
- AC-F4: "Re-run rules" regenerates flags and risk for a transaction without duplicating flags.

**Investigation**
- AC-I1: Flagged transactions appear in the review queue with risk level and status New.
- AC-I2: An Analyst can add a note (validated, max length, author and time recorded); Auditor and Admin cannot.
- AC-I3: An Analyst can change status; each change records from/to, user and time; invalid transitions are rejected.
- AC-I4: Notes and status history are read-only to Auditor and Admin.

**Admin**
- AC-M1: Admin can create, edit, deactivate and delete users; usernames are unique; the last active Admin cannot be deleted or demoted.
- AC-M2: Admin can create, edit, enable/disable and delete rules; parameters are validated per rule type.
- AC-M3: Admin can manage categories; a category in use cannot be deleted (deactivate instead) with an explanatory message.
- AC-M4: Admin can edit system settings with validation (thresholds numeric, Medium below High).
- AC-M5: Every delete requires a confirmation step and a successful post; cancelling deletes nothing.

**Dashboard and reports**
- AC-D1: Dashboard shows total transactions, flagged count and percentage, counts by risk level and by status, a trend, and top rules/accounts, for the selected date range.
- AC-D2: Figures match the underlying data (tested against a known data set).
- AC-D3: Suspicious report filters by date, risk and status; CSV export applies the same filters and neutralises formula-leading cells.

**Cross-cutting and security**
- AC-X1: Every `<script>` carries a nonce from `CurrentContext.GetNonce()`; no inline handlers.
- AC-X2: Mandatory response headers (section 12) are present, asserted from raw header values on a view, a static file and a 404.
- AC-X3: Success and error messages appear via a shared alert partial; unexpected errors show a generic page and are logged without personal data.
- AC-X4: All screens render and are usable at mobile, tablet and desktop widths.

## 12. Security and architecture notes

- Layout per global conventions: `Web -> Infrastructure -> Core`; rules engine and risk scoring in Core; EF, repositories, seeding in Infrastructure; thin controllers; DTOs/view models only.
- `ContentSecurityPolicyMiddleware`, `NonceHelper` and `PathSecurity` are copied from `~/.claude/reference/security/` into Infrastructure if absent; middleware is registered before static files, routing and MVC. CSP and `AllowedOrigins:Origins` come from configuration; bypass only when `DataSettings:Environment` is `Dev`.
- Headers on every response: `X-Content-Type-Options`, `X-XSS-Protection`, `Cache-Control`, `Pragma`, `Referrer-Policy`, `Strict-Transport-Security` as per policy; `Server` and `X-Powered-By` removed. Cache and Pragma are re-applied at response start because session/antiforgery overwrite them.
- HTTPS-only; the launch profile is `https`.
- Output encoded everywhere; no `Html.Raw` on user data (notes, file names, locations).
- Logging uses structured templates and never logs account numbers in full, notes, or secrets (account IDs masked).

## 13. ADRs to write with the approved spec

1. Cookie authentication with role claims and seeded Dev users
2. Rule engine design (rule types, parameters as validated JSON, scoring and thresholds)
3. Upload parsing in memory, no server-side file storage
4. Dashboard charts without a new dependency (if you agree)

## 14. Suggested build order (vertical slices, test first)

1. Solution scaffold, security middleware and headers, shared layout (after UI reference confirmed)
2. Auth, roles, seeded users
3. Categories and settings (Admin)
4. Transaction manual entry and list
5. Rule engine and risk scoring (Core, unit tested), rule management (Admin)
6. CSV upload, then .xlsx (after approval)
7. Investigation queue, notes, status changes
8. User management
9. Dashboard and suspicious report with export
10. Review pass against this spec and the Security section
