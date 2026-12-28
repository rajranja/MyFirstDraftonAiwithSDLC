# ADR 0002: Fraud rule engine

Status: Accepted

## Decision
`FraudAnalyzer` in Core is a pure function: `Analyze(transaction, history, rules, thresholds)` returns a score, a risk level and the flags raised. It has no database or web dependencies.
- Rules are stored as data (`FraudRule`) with JSON parameters parsed per rule type: large amount, repeated transaction, suspicious pattern (structuring) and unusual location.
- Risk level comes from configurable thresholds applied to the summed score.

## Consequences
Rules can be edited by an administrator without code changes, and the engine is unit tested without infrastructure.

## Persistence of results (transactions slice)
- A transaction is analysed against the account's latest 200 other transactions, using the current rules and the `Risk.*` settings (defaults 30 and 60 if a setting is missing or invalid).
- Flags and the investigation are saved in the same `SaveChanges` as the transaction.
- "Re-run rules" replaces the flags in one save, so duplicates are impossible. If a re-run finds the transaction clean, an existing investigation is kept (score 0, status and notes untouched) rather than deleted, to preserve the audit trail. Lists and detail pages show such a transaction as clean.
- A rule with invalid parameters throws `InvalidRuleParametersException` and the save fails. Rule administration (AC-M2) is where parameters get validated.
