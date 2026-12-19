# DI fixture-safety independent review — TASK-GROK-C-DI-FIXTURE-REMEDIATION-REVIEW-002

| Field | Value |
| --- | --- |
| Repository | `https://github.com/shadowbootloader/HR` |
| Review type | Independent, read-only security and test-infrastructure review |
| Official recovery baseline / docs parent | `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` |
| Target implementation | `ade90e9d007c3a48ad1e919ee18ca297de0e3fe2` |
| Target parent | `b601c840901cad4c00b9f70b95b6a2e0de787db8` |
| Implementation report commit | `b8b01f270fce3c127aa0063e47d1cdd69f7bfafb` |
| Prior independent review | `93afb5b8ca66bf724ba53c997ad1f04e4bbe068d` |
| Hardened DI ancestor | `efce1222099447df2d2efaa723c230e63fc041a8` |
| Review branch | `docs/di-grok-c-review-002` based exactly on `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` |
| SQL execution | None. No LocalDB, no migrations, no `Personnel` access. |
| Verdict | **APPROVE WITH CONDITIONS** |

## Findings summary

| Class | Count | IDs |
| --- | --- | --- |
| BLOCKER | 0 | — |
| IMPORTANT | 11 | I-1, I-3, I-4, I-5, I-6, I-7, I-8, I-10, I-11, I-12, N-1 |
| DEFERRED | 4 | D-1, D-2, D-3, D-4 |
| **Open total** | **15** | |

Prior blockers **B-1** and **B-2** are closed on the target implementation `ade90e9d`. No fixture path on that commit drops, alters, or recreates `Personnel`. Approval is conditional because live SQL initialize/dispose was not executed, the T-SQL checker remains a scanner, leftover disposable catalogs are possible after crash or marker failure, 26 SQL tests remain unexecuted, and parameterless production constructors still fall back to `Database=Personnel`.

---

## 1. Scope, method, and commit identity

All required commits were fetched with `git fetch --all --tags` and inspected with read-only `git show`, `git diff`, `git ls-tree`, `git grep`, and `git merge-base`. The working tree stayed on `e36eeb959af3db81482450ddf21d8c0f1d9a9c55`. Target sources were read from git objects at `ade90e9d007c3a48ad1e919ee18ca297de0e3fe2`. The implementation report was used only as a claim list, then checked against source.

| Commit | Role | Parent |
| --- | --- | --- |
| `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` | Official recovery baseline (merge) | `44f48dd7fbce96a3ca49103231f1f0858f84767b` and `49283b34f4f8c7d60c43c768eddd8b33b303d89f` |
| `b601c840901cad4c00b9f70b95b6a2e0de787db8` | Lifetime tests ported onto hardened DI baseline | `efce1222099447df2d2efaa723c230e63fc041a8` |
| `ade90e9d007c3a48ad1e919ee18ca297de0e3fe2` | SQL fixture safety remediation | `b601c840901cad4c00b9f70b95b6a2e0de787db8` |
| `b8b01f270fce3c127aa0063e47d1cdd69f7bfafb` | Implementation report | `ade90e9d007c3a48ad1e919ee18ca297de0e3fe2` |
| `93afb5b8ca66bf724ba53c997ad1f04e4bbe068d` | Prior independent review | `efce1222099447df2d2efaa723c230e63fc041a8` |
| `8c99691169a901b6937b412043aa31afba1832d1` | Historical destructive DI fixture | `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` |

`git diff --stat b601c84..ade90e9d` changes only seven `HR.Tests/` files: `DiLifetimeSqlFixture.cs`, `DiLifetimeSqlFixtureSafetyTests.cs`, `DiLifetimeSqlServerTests.cs`, `DisposableSqlCatalog.cs`, `SqlFixtureSafety.cs`, `SqlFixtureSafetyTests.cs`, and `SqlServerFixture.cs`. Production `HR/` and `HR.Core/` are identical to `efce122`. `HR/DB/DbScript.sql` is unchanged.

`efce122` is an ancestor of both `b601c84` and `ade90e9d`. `8c99691` is **not** an ancestor of `ade90e9d`. The only remote branch still containing `8c99691` is `origin/di/lifetime-tests-001`.

This review did not run `dotnet test`, did not open SQL connections, and did not execute schema scripts. Schema-batch analysis decoded `HR/DB/DbScript.sql` offline (UTF-16 LE BOM) and applied the same skip/reject predicates implemented in `SqlFixtureSafety.cs`.

---

## 2. Verdict

**APPROVE WITH CONDITIONS**

`ade90e9d` closes the destructive `Personnel` lifecycle that previously made this suite unsafe to execute. Both SQL fixtures now require a dedicated opt-in token, refuse remote data sources before connect, create a unique disposable catalog, and drop only that owned catalog after identity and marker proof.

Conditions that remain in force:

1. Do not execute `8c99691` or `origin/di/lifetime-tests-001`. That historical fixture still drops `Personnel`.
2. Run SQL tests only after a separate explicit authorization, on an isolated local instance that does not contain `Personnel`, with the new opt-in variables set and with `HR_TEST_SQL` alone left insufficient.
3. Treat leftover `HR_TEST_*` / `HR_DI_LIFETIME_*` catalogs after crash, testhost kill, or create-without-marker as requiring manual cleanup on the disposable instance.
4. Treat the schema checker as a fail-closed scanner, not a full T-SQL parser. Re-validate any future edit of `DbScript.sql`.
5. Keep parameterless production constructors out of UI and helpers. They still resolve `PersonnelConnection.Resolve()` fallback `Server=.;Database=Personnel;...`.

Until a later authorized live run proves create, schema apply, marker write, and owned drop, this approval covers fixture **safety of the code**, not live SQL correctness.

---

## 3. Mandatory checks

### 3.1 B-2 and B-1 — can any fixture drop, alter, or recreate `Personnel`?

**B-2 on `ade90e9d`: CLOSED.**

Parent `b601c84` `HR.Tests/SqlServerFixture.cs` still contained the destructive path:

- Lines 14–20: any non-empty `HR_TEST_SQL` proceeded.
- Lines 30–37: `ALTER DATABASE Personnel SET SINGLE_USER WITH ROLLBACK IMMEDIATE`, `DROP DATABASE Personnel`, `CREATE DATABASE Personnel`.
- Lines 111–122: `FindScript()` required missing `HR/DB/LastPersonnel.sql`.
- Line 62: `DisposeAsync` was a no-op.

