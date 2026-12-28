# ADR 0004: Investigation workflow, notes and assignment

Status: Accepted (the transition table is my proposal; the spec only says "invalid transitions are rejected")

## Decision
- Roles: everyone who may view investigations can read the queue, notes and status history. Only the `Investigate` permission (Fraud Analyst) can add notes, change status, assign or release. This is enforced by policy on every POST, and the forms are not rendered for other roles.
- Status transitions (`InvestigationTransitions`, Core):

  | From | To |
  |---|---|
  | New | In review |
  | In review | Escalated, Confirmed fraud, False positive |
  | Escalated | In review, Confirmed fraud, False positive |
  | Confirmed fraud | Closed, In review |
  | False positive | Closed, In review |
  | Closed | In review (reopen) |

  A change to the same status, an undefined value or any pair not listed is rejected, and nothing is saved.
- Each change stores from, to, user and UTC time (`StatusChange`) in the same save as the status update.
- The status form carries the status the user saw. If it is no longer current (someone else changed it), the change is refused with "changed by someone else" instead of silently overwriting.
- Notes are trimmed, 1 to 2,000 characters, saved with author and UTC time, shown newest first and HTML-encoded (line breaks kept with CSS). Note text is never logged.
- "Assign to me" assigns the current analyst (taking over from anyone). "Release" works only for the current assignee. Assignment changes are not recorded in the history (no schema change in this slice).
- The queue lists every investigation, default sort risk score descending then most recently updated, with filters for status, risk and assignee (unassigned or a named analyst) and paging. A transaction that a re-run later found clean keeps its investigation and is shown with no risk level.

## Consequences
- No migration was needed.
- If the workflow should differ (for example Closed cannot be reopened, or "Confirmed fraud" needs a note), only `InvestigationTransitions` and its test table change.
