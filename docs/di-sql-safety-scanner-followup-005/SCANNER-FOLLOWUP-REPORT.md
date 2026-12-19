# DI SQL safety scanner follow-up report — TASK-MORGAN-SQL-SAFETY-SCANNER-FOLLOWUP-005

| Field | Value |
| --- | --- |
| Repository | `https://github.com/shadowbootloader/HR` |
| Branch | `di/sql-safety-scanner-followup-005` |
| Exact parent SHA | `b6a51be444aedccbdf81100ca7182e5bb50ea446` |
| Implementation SHA | `525124a92ad3a79b85c86a5d81f92ca114957005` |
| SQL execution | None. No SQL Server, no LocalDB, no migrations, no `Personnel` access. |
| Production code | `HR/` unchanged. Recovery and `FeatureEnabled` unchanged. |
| Pull request / merge | None. Branch push only. |

`git rev-parse HEAD^` of the implementation commit equals `b6a51be444aedccbdf81100ca7182e5bb50ea446`.

## Findings addressed

The parent scanner already rejected catalog-qualified `Personnel` names (`Personnel.dbo.Table`, `Personnel..Table`, `Server.Personnel.dbo.Table`) and `USE` / `CREATE|ALTER|DROP DATABASE Personnel`. Two residual gaps remained:

- A bare one-part `Personnel` object name such as `SELECT * FROM Personnel` was not rejected unless `Personnel` was adjacent to `.` or was a `USE` / database-DDL target.
- Four-part linked-server names that did not contain the token `Personnel`, such as `LinkedSrv.OtherDb.dbo.T`, were outside the catalog detector.

This change extends the same shared lexical scanner. It does **not** claim to be a complete T-SQL parser. Ambiguous object-name chains fail closed.

## Changed files

Implementation commit `525124a92ad3a79b85c86a5d81f92ca114957005` changes only `HR.Tests/`:

| Status | Path |
| --- | --- |
| M | `HR.Tests/SqlSafetyScanner.cs` |
| M | `HR.Tests/SqlSafetyScannerTests.cs` |
| M | `HR.Tests/SqlFixtureSafetyTests.cs` |
| M | `HR.Tests/DiLifetimeSqlFixtureSafetyTests.cs` |

`git diff --stat b6a51be444aedccbdf81100ca7182e5bb50ea446` for the implementation commit lists only those four `HR.Tests/` paths. `HR/`, `HR.Core/`, `HR/DB/DbScript.sql`, Recovery paths, and `FeatureEnabled` are identical to the parent.

The report commit adds only:

- `docs/di-sql-safety-scanner-followup-005/SCANNER-FOLLOWUP-REPORT.md`

`SqlServerFixture` and `DiLifetimeSqlFixture` still apply schema through `DisposableSqlCatalog.ApplySchemaAsync`, which calls `SqlFixtureSafety.SplitSqlBatches` and `AssertSchemaBatchIsSafe`. Those methods still delegate to `SqlSafetyScanner`. Both fixtures therefore continue to use this exact shared scanner.

## Bare one-part `Personnel` object-name rule

`AssertSchemaBatchIsSafe` now rejects `Personnel` when it appears as an object name after a modeled object-name introducer. Matching is case-insensitive and accepts unquoted `Personnel`, `[Personnel]`, and `"Personnel"`. Trivia between tokens is ignored, so whitespace, newlines, `--` comments, and nested `/* /* ... */ */` comments cannot hide the name.

Object-name introducers covered:

- `FROM`, including comma-joined sources such as `FROM dbo.A, Personnel` and `FROM A, [Personnel]`
- `JOIN` / `INNER JOIN` / `LEFT JOIN` / `LEFT OUTER JOIN` / `RIGHT JOIN` / `FULL OUTER JOIN` / `CROSS JOIN`
- `CROSS APPLY` / `OUTER APPLY`
- `INSERT`, `INSERT INTO`, `INSERT TOP (1) INTO`
- `UPDATE`, `UPDATE TOP (1)`
- `DELETE`, `DELETE FROM`, `DELETE TOP (1) FROM`
- `REFERENCES`
- `INTO` (`SELECT ... INTO Personnel`)
- `MERGE` / `MERGE INTO`
- `TRUNCATE TABLE`
- `CREATE TABLE` / `ALTER TABLE` / `DROP TABLE`, including `DROP TABLE IF EXISTS`

