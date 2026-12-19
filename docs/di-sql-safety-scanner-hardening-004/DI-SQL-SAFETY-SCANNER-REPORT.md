# DI SQL safety scanner hardening report — TASK-MORGAN-DI-SQL-SAFETY-SCANNER-HARDENING-004

| Field | Value |
| --- | --- |
| Repository | `https://github.com/shadowbootloader/HR` |
| Branch | `di/sql-safety-scanner-hardening-004` |
| Exact parent SHA | `1dd90c9a1a8f585ab58f9578b6d6589e360f6497` |
| Implementation SHA | `b6a51be444aedccbdf81100ca7182e5bb50ea446` |
| Review findings used | `893152b2ce57c19cf97d432114400bbde79e14cf:docs/di-grok-c-review-003/DI-FIXTURE-HARDENING-INDEPENDENT-REVIEW.md` (`I-4`, `D-4`) |
| SQL execution | None. No SQL Server, no LocalDB, no migrations, no `Personnel` access. |
| Production code | `HR/` unchanged. Recovery and `FeatureEnabled` unchanged. |
| Pull request / merge | None. Branch push only. |

`git rev-parse HEAD^` of the implementation commit equals `1dd90c9a1a8f585ab58f9578b6d6589e360f6497`.

## Findings addressed

Independent review `I-4` recorded that schema safety remained a fail-closed scanner, not a T-SQL parser, and that residual scanner gaps stayed IMPORTANT. `D-4` recorded that `GO n` and comment-on-GO-line cases were approximated: `GO n` was consumed as one separator without repeating the batch, and `GO -- comment` was not treated as a separator.

This change replaces the previous line/regex batch splitter and safety checks with one deterministic lexical scanner shared by both fixtures. It does **not** claim to be a complete T-SQL parser.

## Changed files

Implementation commit `b6a51be444aedccbdf81100ca7182e5bb50ea446` changes only `HR.Tests/`:

| Status | Path |
| --- | --- |
| A | `HR.Tests/SqlSafetyScanner.cs` |
| A | `HR.Tests/SqlSafetyScannerTests.cs` |
| M | `HR.Tests/SqlFixtureSafety.cs` |
| M | `HR.Tests/DisposableSqlCatalog.cs` |
| M | `HR.Tests/DiLifetimeSqlFixture.cs` |
| M | `HR.Tests/SqlFixtureSafetyTests.cs` |
| M | `HR.Tests/SqlFixtureHardeningTests.cs` |
| M | `HR.Tests/DiLifetimeSqlFixtureSafetyTests.cs` |

`git diff --stat 1dd90c9a1a8f585ab58f9578b6d6589e360f6497` for the implementation commit lists only those eight `HR.Tests/` paths. `HR/`, `HR.Core/`, `HR/DB/DbScript.sql`, Recovery paths, and `FeatureEnabled` are identical to the parent.

The report commit adds only:

- `docs/di-sql-safety-scanner-hardening-004/DI-SQL-SAFETY-SCANNER-REPORT.md`

## Lexical scanner design

`HR.Tests/SqlSafetyScanner.cs` is a deterministic state-machine tokenizer. `SqlFixtureSafety.SplitSqlBatches`, `ShouldSkipSchemaBatch`, `AssertSchemaBatchIsSafe`, `AssertSqlLexicalFormIsClosed`, `StripComments`, and `StripCommentsAndStrings` now delegate to that scanner.

`SqlServerFixture` and `DiLifetimeSqlFixture` both apply schema through `DisposableSqlCatalog.ApplySchemaAsync`, which calls `SqlFixtureSafety.SplitSqlBatches` and `AssertSchemaBatchIsSafe`. `DiLifetimeSqlSafety` also exposes the same `SplitSqlBatches` / `ShouldSkipSchemaBatch` / `AssertSchemaBatchIsSafe` methods. Both fixtures therefore use the exact same lexical scanner.

### Token types

The scanner emits:

- identifiers / keywords
- bracketed identifiers `[...]` with `]]` unescaping
- double-quoted identifiers `"..."` with `""` unescaping
- single-quoted string literals `'...'` and `N'...'` with `''` unescaping
- numbers, including decimal, exponent, and `0x` hex forms
- punctuation `.` `;` `(` `)` `,`
- operators
- newlines
- horizontal whitespace
- single-line comments `-- ...`
- nested block comments `/* ... /* ... */ ... */`

Safety checks and `GO` detection operate on this token stream. Comments, whitespace, newlines, quoting, and identifier unescaping therefore cannot hide a forbidden construct in executable code.

### Comment, string, and identifier handling

