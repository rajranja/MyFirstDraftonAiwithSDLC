# ADR 0003: CSV upload parsed in memory, no server-side file storage

Status: Accepted (CSV; .xlsx was added later in ADR 0007, which replaces the "not supported yet" message below)

## Decision
- The upload is read from the request into memory and never written to disk. The client file name is stored only as display text in `UploadBatch.FileName` and is HTML-encoded on output.
- The name must pass `PathSecurity.IsSafeToken(name, allowSpace: true)` (letters, digits, space, dot, dash, underscore; no `..`, separators, drive letters, `%`-encoding or streams). Anything else gets 400 and is neither echoed in the response nor logged raw. `PathSecurity` was added to Infrastructure from the organisation reference.
- Checks run in this order, each answering 400 with nothing saved: file present, safe name, extension (`.csv`; `.xlsx` gets its own "not supported yet" message), non-empty, size against `Upload.MaxFileSizeMb`, content signature (known binary formats, NUL bytes, UTF-16 and invalid UTF-8 are refused), then structure (header, required columns, no duplicate columns, quotes closed, row count against `Upload.MaxRows`). A hard 64 MB request ceiling applies whatever the setting says.
- Parsing and row validation are a pure Core function (`CsvImportParser`, RFC 4180 quoting, BOM, CRLF/LF/CR). Row problems are reported with row numbers (header = row 1) and all reasons for the row; good rows still import.
- Dates must be ISO 8601 (`yyyy-MM-dd`, with optional time and `Z` or offset) to avoid day/month ambiguity. Channel and category match case-insensitively; the category must be active.
- A row whose `ExternalRef` repeats earlier in the file, or was already imported, is rejected (the database also has a unique index per source).
- Cells starting with `=`, `+`, `-` or `@` are stored unchanged as text and are neutralised when exported (report slice).
- Accepted rows are analysed with the same `RuleRunner` as manual entry; later rows see earlier rows of the file as history. The batch and all transactions, flags and investigations are saved in a single write.
- The result is rendered in the POST response (no redirect), because row errors are not stored. Refreshing the result page asks the browser to resubmit; rows with an `ExternalRef` are then rejected as already imported.

## Consequences
- Memory use is bounded by the size limit. A batch of up to `Upload.MaxRows` rows is one SQLite write transaction.
- Re-uploading a corrected file works for rows that carry an `ExternalRef`; rows without one can be imported twice.