On `ade90e9d`, `HR.Tests/SqlServerFixture.cs` is a thin wrapper around `DisposableSqlCatalog`:

- Lines 10–12 construct `DisposableSqlCatalog` with prefix `HR_TEST_` and marker `__HR_TEST_SQL_OWNER`.
- Lines 25–29 read `HR_TEST_SQL_OPT_IN`, `HR_TEST_SQL`, and `HR_TEST_SQL_SERVER_IDENTITY`.
- Lines 33–51 skip when opt-in is absent and throw when opt-in is present but configuration is unsafe.
- Lines 55–58 publish `_catalog.Connection` into the retained property name `PersonnelConnection`, then `AssertTestConnectionString` requires an `HR_TEST_` catalog.

The only `CREATE DATABASE` / `ALTER DATABASE ... SINGLE_USER` / `DROP DATABASE` statements in fixture runtime code are in `DisposableSqlCatalog.cs`:

- Line 54: `CREATE DATABASE ` + `QuoteValidatedDatabaseName(_databaseName, _prefix)`
- Line 99: `ALTER DATABASE ` + quoted owned name + ` SET SINGLE_USER WITH ROLLBACK IMMEDIATE`
- Line 100: `DROP DATABASE ` + quoted owned name

`QuoteValidatedDatabaseName` (`SqlFixtureSafety.cs` lines 107–111) calls `ValidateDatabaseName` first. `ValidateDatabaseName` (lines 95–105) rejects `Personnel`, system databases, and any name that does not match `^HR_TEST_[0-9A-F]{32}$` or `^HR_DI_LIFETIME_[0-9A-F]{32}$`. The quoted identifier therefore cannot be `Personnel`.

Additional gates:

- `AssertNotProductionCatalog` (`SqlFixtureSafety.cs` lines 279–285) rejects catalog `Personnel` case-insensitively, including `[Personnel]` / `"Personnel"` via `UnwrapIdentifier` (lines 697–707).
- `ValidateConfiguredConnection` (lines 146–152) rejects catalog `Personnel` and any catalog other than empty or `master`.
- `AssertOpenCatalog` (lines 263–276) aborts if `connection.Database` is `Personnel`.
- `DisposableSqlCatalog.ExecuteAsync` (lines 270–275) refuses to run any command when the open catalog is `Personnel`.
- `ReadAndAssertServerAsync` (lines 114–140) probes `DB_ID(@productionName)` from `master` and aborts if `Personnel` exists. The fixture never opens `Personnel`.

`git grep` of `ade90e9d:HR.Tests` for `DROP DATABASE`, `CREATE DATABASE`, `SINGLE_USER`, `LastPersonnel`, and `Personnel` found:

| Location | Classification |
| --- | --- |
| `DisposableSqlCatalog.cs` lines 54, 99–100 | Guarded create/drop of the validated unique name |
| `SqlFixtureSafety.cs` detectors | Reject/skip patterns, not executed DDL |
| Safety tests | Negative samples |
| `SqlServerFixture.PersonnelConnection` | Property name only; value is the disposable catalog string |
| Collection tests using `_sql.PersonnelConnection` | Consume the fixture-published disposable string |
| `LastPersonnel.sql` | No remaining fixture reference |

**B-1 status:** historical commit `8c99691` `HR.Tests/DiLifetimeSqlFixture.cs` lines 69–87 still opt in solely through `HR_TEST_SQL` and execute `DROP DATABASE Personnel` / `CREATE DATABASE Personnel`. That commit is absent from `ade90e9d` and from `b601c84`. It remains reachable on `origin/di/lifetime-tests-001` and must not be executed. Current branch tip of the remediation (`b8b01f2` / `ade90e9d`) contains only the successor DI fixture.

### 3.2 Explicit opt-in

`SqlFixtureSafety.EvaluateSetup` (`SqlFixtureSafety.cs` lines 61–86):

| Input | Decision |
| --- | --- |
| Missing or whitespace opt-in | `SkipOffline`, even if a connection string is present |
| Opt-in present but not exactly the required token after trim | `FailClosed` |
| Opt-in correct, connection or identity missing | `FailClosed` |
| Opt-in correct, `ValidateConfiguredConnection` or `ValidateExpectedServerIdentity` throws | `FailClosed` |
| All checks pass | `Proceed` |

Required tokens (`SqlFixtureSafety.cs` lines 24–32):

| Fixture | Opt-in variable | Required value | Connection | Identity |
| --- | --- | --- | --- | --- |
| Legacy collection | `HR_TEST_SQL_OPT_IN` | `CREATE_DISPOSABLE_HR_TEST_DATABASE` | `HR_TEST_SQL` | `HR_TEST_SQL_SERVER_IDENTITY` |
| DI lifetime | `HR_DI_LIFETIME_SQL_OPT_IN` | `CREATE_DISPOSABLE_HR_DI_LIFETIME_DATABASE` | `HR_DI_LIFETIME_SQL` | `HR_DI_LIFETIME_SQL_SERVER_IDENTITY` |

`HR_TEST_SQL` alone cannot start setup. `SqlServerFixture.InitializeFromConfigurationAsync` (`SqlServerFixture.cs` lines 33–51) returns skip when `EvaluateSetup` is `SkipOffline`. `SqlFixtureSafetyTests.HrTestSqlAlone_DoesNotOptInDestructiveLifecycle` (lines 57–73) asserts skip when opt-in is null and fail-closed when opt-in is `yes`.

Fail-closed versus skip:

- Offline skip: `SqlServerFixture` sets `IsAvailable = false` and a skip reason; collection tests call `Skip.IfNot(_sql.IsAvailable, ...)`.
- DI skip: `DiLifetimeSql.RequireConnectionAsync` (`DiLifetimeSqlFixture.cs` lines 30–33) uses `Skip.IfNot(false, ...)`.
- After explicit opt-in, setup failures throw (`SqlServerFixture.cs` lines 47–51 and 61–80; `DiLifetimeSqlFixture.cs` lines 128–162). They are not converted into skips.

`HR_TEST_SQL_RECOVERY` is unused by these fixtures.