- `--` comments run to the next newline and are trivia.
- Block comments nest. An unbalanced nest such as `/* /* ... */` fails closed.
- Strings may span lines. `GO`, `DROP DATABASE`, `USE`, and `RESTORE` inside a string are string content, not separators or statements.
- Real code after a closed string or comment is still scanned.
- `[Per]]sonnel]` unescapes to `Per]sonnel` and is not treated as `Personnel`.
- `[Personnel]` and `"Personnel"` are identifier tokens and remain subject to catalog checks.
- Null input fails closed. Unrecognized characters outside strings/comments/identifiers fail closed.

Forbidden words inside string literals are no longer treated as executable statements. That is a lexical correction required by this task. Forbidden identifier tokens, including `[RESTORE]` and `"OPENDATASOURCE"`, remain fail-closed.

### `GO` / `GO n` batch splitting

A batch separator is a line whose only non-whitespace / non-comment tokens are:

- `GO`, or
- `GO <positive integer>`

optionally followed on the same line by a `--` comment or a `/* ... */` comment.

Rules:

- `GO` inside a multiline string, quoted identifier, bracketed identifier, or block comment is never a separator.
- `GO`, `GO 1`, and `GO n` split the script. `GO n` repeats the preceding non-empty batch `n` times.
- Repeat counts above `SqlSafetyScanner.MaxGoRepeatCount` (`100`) fail closed.
- `GO 0`, `GO -1`, `GO abc`, `GO 999999999`, `GO 1000000`, `GO 2 extra`, and `GO 2 SELECT 1` fail closed.
- Empty batches are omitted. Comment-only leftover text may still be returned as a batch and is then skipped by `ShouldSkipSchemaBatch`.

Current `HR/DB/DbScript.sql` still contains only plain `GO` lines, so `GO n` expansion does not change the current script's batch count.

### Forbidden construct rules

`AssertSchemaBatchIsSafe` remains fail-closed and still validates the owned disposable database name first. After tokenization it rejects:

- `DROP DATABASE`, `ALTER DATABASE`, `CREATE DATABASE`
- `SINGLE_USER` (preserved from the previous scanner)
- `RESTORE` and `BACKUP`
- any `USE` statement, including `USE` of `master`, `Personnel`, or a disposable catalog name
- `sp_detach_db`, `sp_attach_db`, `sp_attach_single_file_db`, including schema/catalog-qualified or bracketed forms such as `[sys].[sp_detach_db]`
- `OPENROWSET`, `OPENDATASOURCE`, `OPENQUERY`
- `EXEC` / `EXECUTE`, including `EXEC(...)`, `EXEC @var`, `EXEC sp_executesql`, `EXEC sp_sqlexec`, and `EXEC [master]..xp_cmdshell`
- `xp_cmdshell` as an identifier
- catalog-qualified `Personnel` references: 2-part `Personnel..Table`, 3-part `Personnel.dbo.Table`, 4-part `Server.Personnel.dbo.Table`, quoted `"Personnel"`, bracketed `[Personnel]`, mixed case, and comment/whitespace splits such as `Personnel /*c*/ . dbo . Users`

The only remaining `EXEC` allowlist is the existing extended-property form `sys.sp_addextendedproperty` / `[sys].[sp_addextendedproperty]`. That allowlist is unchanged. All other `EXEC` / `EXECUTE` forms remain rejected.

`ShouldSkipSchemaBatch` still skips:

- standalone `USE [master]` / `USE [Personnel]` setup batches
- database-level setup batches (`CREATE`/`ALTER`/`DROP DATABASE`, fulltext, vardecimal, `QUERY_STORE`)
- operational seed batches for `AppUser`, `UserRole`, `Employee`, `EmployeeSupplement`, `EmployeeSelfAssessment`, `Department`, `Document`, `PersonFile`, `AssessmentAttempt`, `AssessmentAnswer`, and `AssessmentAssignment`

Skipped batches are not executed. Surviving batches still have to pass `AssertSchemaBatchIsSafe`.

### Fail-closed malformed input

The scanner rejects:

- unterminated single-quoted string literals, including `N'...`
- unterminated block comments, including unbalanced nested `/* /* ... */`
- unterminated bracketed identifiers `[...`
- unterminated double-quoted identifiers `"...`
- malformed `GO` lines listed above
- null SQL input
- unrecognized characters outside strings, comments, and identifiers

## Behavioral and adversarial test coverage

New suite: `HR.Tests/SqlSafetyScannerTests.cs`.

Updated suites:

- `HR.Tests/SqlFixtureSafetyTests.cs` — `GO 2` now expands the preceding batch
- `HR.Tests/SqlFixtureHardeningTests.cs` — nested balanced comments are accepted; string-literal contents are not false-positive statements; identifier tokens named `RESTORE` / `BACKUP` / `OPENQUERY` / `OPENDATASOURCE` remain rejected
- `HR.Tests/DiLifetimeSqlFixtureSafetyTests.cs` — lifetime fixture scans the real `DbScript.sql` through the shared scanner