A one-part name is rejected when the single identifier equals `Personnel`. A two-part or three-part object name is also rejected when any part equals `Personnel`, so `FROM dbo.Personnel` remains fail-closed. Nested subqueries, `EXISTS`, and CTEs are covered because every introducer in the token stream is inspected, including `FROM` inside parentheses.

The existing catalog rule still rejects any `Personnel` token followed by `.`, which continues to catch `Personnel.dbo.Employee`, `Personnel..Employee`, and `Personnel.Column`. `USE Personnel` and `CREATE|ALTER|DROP DATABASE Personnel` remain rejected.

### Why legitimate columns, aliases, strings, and `DbScript.sql` stay accepted

The new detector looks only at object-name positions. It does not treat every `Personnel` identifier as a table.

Preserved cases:

- Column names: `SELECT Personnel FROM Employees`, `WHERE t.Personnel = 1`, `WHERE e.Personnel = 'x'`, `ORDER BY Personnel`, `CREATE TABLE T (Personnel INT)`, `Personnel NVARCHAR(100)`
- Aliases: `SELECT e.Id FROM Employees AS Personnel`, `SELECT 1 AS Personnel`, `FROM Employees Personnel`
- String literals: `'FROM Personnel'`, `N'JOIN Personnel'`, `'A.B.C.D'`
- Unrelated identifiers: `PersonnelCode`, `PersonnelId`, `Personnel_Archive`, `Personnel_Backup`, `dbo.Employees`
- Two-part and three-part non-`Personnel` names, which remain allowed under the existing policy: `[dbo].[Employee]`, `dbo.Employees`, `OtherDb.dbo.Employee`, `sys.sp_addextendedproperty`

`HR/DB/DbScript.sql` was inspected read-only. Surviving schema batches use two-part names such as `[dbo].[Employee]`, `REFERENCES [dbo].[Employee]`, `INSERT [dbo].[Geo]`, and `sys.sp_addextendedproperty`. The only `Personnel` catalog tokens are in skipped setup batches (`CREATE DATABASE`, `ALTER DATABASE`, `USE [Personnel]`, `EXEC [Personnel].[dbo].[sp_fulltext_database]`). Column `PersonnelCode` is unrelated. The current script still contains 873 `GO` lines. The offline scan of every surviving batch passed for both fixture facades with zero false positives.

`alias.Personnel` column qualification is now accepted. The previous catalog check treated every `Personnel` token preceded by `.` as a catalog reference, which would have false-positived `WHERE t.Personnel = 1`. That check now rejects a dotted `Personnel` only when `Personnel` is also followed by `.` (middle qualifier) or when the dotted name is read as an object name. `Personnel` followed by `.` remains rejected, so catalog-qualified forms are unchanged.

## Four-part linked-server rejection rule

`HR/DB/DbScript.sql` contains no four-part object names. The scanner therefore rejects every four-part or longer identifier chain unconditionally. No safe exception was added.

A chain is counted from identifier / bracketed / quoted-identifier parts separated by `.`, including sparse forms:

- `a.b.c.d`
- `a..c.d`
- `a...d` / `Srv...T`
- `a.b..d`
- `[LinkedSrv].[OtherDb].[dbo].[T]`
- `"LinkedSrv"."OtherDb"."dbo"."T"`
- mixed quoting such as `[Srv].OtherDb.[dbo].T` and `"LinkedSrv".OtherDb..T`
- comment/whitespace splits such as `Srv /*c*/ . Db . dbo . T`

Numeric literals are not identifier chains. `1.2`, `39.99`, and `0.4` remain numbers, so `HR/DB/DbScript.sql` decimals are not treated as linked-server names. Malformed chains with a trailing dot after three or more parts fail closed. Leading-dot chains with four or more parts also fail closed.