Opt-in comparison is ordinal and case-sensitive after trim. A wrong-case token fails closed.

### 3.3 Local-instance allowlisting

`ValidateLocalDataSource` (`SqlFixtureSafety.cs` lines 155–210) runs from `ValidateConfiguredConnection` before any setup `SqlConnection` is constructed.

Allowlisted hosts, case-insensitive (`IsAllowlistedLocalHost` lines 610–618):

- `localhost`
- `127.0.0.1`
- `::1` after `UnwrapIpv6` (lines 689–695), so `[::1]` is accepted
- `(local)`
- `.`

LocalDB: host `(localdb)` is accepted only with an instance matching `^[A-Za-z0-9][A-Za-z0-9_-]{0,127}$` (lines 190–197). `(localdb)` alone is rejected.

Protocol handling:

- `tcp:` and `lpc:` prefixes are stripped (lines 174–177), then the remaining host is allowlisted.
- `admin:` is rejected (lines 178–179).
- `np:` named pipes are accepted only for `\\.\pipe\`, `\\localhost\pipe\`, and `\\127.0.0.1\pipe\` (lines 623–634). A TCP port on an `np:` source is rejected (lines 163–166).

Ports: `SplitHostPort` (lines 636–664) accepts `,1`–`,65535`. Non-numeric ports throw. Named instances are split on the first `\` and must match the instance regex (lines 206–209, 674–687).

`SqlConnectionStringBuilder` maps `Server`, `Data Source`, `Addr`, `Address`, and `Network Address` onto `DataSource`. `ValidateConfiguredConnection` reads `builder.DataSource` (lines 134–139), so those aliases are covered by the same allowlist.

Rejected examples covered by `SqlFixtureSafetyTests.RemoteHostAndUnrecognizedAlias_AreRejectedBeforeAnyConnection` (lines 30–54): `prod-sql`, `sql.example.com`, `10.0.0.8`, `192.168.1.20,1433`, `tcp:db.internal,1433`, `SERVER01\SQLEXPRESS`, `isolated-di-lifetime`, `(localdb)`, remote named pipes, `admin:localhost`.

Trailing spaces are trimmed (`dataSource.Trim()` line 162; host/instance trim lines 678–684). A trailing DNS dot such as `localhost.` is not equal to `localhost` and is rejected. Other loopback IPv4 addresses such as `127.0.0.2` are rejected because the allowlist is exact-match, which is fail-closed.

`AttachDbFilename` is rejected when non-empty (`ValidateConfiguredConnection` lines 141–144). Catalogs other than empty or `master` are rejected (lines 146–152).

**Residual allowlist gap (part of I-1):** `ValidateConfiguredConnection` never reads `SqlConnectionStringBuilder.FailoverPartner`. `BuildMasterConnection` and `BuildTestConnection` copy the configured builder and overwrite only `InitialCatalog` (and MARS on the test string) (`SqlFixtureSafety.cs` lines 220–244). A string such as `Server=localhost;Failover Partner=prod-sql,1433;Database=master` therefore passes the local-host check. If the primary is unreachable, SqlClient can connect to the failover partner. The later `Personnel`-absent probe and unique-name drop still prevent a `Personnel` drop, but disposable create/drop could run on a non-allowlisted server. No safety test covers `Failover Partner`.

### 3.4 Server identity checks

Pre-create and pre-cleanup both call `ReadAndAssertServerAsync` (`DisposableSqlCatalog.cs` lines 48 and 87–88). The query (lines 114–123) is:

```sql
SELECT
    CONVERT(nvarchar(256), @@SERVERNAME),
    CONVERT(nvarchar(256), SERVERPROPERTY('ServerName')),
    CONVERT(nvarchar(256), SERVERPROPERTY('MachineName')),
    CONVERT(nvarchar(256), SERVERPROPERTY('InstanceName')),
    DB_ID(@productionName);
