# ADR 0002: Fraud rule engine

Status: Accepted

## Decision
`FraudAnalyzer` in Core is a pure function: `Analyze(transaction, history, rules, thresholds)` returns a score, a risk level and the flags raised. It has no database or web dependencies.
- Rules are stored as data (`FraudRule`) with JSON parameters parsed per rule type: large amount, repeated transaction, suspicious pattern (structuring) and unusual location.
- Risk level comes from configurable thresholds applied to the summed score.

## Consequences
Rules can be edited by an administrator without code changes, and the engine is unit tested without infrastructure.