Two-part and three-part non-`Personnel` names remain allowed, matching the existing policy. Existing `Personnel` catalog detection is unchanged for qualified `Personnel` names.

## Behavioral and adversarial tests

`HR.Tests/SqlSafetyScannerTests.cs` now covers:

- every listed one-part `Personnel` object-name context, including comma `FROM`, `JOIN` variants, `APPLY`, `INSERT`/`UPDATE`/`DELETE` `TOP` forms, `REFERENCES`, `SELECT ... INTO`, `MERGE`, `TRUNCATE`, and `CREATE|ALTER|DROP TABLE`
- nested subqueries, `EXISTS`, and CTEs
- comment, whitespace, bracket, quote, and case obfuscation
- four-part linked-server forms listed above
- preservation of columns, aliases, strings, unrelated identifiers, two-part/three-part non-`Personnel` names, and decimal literals
- full offline scan of `HR/DB/DbScript.sql`
- source-level confirmation that both fixtures still reach `SqlSafetyScanner` through `DisposableSqlCatalog` and `SqlFixtureSafety`

`SqlFixtureSafetyTests` and `DiLifetimeSqlFixtureSafetyTests` also assert that both facades reject bare `FROM Personnel` and, where applicable, a four-part linked-server name.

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
| `dotnet test HR.Tests/HR.Tests.csproj -c Release --no-build` | Failed: 0, Passed: 529, Skipped: 26, Total: 555 |
| `SqlSafetyScannerTests` | Failed: 0, Passed: 135, Skipped: 0, Total: 135 |
| `SqlFixtureSafetyTests` | Failed: 0, Passed: 70, Skipped: 0, Total: 70 |
| `SqlFixtureHardeningTests` | Failed: 0, Passed: 64, Skipped: 0, Total: 64 |
| `DiLifetimeSqlFixtureSafetyTests` | Failed: 0, Passed: 14, Skipped: 0, Total: 14 |
| `SqlFixtureIdentityTests` | Failed: 0, Passed: 47, Skipped: 0, Total: 47 |

## Remaining scanner limitations

This is a deterministic lexical safety scanner. It is **not** a complete T-SQL parser and does not model the full SQL Server grammar, name resolution, control flow, or execution semantics.

Concrete remaining limitations:

- Dynamic SQL assembled from `CHAR()`, hex, concatenation, or variables is not fully modeled unless it appears as a rejected `EXEC` / `EXECUTE` / `sp_executesql` / `sp_sqlexec` form.
- Object-name detection covers the introducers listed above. Other table-target syntax that this scanner does not model, such as some `OUTPUT ... INTO` variants beyond the generic `INTO` check, index DDL, or `UPDATE STATISTICS`, is not a complete grammar walk.
- A table alias named `Personnel` used later as `Personnel.Column` is still rejected, because any `Personnel` token followed by `.` remains a fail-closed catalog-style check. `AS Personnel` itself is accepted.
- Three-part cross-database names that do not contain `Personnel` remain allowed, matching the previous policy. Four-part names are rejected.
- When `QUOTED_IDENTIFIER` is `OFF`, SQL Server can treat `"..."` as a string. This scanner always treats `"..."` as a quoted identifier.
- `GO n` expansion remains bounded at 100 repeats. Larger counts fail closed rather than expanding.
- The scanner does not prove that a surviving batch is valid T-SQL, only that the modeled lexical forms are closed and that the bounded forbidden-construct set is absent.
- Live schema apply, fixture initialize/dispose, and the 26 SQL tests were **NOT RUN**.
- Future edits to `HR/DB/DbScript.sql` still need offline re-validation.

No automatic database deletion or cleanup was added. Existing fail-closed cleanup, identity, connection, and catalog rules were left in place. No existing safety rule was removed: qualified `Personnel` names, `USE`, database DDL, dynamic SQL, backup/restore/attach/rowset constructs, and the `sys.sp_addextendedproperty` allowlist remain as they were.