```

`@productionName` is parameterized as `Personnel` (line 122).

Failure handling:

- No row: throw, no database created (`lines 124–127`). The message says no database was created; on cleanup the same helper runs before drop, so a failed identity read refuses drop.
- Null `@@SERVERNAME` or `MachineName`: `AssertServerIdentity` throws (`SqlFixtureSafety.cs` lines 327–330).
- Null `ServerName` is allowed if `@@SERVERNAME` matches the expected identity (`matchesProperty` requires a non-empty property, lines 335–337).
- Null `InstanceName` is allowed and skips the instance comparison (`lines 354–364`). Default instances commonly return null here.

Matching (`AssertServerIdentity` lines 319–365):

- Expected identity is trimmed and uppercased by `NormalizeIdentity` (lines 290–303), which also strips `tcp:` / `lpc:` prefixes.
- Expected identity must equal normalized `@@SERVERNAME` **or** `SERVERPROPERTY('ServerName')`.
- Machine check (lines 343–352) throws only when actual machine differs from both the expected machine part and the server-name machine part **and** neither actual nor expected machine is an allowlisted local host. If the operator supplies expected identity `localhost` and that string matches `@@SERVERNAME` or `ServerName`, the machine mismatch is ignored because `expectedMachine` is allowlisted.
- Instance check runs only when `InstanceName` is non-empty **and** the expected identity contains `\instance`. An expected identity without an instance does not reject a named-instance `InstanceName`.

Cleanup additionally stores `BuildServerFingerprint` (lines 305–317) of the four identity fields and requires an exact fingerprint match (`AssertServerFingerprint` lines 367–375; `DisposeAsync` lines 87–88). A changed `@@SERVERNAME`, machine, or instance refuses drop.

SPOOF / alias notes:

- `@@SERVERNAME` can be rewritten by a sysadmin. The loopback allowlist is the primary remote-host control; identity matching is a second check against an operator-supplied string.
- Identity does not parse port or protocol from the data source. The operator is expected to supply `@@SERVERNAME` / `ServerName`, not the connection host.
- `ValidateExpectedServerIdentity` (lines 212–218) only requires trimmed length ≥ 2.

`SqlFixtureSafetyTests.ServerIdentity_MatchAndMismatch_AreDistinguished` (lines 141–151) covers match, mismatch, empty machine name, and fingerprint change. It does not cover the machine-check short-circuit or a null identity row.

### 3.5 Unique database naming and collision handling

`CreateUniqueDatabaseName` (`SqlFixtureSafety.cs` lines 88–93): prefix + `Guid.NewGuid().ToString("N").ToUpperInvariant()`.

| Prefix | Total length | SQL identifier limit |
| --- | --- | --- |
| `HR_TEST_` (8) + 32 hex | 40 | 128 |
| `HR_DI_LIFETIME_` (16) + 32 hex | 48 | 128 |

The regex alphabet is `[0-9A-F]` only, so the name cannot contain `]`, quotes, spaces, or punctuation. `QuoteValidatedDatabaseName` then wraps the validated name in `[...]`.

Collision: `DatabaseExistsAsync` (`DisposableSqlCatalog.cs` lines 145–154) runs parameterized `SELECT DB_ID(@name)`. `AssertNoCollision` (`SqlFixtureSafety.cs` lines 113–120) throws `Generated test database name already exists; creation aborted without drop or reuse.` `InitializeAsync` performs this check **before** `CREATE DATABASE` (lines 50–54). An existing generated name is not dropped and not reused. `_createdByThisFixture` is set only after `CREATE DATABASE` succeeds (line 55), so a collision abort leaves cleanup as a no-op.

GUID version-4 entropy makes accidental collision negligible. The existence check is the fail-closed backstop.

### 3.6 Ownership marker

Creation (`WriteOwnershipMarkerAsync`, `DisposableSqlCatalog.cs` lines 156–184):

1. Requires `_createdByThisFixture` and a validated database name.
2. Opens the **test** catalog and asserts the open catalog equals the generated name.
3. `CREATE TABLE dbo.{_markerTable}` with `FixtureInstanceId uniqueidentifier PRIMARY KEY`, `DatabaseName nvarchar(128)`, `CreatedAtUtc datetime2`.
4. Parameterized insert of `_fixtureInstanceId` and `_databaseName`.
5. Sets `_ownershipMarkerWritten = true` only after the insert succeeds.

`_markerTable` is constructor-allowlisted to `__HR_TEST_SQL_OWNER` or `__HR_DI_LIFETIME_OWNER` (lines 26–28). Table-name interpolation therefore cannot receive attacker-controlled SQL. Marker values are parameterized.

Read (`AssertOwnershipMarkerAsync` lines 186–218): `SELECT FixtureInstanceId, DatabaseName FROM dbo.{marker}` and count every row. `AssertOwnershipMarker` (`SqlFixtureSafety.cs` lines 398–415) requires exactly one row, a non-null GUID, a non-empty name, matching instance GUID, and ordinal equality of the stored database name to the name this fixture created.

Could a marker authorize deletion of another database?

- Cleanup drops `_databaseName`, the name this instance created, not a name read from the marker (`DisposeAsync` lines 96–100).
- A marker whose `DatabaseName` differs from `_databaseName` refuses drop.
- A copied or restored database carries the original instance GUID. A **new** fixture instance has a different GUID, so it cannot drop the copy. The original instance still drops only its own generated name.
- Token reuse across fixture instances does not occur: `_fixtureInstanceId = Guid.NewGuid()` per `DisposableSqlCatalog` (line 14).
- Marker table names cannot be injected.
- Partial init after `CREATE DATABASE` and before a successful marker write leaves `_ownershipMarkerWritten == false`. `AssertCleanupTarget` (lines 377–387) then throws and refuses drop.

Race notes: unique names plus the pre-create `DB_ID` check make two fixtures creating the same name vanishingly unlikely. If `CREATE DATABASE` loses a race, the statement fails, `_createdByThisFixture` stays false, and cleanup does not drop the winner’s database.

### 3.7 Cleanup behavior on initialization failure at every stage

Shared engine: `DisposableSqlCatalog`. Both fixtures call `_catalog.DisposeAsync()` from their initialize catch paths (`SqlServerFixture.cs` lines 65–75; `DiLifetimeSqlFixture.cs` lines 147–157).

| Stage | State | Cleanup behavior |
| --- | --- | --- |
| (a) Before create | `_createdByThisFixture == false` | `DisposeAsync` returns immediately (lines 65–66). No database is changed. |
| (b) During create | `CREATE DATABASE` throws | Flag still false. Same no-op cleanup. If create succeeded on the server but the client saw failure, the unique catalog can remain; cleanup will not drop it because the flag was never set. |
| (c) After create / before marker write | `_createdByThisFixture == true`, `_ownershipMarkerWritten == false` | `AssertCleanupTarget` throws. Drop refused. Leftover unique catalog remains (I-3). |
| (d) During schema script execution | Marker already written (`InitializeAsync` lines 58–59) | Catch-path `DisposeAsync` re-checks identity, fingerprint, and marker, then drops the owned name if proof succeeds. If schema apply damaged the marker table, drop is refused. |
| (e) During test execution | Catalog owned and marked | xUnit collection `DisposeAsync` drops the owned catalog on orderly teardown. |
| (f) During teardown / `DisposeAsync` | Identity incomplete, fingerprint changed, marker missing/mismatched, or leftover `DB_ID` after drop | Throw. Fail-closed. `Personnel` is never the drop target. |
| (g) Abrupt testhost termination | Process kill, crash, power loss | xUnit does not run `DisposeAsync`. Leftover unique catalogs can remain (D-2). The leftover name is never `Personnel`. |

`DiLifetimeSqlFixture.DisposeAsync` (lines 165–183) always attempts catalog dispose, then clears temp storage and detaches the static helper in `finally`. `SqlServerFixture.DisposeAsync` (line 83) delegates to the catalog.

If create-without-marker cleanup throws, the initialize catch wraps both errors and rethrows. Tests fail loudly after opt-in.

### 3.8 SQL batch filtering and `DbScript.sql`

Splitter: `SplitSqlBatches` (`SqlFixtureSafety.cs` lines 417–445) walks the script, copies comments and `'...'` strings (including `''` escapes) without treating inner `GO` as a separator (`TrySkipCommentOrString` lines 721–787), and recognizes `GO` / `GO n` only at line start, case-insensitive, with optional trailing whitespace (`IsGoBatchSeparator` lines 789–823). `GO -- comment` is not a separator because the rest of the line is not whitespace. `GO 2` is treated as one separator; the batch is not repeated. Current `DbScript.sql` uses 873 plain `GO` lines and no `GO n`.

Skip: `ShouldSkipSchemaBatch` (lines 447–457) strips comments and strings, then skips:

- standalone `USE [master]` / `USE master` / `USE [Personnel]` / `USE Personnel` / `USE "Personnel"`
- standalone `CREATE`/`ALTER`/`DROP DATABASE` batches that do not also contain `CREATE TABLE`, `INSERT`, `ALTER TABLE`, `CREATE SCHEMA`, `CREATE VIEW`, or `CREATE PROC`
- full-text / vardecimal / `QUERY_STORE` / `FULLTEXTSERVICEPROPERTY` setup batches
- operational seed batches matching `INSERT [dbo].[Table]` or `SET IDENTITY_INSERT [dbo].[Table]` for `AppUser`, `UserRole`, `Employee`, `EmployeeSupplement`, `EmployeeSelfAssessment`, `Department`, `Document`, `PersonFile`, `AssessmentAttempt`, `AssessmentAnswer`, `AssessmentAssignment` (lines 46–59, 861–873)

Reject: `AssertSchemaBatchIsSafe` (lines 459–473) throws if the remaining batch contains database-level mutation, `USE`, unsafe dynamic SQL, or a production catalog reference.

Scanner coverage versus the requested cases:

| Case | Behavior |
| --- | --- |
| Quoted/unquoted `Personnel` 2/3/4-part names, `[]`, `""` | `ContainsProductionCatalogReference` tokenizes identifiers and flags `Personnel` when the next or previous significant character is `.`, or when preceded by `USE` / `CREATE\|ALTER\|DROP DATABASE` (lines 910–936, 938–1010). Tests cover `Personnel.dbo.Employee`, `[Personnel].[dbo].[Employee]`, `"Personnel".dbo.Employee`, `Personnel..Employee`, `[personnel]..[Employee]`, `mixed.Personnel.dbo.Employee`, `[sqlhost].[Personnel].[dbo].[Employee]` (`SqlFixtureSafetyTests.cs` lines 114–128). |
| `PersonnelCode` | Not equal to `Personnel`; allowed (`SqlFixtureSafetyTests.cs` lines 130–138). |
| 1-part `FROM Personnel` | Not flagged unless adjacent to `.` or a `USE`/`DATABASE` keyword. In T-SQL that is a table/name in the current catalog, not a catalog switch. `USE Personnel` is rejected separately. |
| `--` comments and `/* */` comments | Stripped before catalog/mutation scans. SQL Server does not nest `/* */`; the stripper also closes at the first `*/`. |
| `'...'`, `N'...'`, `''` | Strings are stripped for catalog scans. `N` remains; the quoted body is removed. |
| `EXEC` / `EXECUTE` / `sp_executesql` | `sp_executesql` rejected. `EXEC(` / `EXEC @` / `EXEC '` / `EXEC N'` rejected. Any other `EXEC` must be `sys.sp_addextendedproperty` (lines 882–909). `EXEC sp_sqlexec '...'` is rejected because it is not allowlisted. |
| `OPENROWSET` / `OPENDATASOURCE` / `OPENQUERY` | Not detected (I-4 residual). Absent from current `DbScript.sql`. |
| `CREATE`/`ALTER`/`DROP DATABASE`, `USE`, `SINGLE_USER` | Rejected in surviving batches. |
| `RESTORE` / `BACKUP` / `sp_detach_db` / `sp_attach_db` | Not detected (I-4 residual). Absent from current `DbScript.sql`. |
| `GO` case, whitespace, comments on the GO line | Case-insensitive; leading whitespace allowed; comments after `GO` prevent splitting. |

Offline simulation of current `DbScript.sql` against these predicates: **873** batches, **52** skipped, **821** executed, **0** rejected. Surviving inserts are lookup/catalog tables only. Operational tables listed above are not applied. `AppUser` insert at script line 1595 is skipped, which preserves `AuthFlowTests.CreateInitialAdminAsync` (`AuthService.cs` lines 40–41 require an empty `AppUser` table). Lookup seeds required by `LookupSeedTests` remain: `Gender` ids 1/2, and the other closed lookups. `CooperationType` id 1 `تمام‌وقت` and `InsuranceType` `تامین اجتماعی` remain for dashboard/employee creates.

`DbScript.sql` `Personnel` catalog statements that are skipped rather than executed include line 1 `USE [master]`, line 4 `CREATE DATABASE [Personnel]`, lines 12–85 `ALTER DATABASE [Personnel] ...`, line 16 `EXEC [Personnel].[dbo].[sp_fulltext_database]`, line 81 `EXEC sys.sp_db_vardecimal_storage_format N'Personnel'`, line 87 `USE [Personnel]`, line 3714 `USE [master]`, and line 3716 `ALTER DATABASE [Personnel] SET READ_WRITE`. Surviving `Personnel` text is `PersonnelCode` column/constraint/extended-property text.

`self-sliders` assessment is inserted (`DbScript.sql` line 1602) with no `AssessmentLevel` rows for that assessment. `SeedSelfAssessmentLevelsAsync` (`DisposableSqlCatalog.cs` lines 244–268) inserts four levels when the assessment exists and has no levels. That seed was not executed in this review.

`CurrentDbScript_HasNoSurvivingUnsafeBatches` (`SqlFixtureSafetyTests.cs` lines 234–249) encodes the same current-script claim. This review independently simulated the checker; it did not run the xUnit fact.

### 3.9 xUnit fixture lifetime and parallel collection isolation

Legacy SQL suite:

- `[CollectionDefinition("AuthSession")]` + `ICollectionFixture<SqlServerFixture>` (`EmployeeDepartmentFlowTests.cs` lines 201–202).
- `SqlServerFixture` implements `IAsyncLifetime` (`SqlServerFixture.cs` line 8).
- Consumers include `AssignmentTests`, `AuthFlowTests`, `DashboardFlowTests`, `DepartmentRulesTests`, `DirectManagerTests`, `EmployeeDeleteTests`, `EmployeeDepartmentFlowTests`, `EmployeeFileFlowTests`, `EmployeeFormFieldFlowTests`, `InterviewTests`, `LeaveFlowTests`, `LookupSeedTests`, and `PhotoSelfAssessmentUpdateTests`.

DI lifetime SQL suite:

- `[CollectionDefinition("DiLifetimeSql")]` + `ICollectionFixture<DiLifetimeSqlFixture>` (`DiLifetimeSqlFixture.cs` lines 89–90).
- `DiLifetimeSqlServerTests` is `[Collection("DiLifetimeSql")]` (line 14). Parent `b601c84` still placed those tests on `AuthSession` and used ProcessExit cleanup.
- ProcessExit registration from the parent fixture is gone.

xUnit runs tests inside one collection sequentially and may run different collections in parallel. `AuthSession` and `DiLifetimeSql` therefore receive separate catalogs (`HR_TEST_*` versus `HR_DI_LIFETIME_*`) if both opt-ins are set. Sequential tests inside `AuthSession` share one disposable catalog. Most mutating tests use unique national codes / personnel codes. `EmployeeDepartmentFlowTests.cs` line 191 still uses personnel code `P100`; that is unique within one collection run if no earlier test inserts `P100`.

Static/shared state:

- `DiLifetimeSql._fixture` is attached by the collection fixture (`DiLifetimeSqlFixture.cs` lines 16–22, 108).
- `DiLifetimeSql.UseTempStorage` sets process-wide `FileStorageService` environment state for the lifetime of the DI SQL collection (lines 58–63, 140).
- Many `AuthSession` SQL tests also set and clear the same file-storage environment variable.
- `DashboardFlowTests.MaterializedSnapshot_StaysReadable_AfterTheOwningContextIsDisposed` sets process-wide `PERSONNEL_CONNECTION` to `_sql.PersonnelConnection` (`DashboardTests.cs` lines 196–197, 238).

Those process-wide variables can race if `AuthSession` and `DiLifetimeSql` run in parallel (N-1). Database catalogs remain distinct. Offline DI tests such as `DiLifetimeNestedOperationTests` and `DiLifetimeConcurrencyTests` have no collection attribute and use `DiLifetimeSupport.DummySql` (`Server=127.0.0.1,1;Database=unused`).

`HR.Tests.csproj` has no `xunit.runner.json` and does not disable collection parallelization.

### 3.10 Static scan of `HR.Tests` connection strings and destructive SQL

Read-only `git grep` across `ade90e9d:HR.Tests` is summarized below.

Connection strings:

| Occurrence | Role |
| --- | --- |
| `HR_TEST_SQL` / `HR_DI_LIFETIME_SQL` | Operator-supplied; validated before connect |
| `BuildMasterConnection` / `BuildTestConnection` | Force `master` or the generated disposable catalog |
| `_sql.PersonnelConnection` | Fixture-published disposable string; property name retained |
| `DiLifetimeSupport.DummySql` | Closed unused endpoint `127.0.0.1,1` / `Database=unused` |
| Safety-test strings with `Database=Personnel` | Negative rejection cases |
| `DashboardTests` `PERSONNEL_CONNECTION` | Temporarily points parameterless dashboard/completeness constructors at the disposable catalog |

Destructive SQL:

| Occurrence | Role |
| --- | --- |
| `DisposableSqlCatalog` create/alter/drop of quoted validated names | Only runtime DDL |
| Safety regexes and negative tests | Detectors / samples |
| ADO.NET `ExecuteAsync` / `ExecuteNonQueryAsync` | Client method names |

No remaining fixture path issues `DROP DATABASE Personnel`, `CREATE DATABASE Personnel`, or `ALTER DATABASE Personnel`.

### 3.11 Reassessment of prior Important findings I-1 through I-12

| ID | Prior finding | Status | Evidence |
| --- | --- | --- | --- |
| I-1 | Rewritten fixture did not enforce loopback, LocalDB, port, instance, or machine identity | **PARTIALLY RESOLVED** | `ValidateLocalDataSource` now rejects remote hosts before connect (`SqlFixtureSafety.cs` lines 155–210). Identity now reads machine and instance and stores a cleanup fingerprint (`DisposableSqlCatalog.cs` lines 114–142; `SqlFixtureSafety.cs` lines 305–375). Residual: `Failover Partner` is unchecked; machine mismatch is ignored when the expected machine part is an allowlisted local host (`AssertServerIdentity` lines 343–352). |
| I-2 | DI fixture cleanup was ProcessExit-based, not xUnit-owned | **PARTIALLY RESOLVED** | `DiLifetimeSqlCollection : ICollectionFixture<DiLifetimeSqlFixture>` (`DiLifetimeSqlFixture.cs` lines 89–90). ProcessExit handler removed. Orderly teardown now calls `DisposeAsync`. Crash leftovers remain D-2. |
| I-3 | Create-without-marker leaves an isolated database and refuses drop | **STILL OPEN** | `AssertCleanupTarget` still requires `ownershipMarkerWritten` (`SqlFixtureSafety.cs` lines 384–387). `WriteOwnershipMarkerAsync` sets the flag only after insert (`DisposableSqlCatalog.cs` line 183). Behavior is fail-closed and never targets `Personnel`. |
| I-4 | Schema filters missed unquoted `Personnel.dbo`, `DROP DATABASE`, and dynamic SQL | **PARTIALLY RESOLVED** | Shared scanner now detects unquoted/quoted 2/3/4-part `Personnel`, `DROP DATABASE`, `USE`, and common dynamic SQL (`SqlFixtureSafety.cs` lines 459–473, 875–936). Current script simulates 0 surviving unsafe batches. Residual: not a full parser; `RESTORE`/`BACKUP`/`sp_detach_db`/`OPENROWSET`/`OPENDATASOURCE` are unchecked; `GO n` is approximated. |
| I-5 | Most offline lifetime tests prove disposal after HierarchyId failure | **STILL OPEN** | `DiLifetimeSupport.DummySql` remains `Server=127.0.0.1,1;Database=unused`. Successful persistence still lives in the 10 unexecuted DI SQL tests. |
| I-6 | Offline cross-service create/hard-delete tests do not reach document or assessment collaborators | **STILL OPEN** | `DiLifetimeCrossServiceTests` remain offline HierarchyId-path tests. Shared-transaction proof is still in unexecuted `DiLifetimeSqlServerTests.Create_SharesOneContextAndOneTransaction_WithDocumentLinkAndAssessmentServices`. |
| I-7 | Nested AsyncLocal coverage is EmployeeService-only; UI factory routing had no runtime test on the old test branch | **PARTIALLY RESOLVED** | This tree now contains `efce122` `UiCreationSiteAuditTests` and `DiFinalizationFactoryLifetimeTests`. Nested `DepartmentService.CreateAsync` → `ExistsTitleAsync` is still outside the lifetime suite. |
| I-8 | `UiCreationSiteAuditTests` is a source scan with a narrow root set | **STILL OPEN** | Roots remain `HR/Pages`, `HR/Controls`, `HR/App.xaml.cs`, `HR/Composition` (`UiCreationSiteAuditTests.cs` lines 10–16). `ProfileCompletenessOwnedContext_IsDisposedWithTheReader` still constructs the parameterless reader (lines 123–129). |
| I-9 | Hardening and lifetime tests were unmerged siblings | **RESOLVED** | `b601c84` parent is `efce122`. `ade90e9d` production files match `efce122`. Lifetime tests, rewritten fixtures, Morgan factory routing, and `UiCreationSiteAuditTests` coexist on the target commit. |
| I-10 | Fixture safety tests did not exercise identity, loopback, drop guards, or a tautological name-message oracle | **PARTIALLY RESOLVED** | New `SqlFixtureSafetyTests` cover allowlist, remote rejection, identity match/mismatch, ownership marker, collision, dynamic SQL, and current-script simulation. `InvalidOrProductionDatabaseNames_AreRejected` still asserts the prefix text (`DiLifetimeSqlFixtureSafetyTests.cs` line 30) and now also asserts `Personnel` is rejected (line 31). No live `InitializeAsync`/`DisposeAsync` test exists. |
| I-11 | Parameterless / null-context constructors still open `Personnel` through `PersonnelConnection.Resolve()` | **STILL OPEN** | `PersonnelConnection.Fallback` is still `Server=.;Database=Personnel;...` (`PersonnelConnection.cs` lines 11–12). Parameterless constructors remain on `DepartmentService`, `EmployeeService`, `AssessmentService`, `InterviewService`, `ProfileCompletenessReader`, `AuthService`, `DashboardService`, `GeoService`, `LeaveService`, `LookupService`, and `PersonnelDbContext`. Production UI on this tree still has no caller of those constructors. `ade90e9d` changed only `HR.Tests/`. |
| I-12 | Tautological SQL success assertion and process-wide shared catalog | **PARTIALLY RESOLVED** | `SuccessfulIndependentReads_UseAndDisposeSeparateContexts` now creates a unique employee and asserts both reads contain that id (`DiLifetimeSqlServerTests.cs` lines 26–39). The collection still shares one catalog for the process. Sequential contamination is reduced by unique codes, not eliminated. |

### 3.12 New regressions introduced by `ade90e9d`

No production regression: `HR/` and `HR.Core/` are unchanged from `efce122`.

Fixture/test observations:

- Legacy collection tests still compile against `SqlServerFixture.PersonnelConnection`. The catalog behind that property is now `HR_TEST_*`.
- Schema application now uses `DbScript.sql` instead of missing `LastPersonnel.sql`. Lookup seeds required by `LookupSeedTests` survive the skip list. Operational `AppUser` seeds are skipped, which `AuthFlowTests` requires.
- `DiLifetimeSqlServerTests` moved from `AuthSession` to `DiLifetimeSql`, which isolates DI SQL lifetime from the legacy collection fixture.
- Opted-in unsafe configuration now throws. Offline `AuthSession` tests that share the collection fixture will fail, rather than skip, if someone sets a wrong opt-in or remote host. That is the intended fail-loudly split.
- Compatibility with `efce122`: production API is unchanged. Lifetime tests already present on `b601c84` continue to call the factory constructors that `efce122` provides.

Potential live-run issues that are not proven here: schema apply of 821 batches, self-assessment level seed, owned drop, and the 26 SQL tests. Those are validation gaps (D-1), not demonstrated code regressions.

N-1 is a new isolation concern created by putting two SQL collections on process-wide environment variables while xUnit may run collections in parallel.

### 3.13 Special attention items

| Item | Class | Exploitability and impact |
| --- | --- | --- |
| T-SQL scanner is not a full parser | **IMPORTANT** (I-4 residual) | Current `DbScript.sql` simulates clean, so present-script exploitability is low. A future script could hide `RESTORE`, `OPENROWSET`, or unusual catalog switches. Impact of a miss is bounded by the already-open disposable catalog and by `USE` rejection, but a missed `RESTORE DATABASE Personnel` could create `Personnel` on the test instance. |
| Abrupt testhost termination may leave disposable databases | **DEFERRED** (D-2) | xUnit cannot run `DisposeAsync` after kill. Leftover names keep `HR_TEST_` / `HR_DI_LIFETIME_` prefixes. `Personnel` is never the leftover target. Manual cleanup on the disposable instance is required. |
| 26 SQL tests remain unexecuted | **DEFERRED** (D-1) | 16 legacy collection facts + 10 DI lifetime SQL facts skip unless the corresponding opt-in is set. This review was forbidden from executing SQL. Live create/schema/drop and successful persistence remain unproven. |
| Parameterless production constructors retain `Personnel` fallback | **IMPORTANT** (I-11) | `new PersonnelDbContext()` → `PersonnelConnection.Resolve()` → `Database=Personnel` when `PERSONNEL_CONNECTION` and appsettings are absent. No current `HR/` UI caller was found. A future parameterless construction would target production `Personnel`. `ade90e9d` did not change this production path. |

---

## 4. Open finding catalog

### BLOCKER

None on `ade90e9d`.

### IMPORTANT

**I-1. Local allowlist and identity still have residual bypasses.**  
`ValidateConfiguredConnection` (`SqlFixtureSafety.cs` lines 122–153) checks `DataSource`, `AttachDBFilename`, and catalog. It does not check `FailoverPartner`. `BuildMasterConnection` preserves unspecified builder keys. Separately, `AssertServerIdentity` lines 343–352 skip a machine mismatch when the expected machine part is `localhost`, `127.0.0.1`, `::1`, `(local)`, or `.`. Remote `DataSource` values remain rejected. Impact: a failover string could reach a non-allowlisted server; `Personnel` drop is still blocked by the existence probe and unique-name gates.

**I-3. Create-without-marker refuses drop and leaves a unique catalog.**  
`DisposableSqlCatalog.InitializeAsync` sets `_createdByThisFixture` at line 55 and writes the marker at line 58. If marker write fails, `DisposeAsync` → `AssertCleanupTarget` throws. The leftover catalog is isolated from `Personnel` and needs manual cleanup on the test instance.

**I-4. Schema safety remains a scanner, not a parser.**  
See section 3.8. Current-script simulation found 0 surviving unsafe batches. Unchecked constructs include `RESTORE`, `BACKUP`, `sp_detach_db`, `OPENROWSET`, and `OPENDATASOURCE`. `GO n` is consumed as a single separator.

**I-5. Offline lifetime tests still prove disposal mainly on the HierarchyId failure path.**  
`DiLifetimeSupport.DummySql` is a closed endpoint. Successful reads and writes remain in unexecuted SQL tests.

**I-6. Offline cross-service tests still do not reach document/assessment collaborators.**  
Shared-context and rollback claims still depend on unexecuted SQL tests.

**I-7. Nested factory coverage is still EmployeeService-heavy.**  
UI creation-site audit tests now exist on this tree. Department/assessment/interview nested `AsyncLocal` reuse is still not in the lifetime suite.

**I-8. UI creation-site audit remains a narrow source scan.**  
`UiCreationSiteAuditTests.cs` lines 10–16. Parameterless reader construction remains in the owned-context fact at lines 123–129.

**I-10. Safety tests still do not run live fixture initialize/dispose.**  
Offline coverage improved. Live ownership, identity query failure, and drop confirmation remain unexecuted.

**I-11. Parameterless production constructors still fall back to `Personnel`.**  
`HR.Core/Data/PersonnelConnection.cs` lines 11–12. Latent production bypass; unchanged by this remediation.

**I-12. SQL collections still share one catalog for the process.**  
The tautological `Count >= 0` success assertion is gone. Sequential tests can still see rows created by earlier tests in the same collection.

**N-1. Parallel SQL collections share process-wide environment variables.**  
`DiLifetimeSql.UseTempStorage` (`DiLifetimeSqlFixture.cs` lines 58–63, 140) and many `AuthSession` tests set `FileStorageService`’s environment variable. `DashboardTests.cs` lines 196–197 set `PERSONNEL_CONNECTION`. xUnit may run `AuthSession` and `DiLifetimeSql` in parallel. Catalogs stay distinct; file-storage and fallback connection state can race.

### DEFERRED

**D-1. 26 SQL tests and live fixture initialize/dispose were not executed.**  
Legacy skip count 16 (`Skip.IfNot(_sql.IsAvailable, ...)`). DI SQL skip count 10 (`RequireConnectionAsync`). This review opened no SQL connection.

**D-2. Abrupt testhost termination cannot guarantee drop.**  
Documented in `DisposableSqlCatalog.cs` lines 8–9 and `DiLifetimeSqlFixture.cs` lines 10–11. Leftover catalogs keep the unique prefix.

**D-3. Historical destructive commit `8c99691` remains on `origin/di/lifetime-tests-001`.**  
It is not on `ade90e9d`. Operators must not check out or execute that branch against any server that can contain `Personnel`.

**D-4. `GO n` and comment-on-GO-line cases are approximated.**  
Current `DbScript.sql` uses plain `GO` lines only. `SqlFixtureSafetyTests.GoSplitter_IgnoresGoInsideCommentsAndStrings` covers string/comment `GO` and `GO 2` splitting, not SQL Server’s repeat semantics.

---

## 5. Conditions for any later live SQL run

A later authorized validation can execute SQL tests only if all of the following hold:

1. The tree under test is `ade90e9d` or a successor that still contains `SqlFixtureSafety` / `DisposableSqlCatalog`, not `8c99691` and not parent `b601c84` `SqlServerFixture`.
2. The instance is local/loopback or LocalDB, allowlisted, and contains no `Personnel` database.
3. Operators set the dedicated opt-in token, connection string, and expected `@@SERVERNAME` / `ServerName`. `HR_TEST_SQL` alone must remain insufficient.
4. `Failover Partner` is absent from the connection string until the allowlist checks that key.
5. After the run, no `HR_TEST_*` or `HR_DI_LIFETIME_*` catalog remains; crash leftovers are dropped manually by unique name.
6. Parameterless production constructors are not used to reach the test catalog except in the existing `DashboardTests` override that sets `PERSONNEL_CONNECTION` to the fixture string.

---

## 6. Evidence index

Target implementation `ade90e9d`:

- `HR.Tests/SqlFixtureSafety.cs`
- `HR.Tests/DisposableSqlCatalog.cs`
- `HR.Tests/SqlServerFixture.cs`
- `HR.Tests/DiLifetimeSqlFixture.cs`
- `HR.Tests/SqlFixtureSafetyTests.cs`
- `HR.Tests/DiLifetimeSqlFixtureSafetyTests.cs`
- `HR.Tests/DiLifetimeSqlServerTests.cs`
- `HR.Tests/AuthFlowTests.cs`
- `HR.Tests/LookupSeedTests.cs`
- `HR.Tests/DashboardTests.cs`
- `HR.Tests/EmployeeDepartmentFlowTests.cs`
- `HR.Tests/UiCreationSiteAuditTests.cs`
- `HR/DB/DbScript.sql`
- `HR.Core/Data/PersonnelConnection.cs`
- `HR.Core/Services/Auth/AuthService.cs`

Parent / historical:

- `b601c84:HR.Tests/SqlServerFixture.cs` (destructive `Personnel` drop)
- `b601c84:HR.Tests/DiLifetimeSqlFixture.cs` (ProcessExit cleanup, no loopback allowlist)
- `8c99691:HR.Tests/DiLifetimeSqlFixture.cs` (destructive `Personnel` drop)
- `93afb5b:docs/di-grok-c-review-001/DI-INDEPENDENT-REVIEW.md`

---

## 7. Review attestation

- No production or test source was modified.
- No SQL connection was opened.
- No LocalDB instance was created or contacted.
- No SQL script or migration was executed.
- `Personnel` was not accessed.
- No pull request was created.
- No merge was performed.
- The only intended repository change from this review is this document.
