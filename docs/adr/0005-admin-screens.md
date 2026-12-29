# ADR 0005: Admin screens (categories, settings, rules, users)

Status: Accepted (the limits and protections below are my proposals; the spec only lists the screens)

## Decision
- All admin screens sit under `/Admin/...` and require the `ManageSystem` permission (Admin role). Every state change is a POST with an antiforgery token. Deletes are POST-only and go through the shared confirmation modal.
- Services live in Core (interfaces, models, pure validators) and Infrastructure (EF). Controllers validate form input for friendly messages; services validate again, so the rules hold for any caller. Results are an `AdminResult` value, which the controller turns into a plain-language message.
- **Categories:** name unique ignoring case. A category used by transactions can be deactivated but not deleted.
- **Settings:** five known keys only, whole numbers within fixed ranges (thresholds 1 to 1,000; upload size 1 to 50 MB; rows 1 to 50,000; dashboard range 1 to 365 days). Medium must be below High. Save is all or nothing. The 50 MB cap keeps the upload size setting under the 64 MB request ceiling in the upload controller, so the setting cannot be raised past what the server accepts.
- **Rules:** code is fixed after creation (capital letters, digits, underscores, 2 to 50, unique ignoring case) and so is the type. Weight 1 to 100. Parameters are JSON checked strictly per type (`RuleParametersValidator`): exact camelCase names, no unknown or missing names, whole numbers in fixed ranges, locations capped at 200 entries of 100 characters, 4,000 characters in total. Valid JSON is stored in a compact normal form. A rule that has recorded flags cannot be deleted; it is disabled instead. Changes apply to new and re-run transactions; recorded flags are not rewritten.
- **Users:** user name fixed after creation (3 to 50 letters, digits, dots, underscores, hyphens; unique ignoring case). Password 8 to 128 characters, hashed with `IPasswordHasher<User>`, never logged and never sent back to the browser. On edit a blank password keeps the current one; setting one also clears the sign-in lockout.
- **Protections:**
  - An admin cannot deactivate or delete their own account (`OwnAccount`).
  - The last active Admin cannot be demoted, deactivated or deleted (`LastActiveAdmin`), so the system cannot lock itself out.
  - A user with recorded activity (transactions, upload batches, notes, status changes) cannot be deleted (`InUse`); deactivate instead. Deactivation takes effect on the next request because the session is re-checked on every request.

## Consequences
- No schema change and no new package.
- The last-admin check and the save are two steps, so two admins acting at the same moment could both pass the check. Accepted for a small admin group; a database constraint would be needed to close it fully.
- No password confirmation field and no password complexity rules beyond length (the spec sets none). Worth revisiting with the organisation's password policy.
- Role changes are not audited beyond the application log (no audit table in the spec).