Covered cases include:

- tokenizer recognition of comments, nested comments, escaped strings, escaped identifiers, numbers, and punctuation
- `GO` inside multiline strings and comments
- `GO`, `GO 1`, `GO 3` expansion, and `GO` with trailing `--` or `/* */` comments
- fail-closed `GO 0`, `GO -1`, `GO abc`, `GO 999999999`, `GO 1000000`, `GO 2 extra`
- comment-obfuscated `DROP /*x*/ DATABASE` and `Personnel /*c*/ . dbo . Users`
- every listed forbidden construct, including qualified attach/detach procedures and `EXEC [master]..xp_cmdshell`
- escaped quotes `''`, `""`, `]]`
- unterminated string, nested comment, bracketed identifier, and quoted identifier
- shared scanner results for both fixture facades

### `HR/DB/DbScript.sql` offline verification

The file was read only. No SQL connection was opened.

Offline scan of the current script through the shared scanner:

| Measure | Count |
| --- | --- |
| Split batches | 873 |
| Skipped setup / operational / empty-or-comment batches | 52 |
| Surviving batches accepted as safe | 821 |
| `GO n` lines in the current script | 0 |

The surviving batches include `CREATE TABLE`, lookup seeds such as `INSERT [dbo].[Geo]`, and allowlisted `sys.sp_addextendedproperty` batches. Operational `AppUser` / `Employee` seed batches are skipped, matching the current fixture policy used by both `SqlServerFixture` and `DiLifetimeSqlFixture`.

## Build and offline test counts

SQL environment variables and opt-in tokens were unset for every test run:

- `HR_TEST_SQL_OPT_IN`
- `HR_TEST_SQL`
- `HR_TEST_SQL_SERVER_IDENTITY`
- `HR_DI_LIFETIME_SQL_OPT_IN`
- `HR_DI_LIFETIME_SQL`
- `HR_DI_LIFETIME_SQL_SERVER_IDENTITY`

SQL tests: **NOT RUN** (26 skipped).

| Command | Result |
| --- | --- |
| `dotnet build HR.Tests/HR.Tests.csproj -c Release -p:TreatWarningsAsErrors=true` | 0 warnings, 0 errors |
| `dotnet build -c Release -p:TreatWarningsAsErrors=true -p:EnableWindowsTargeting=true` | 0 warnings, 0 errors |
| `dotnet test HR.Tests/HR.Tests.csproj -c Release --no-build` | Failed: 0, Passed: 449, Skipped: 26, Total: 475 |
| `SqlSafetyScannerTests` | Failed: 0, Passed: 59, Skipped: 0, Total: 59 |
| `SqlFixtureSafetyTests` | Failed: 0, Passed: 66, Skipped: 0, Total: 66 |
| `SqlFixtureHardeningTests` | Failed: 0, Passed: 64, Skipped: 0, Total: 64 |
| `DiLifetimeSqlFixtureSafetyTests` | Failed: 0, Passed: 14, Skipped: 0, Total: 14 |
| `SqlFixtureIdentityTests` | Failed: 0, Passed: 47, Skipped: 0, Total: 47 |

## Remaining scanner limitations

This is a deterministic lexical safety scanner. It is **not** a complete T-SQL parser and does not model the full SQL Server grammar, name resolution, control flow, or execution semantics.

Concrete remaining limitations:

- Dynamic SQL assembled from `CHAR()`, hex, concatenation, or variables is not fully modeled unless it appears as a rejected `EXEC` / `EXECUTE` / `sp_executesql` / `sp_sqlexec` form.
- A 1-part `FROM Personnel` is not flagged unless `Personnel` is adjacent to `.` or is the target of `USE` / `CREATE|ALTER|DROP DATABASE`. In T-SQL that 1-part name is a table in the current catalog. `USE Personnel` is rejected separately.
- Linked-server four-part names that do not contain the token `Personnel` are outside the catalog detector. `OPENQUERY` is rejected.
- When `QUOTED_IDENTIFIER` is `OFF`, SQL Server can treat `"..."` as a string. This scanner always treats `"..."` as a quoted identifier.
- `GO n` expansion is bounded at 100 repeats. Larger counts fail closed rather than expanding.
- The scanner does not prove that a surviving batch is valid T-SQL, only that the modeled lexical forms are closed and that the bounded forbidden-construct set is absent.
- Live schema apply, fixture initialize/dispose, and the 26 SQL tests were **NOT RUN**.
- Future edits to `HR/DB/DbScript.sql` still need offline re-validation.

No automatic database deletion or cleanup was added. Existing fail-closed cleanup, identity, connection, and catalog rules were left in place.
