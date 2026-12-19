# DI independent review — TASK-GROK-C-DI-INDEPENDENT-REVIEW-001

| Field | Value |
| --- | --- |
| Repository | `https://github.com/shadowbootloader/HR` |
| Review type | Independent, objective, read-only engineering review |
| Hardened implementation | `efce1222099447df2d2efaa723c230e63fc041a8` |
| Hardened parent | `2f031841853162b4e13c39d3e7db4cbcbf66ee60` |
| Test and fixture implementation | `413bb9ad54e50e6442de7f7c9f4d2e085eb9e448` (`origin/di/lifetime-tests-002`) |
| Original test predecessor | `8c99691169a901b6937b412043aa31afba1832d1` (`origin/di/lifetime-tests-001`) |
| Review branch | `docs/di-grok-c-review-001` based exactly on `efce1222099447df2d2efaa723c230e63fc041a8` |
| SQL execution | None. No LocalDB, no migrations, no `Personnel` access. |
| Verdict | **REJECT** |

## Findings summary

| Class | Count | IDs |
| --- | --- | --- |
| BLOCKER | 2 | B-1, B-2 |
| IMPORTANT | 12 | I-1 … I-12 |
| DEFERRED | 8 | D-1 … D-8 |
| **Total** | **22** | |

The hardened UI routing on `efce122` closes Morgan’s four creation-site gaps. The rewritten fixture on `413bb9a` no longer drops `Personnel`. Approval is still blocked because two in-tree SQL fixtures drop and recreate the production catalog `Personnel` whenever `HR_TEST_SQL` is set, and because the predecessor fixture on `8c99691` is one of those destructive paths.

---

## 1. Scope, method, and commit identity

All three target commits and the hardening parent were fetched and inspected with read-only git commands (`git show`, `git diff`, `git ls-tree`, `git cat-file`, `git merge-tree`). Working-tree production and test sources were not modified.

| Commit | Role | Parent | Branch containing it |
| --- | --- | --- | --- |
| `efce1222099447df2d2efaa723c230e63fc041a8` | Hardened UI factory routing | `2f031841853162b4e13c39d3e7db4cbcbf66ee60` | `origin/di/post-implementation-hardening-001` |
| `413bb9ad54e50e6442de7f7c9f4d2e085eb9e448` | Ported lifetime tests + fail-closed fixture | `2f031841853162b4e13c39d3e7db4cbcbf66ee60` | `origin/di/lifetime-tests-002` |
| `8c99691169a901b6937b412043aa31afba1832d1` | Original 35 lifetime tests + destructive fixture | `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` | `origin/di/lifetime-tests-001` |

Merge bases:

- `efce122` ∩ `413bb9a` = `2f031841853162b4e13c39d3e7db4cbcbf66ee60`
- `efce122` ∩ `8c99691` = `e36eeb959af3db81482450ddf21d8c0f1d9a9c55`
- `413bb9a` ∩ `8c99691` = `e36eeb959af3db81482450ddf21d8c0f1d9a9c55`

`413bb9a` and `efce122` are sibling commits on `2f03184`. `git merge-tree --write-tree` of those two commits exited 0 with no conflict markers. `8c99691` and `efce122` also merge-tree cleanly at the text level. Textual merge success does not make the predecessor fixture safe to execute.

This review did not run `dotnet test`, did not open SQL connections, and did not execute schema scripts against a server. Schema-batch analysis used offline decoding of `HR/DB/DbScript.sql` (UTF-16 LE BOM `FF FE`).

---

## 2. Verdict

**REJECT**

Reasons that independently force rejection:

1. **B-1.** `8c99691` `HR.Tests/DiLifetimeSqlFixture.cs` drops and recreates `Personnel` when `HR_TEST_SQL` is set.
2. **B-2.** `HR.Tests/SqlServerFixture.cs` on all three commits still drops and recreates `Personnel` when `HR_TEST_SQL` is set, and it does so before looking for `LastPersonnel.sql`, which is absent from the tree.

The rewritten fixture on `413bb9a` is a material safety improvement and is the only DI lifetime SQL path that can be considered for a later authorized run. That later run still requires the IMPORTANT fixture and isolation conditions in section 8. The hardened implementation on `efce122` can be re-reviewed after the test branch is merged onto it and the destructive fixtures are removed or rewritten.

---

## 3. A. SQL fixture safety

### 3.1 Predecessor fixture on `8c99691` — destructive `Personnel` lifecycle

`HR.Tests/DiLifetimeSqlFixture.cs` at `8c99691` is a static initializer, not an isolated database factory.

Evidence:

- Lines 69–73: SQL tests opt in solely through `HR_TEST_SQL`. Missing value skips. There is no dedicated opt-in token, no server-identity variable, and no fail-closed distinction between “offline skip” and “unsafe configuration”.
- Lines 77–78: the configured string is rewritten to `InitialCatalog = "master"`. The original catalog is discarded. A connection string whose catalog is `Personnel` still proceeds.
- Lines 81–88: after opening `master`, the fixture executes:

```sql
IF DB_ID(N'Personnel') IS NOT NULL
BEGIN
    ALTER DATABASE Personnel SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
    DROP DATABASE Personnel;
END
CREATE DATABASE Personnel;
```

- Lines 90–97: `HR/DB/DbScript.sql` is split on `^\s*GO\s*$` and applied on the **master** connection. `ShouldSkip` (lines 145–153) skips `CREATE DATABASE`, `ALTER DATABASE`, full-text, vardecimal, and `QUERY_STORE` batches. It does **not** skip `USE [master]` or `USE [Personnel]`. Schema application therefore depends on the script’s `USE [Personnel]` batch (`DbScript.sql` line 87) to leave `master` and enter `Personnel`.
- Lines 99–103: the test connection catalog is forced to `Personnel`.
- Lines 118–134: seed SQL begins with `USE [Personnel];` on the same master connection.
- Lines 106–110: any exception, including a failure after `DROP DATABASE Personnel`, is converted into a skip reason. Tests skip; the production catalog may already be gone.
- There is no `DisposeAsync`, no ownership marker, and no unique database name. The fixture never drops the recreated `Personnel` database.

`Personnel` is the create, drop, alter, schema, seed, and test target. Case is the unquoted identifier `Personnel`. Bracket escaping is unused. Connection-string catalog overrides are ignored after the master rewrite.

This predecessor must not be executed.

### 3.2 Rewritten fixture on `413bb9a` — isolated fail-closed design

`HR.Tests/DiLifetimeSqlFixture.cs` at `413bb9a` replaces the predecessor. The public entry point is `DiLifetimeSql.RequireConnectionAsync` (lines 18–33).

#### Can `Personnel` be a create / drop / alter / test target?

On the rewritten fixture, `Personnel` is rejected at every identifier and catalog gate that the fixture itself controls.

| Gate | Location | Behavior |
| --- | --- | --- |
| Production name constant | `DiLifetimeSqlSafety.ProductionDatabaseName` line 476 | `"Personnel"` |
| Name validation | `ValidateDatabaseName` lines 524–537 | Rejects `Personnel` with `OrdinalIgnoreCase`, plus `master`/`model`/`msdb`/`tempdb`, and requires `^HR_DI_LIFETIME_[0-9A-F]{32}$` |
| Quoting | `QuoteValidatedDatabaseName` lines 539–543 | Validates first, then wraps in `[...]`. The validated alphabet cannot contain `]` |
| Configured catalog | `ValidateConfiguredConnection` lines 570–576 and `AssertNotProductionCatalog` lines 708–715 | `Database=Personnel` / `Initial Catalog=Personnel` rejected case-insensitively before connect |
| Master / test builders | `BuildMasterConnection` lines 588–597, `BuildTestConnection` lines 599–610 | Force `master` or the generated name; re-check production catalog |
| Open connection | `AssertOpenCatalog` lines 619–635, `ExecuteAsync` lines 425–431 | Abort if `connection.Database` is `Personnel` |
| Isolation probe | `AssertIsolatedServerAsync` lines 265–289 | `DB_ID(N'Personnel')` must be null; the probe does not open `Personnel` |
| Schema skip | `ShouldSkipSchemaBatch` lines 681–692 | Skips `CREATE DATABASE`, `ALTER DATABASE`, and standalone `USE [master]` / `USE [Personnel]` |
| Schema reject | `AssertSchemaBatchIsSafe` lines 694–706 | Throws if a remaining batch still matches `USE [Personnel]`, `[Personnel].`, `CREATE DATABASE`, `ALTER DATABASE`, or `USE master`/`USE Personnel` |
| Cleanup | `AssertCleanupTarget` lines 660–679 plus `DisposeAsync` lines 209–257 | Drop/alter only the generated owned name |

Create/drop/alter statements that the fixture itself issues:

- `CREATE DATABASE ` + quoted validated name (`InitializeAsync` line 177)
- `ALTER DATABASE ` + quoted validated name + ` SET SINGLE_USER WITH ROLLBACK IMMEDIATE` (`DisposeAsync` line 245)
- `DROP DATABASE ` + quoted validated name (`DisposeAsync` line 246)

Those statements cannot legally receive the identifier `Personnel` unless `ValidateDatabaseName` is bypassed. Bracket quoting is applied only after the regex gate.

Residual ways a batch could still mention `Personnel` are listed under I-4. Offline simulation of the current `DbScript.sql` against the fixture’s skip/reject functions produced 874 GO-split batches, 41 skipped, 832 executed, 0 rejected. The four executed batches that contain the letters `Personnel` are `PersonnelCode` column/constraint/comment text, not catalog switches.

`USE` statements in the current script:

- Line 1: `USE [master]` — skipped as a standalone batch
- Line 87: `USE [Personnel]` — skipped as a standalone batch; later object batches run on the already-open test catalog
- Line 3714: `USE [master]` — skipped
- Line 3715: `ALTER DATABASE [Personnel] SET READ_WRITE` — skipped by `ALTER DATABASE`

The current script contains no `DROP DATABASE`, no `EXEC(`, and no `sp_executesql`.

#### Server identity validation

Required variable: `HR_DI_LIFETIME_SQL_SERVER_IDENTITY` (line 480). `ValidateExpectedServerIdentity` (lines 579–586) only requires a trimmed length of at least 2.

After connecting to `master`, `AssertIsolatedServerAsync` reads `@@SERVERNAME`, `SERVERPROPERTY('ServerName')`, `SERVERPROPERTY('MachineName')`, and `DB_ID(N'Personnel')` (lines 265–271). `AssertServerIdentity` (lines 637–658) requires a non-empty server name and machine name, then accepts a case-insensitive match of the expected identity against `@@SERVERNAME` **or** `SERVERPROPERTY('ServerName')`.

What is **not** validated (I-1):

- No loopback allowlist (`localhost`, `127.0.0.1`, `::1`, `(local)`, `.`)
- No LocalDB requirement (`(localdb)\...`)
- No denylist of remote hosts
- No comparison of `MachineName` to the expected identity; machine name is presence-checked only
- No parsing of instance name, port, or alias from `DataSource` (`ValidateConfiguredConnection` lines 558–562 only require a non-empty `DataSource`)
- `AttachDbFilename` is rejected (lines 564–568), which is a useful local-file guard, but a remote `Server=prod-sql,1433` string still proceeds if the operator supplies a matching identity and the instance has no database named `Personnel`

The `Personnel`-must-be-absent probe is the strongest remaining production guard. It is read-only. It does not prove the instance is a disposable test server.

#### Explicit opt-in

| Variable | Required value | Missing | Wrong / incomplete |
| --- | --- | --- | --- |
| `HR_DI_LIFETIME_SQL_OPT_IN` | `CREATE_DISPOSABLE_HR_DI_LIFETIME_DATABASE` | `SkipOffline` | `FailClosed` |
| `HR_DI_LIFETIME_SQL` | connection string, catalog empty or `master` | FailClosed if opted in | FailClosed |
| `HR_DI_LIFETIME_SQL_SERVER_IDENTITY` | expected `@@SERVERNAME` / `ServerName` | FailClosed if opted in | FailClosed |

`EvaluateSetup` lines 494–515:

- Whitespace-only opt-in skips, even if a connection string is present (`DiLifetimeSqlFixtureSafetyTests.OfflineRun_WithoutOptIn_SkipsWithoutConnecting` lines 44–54).
- Opt-in value `yes` fails closed (safety test lines 62–65).
- `HR_TEST_SQL` is ignored by this fixture.

`InitializeAsync` lines 140–154: skip returns without connecting; fail-closed throws. `RequireConnectionAsync` lines 21–30: skip uses `Skip.IfNot(false, ...)`; opted-in but not ready throws. Failures after opt-in are not converted into skips. That is the correct fail-closed split.

#### Unique database naming

`CreateUniqueDatabaseName` lines 517–521: `HR_DI_LIFETIME_` + `Guid.NewGuid().ToString("N").ToUpperInvariant()`. Length is 16 + 32 = 48, inside SQL Server’s 128-character identifier limit. The regex forbids punctuation, spaces, and `]`. Collision handling: `DatabaseExistsAsync` (lines 292–301) uses parameterized `DB_ID(@name)`; an existing generated name aborts without reuse or drop (`InitializeAsync` lines 171–175). GUID collision risk is negligible; the existence check is the fail-closed backstop.

#### Cleanup ownership and fail-closed behavior

State tracked on the fixture instance:

- `_createdByThisFixture` set true only after `CREATE DATABASE` succeeds (line 178)
- `_ownershipMarkerWritten` set true only after `dbo.__HR_DI_LIFETIME_OWNER` is created and inserted (lines 303–332)
- `_fixtureInstanceId` is a per-instance GUID (line 119)

`DisposeAsync` lines 209–257:

1. Returns immediately if this fixture did not create the database.
2. Throws, changing nothing, if name, master connection, or expected identity is missing.
3. Re-validates cleanup target, re-opens `master`, re-checks catalog and server identity.
4. If the database is already gone, clears ownership flags and returns.
5. Re-reads the ownership marker on the test catalog; mismatch, missing row, or extra row aborts without drop.
6. `SINGLE_USER WITH ROLLBACK IMMEDIATE` then `DROP DATABASE` on the quoted validated name.
7. Re-checks `DB_ID`; leftover database throws.

Partial failure after `CREATE DATABASE` and before the marker is written leaves `_createdByThisFixture == true` and `_ownershipMarkerWritten == false`. `AssertCleanupTarget` then throws and the isolated `HR_DI_LIFETIME_*` database remains (I-3). The fixture documents this as fail-closed. It never falls back to dropping `Personnel`.

Crash / process-kill behavior is weaker (I-2). `DiLifetimeSqlFixture` implements `IAsyncLifetime`, but no `[CollectionDefinition]` or `IClassFixture<DiLifetimeSqlFixture>` registers it. Tests call the static `DiLifetimeSql.EnsureFixtureAsync` helper. Cleanup is registered only on `AppDomain.CurrentDomain.ProcessExit` (lines 99–114). A killed testhost, a failed ProcessExit handler, or an exception swallowed at lines 108–112 leaves the disposable database on the server.

`DisposeAsync` is also invoked from the initialize catch path (lines 187–201). If cleanup itself throws, the combined error is surfaced.

#### SQL batch filtering and schema application

`ApplySchemaAsync` lines 375–397:

- Reads `HR/DB/DbScript.sql` with BOM detection (`ReadScript` lines 439–450).
- Splits on `Regex.Split(script, @"^\s*GO\s*$", Multiline | IgnoreCase)` — the same naive splitter as the legacy fixture.
- Opens the **test** catalog, asserts the open catalog, skips or safety-checks each batch, then executes.

Parser / filter limits (I-4):

- `GO` inside a comment or string on its own line still splits.
- `GO 5` is not used in the current script; a future `GO n` batch would not split.
- `ShouldSkipSchemaBatch` uses substring `Contains`, so a mixed batch that both creates a table and mentions `CREATE DATABASE` would be skipped entirely.
- `USE` skip requires a batch whose matching line is only the `USE` statement (`ShouldSkipSchemaBatch` lines 688–690, `Multiline`). A mixed `USE [Personnel]; CREATE TABLE ...` batch would not skip; `AssertSchemaBatchIsSafe` would then reject it via `ProductionUsePattern`.
- `ProductionThreePartPattern` is `\[Personnel\]\s*\.` only. Unquoted `Personnel.dbo.X` is not matched.
- `DROP DATABASE` is neither skipped nor rejected by name. The current script has none.
- Dynamic SQL / `EXEC('...')` is not inspected. The current script has none.
- `ShouldSkipSchemaBatch("CREATE DATABASE [Personnel]")` is true because of the substring, so the safety test at lines 96–101 never reaches `AssertSchemaBatchIsSafe` for that input.

Ordering on the success path is: identity checks → unique name → `CREATE DATABASE` → build test connection → write ownership marker → apply schema → seed self-assessment levels → temp file storage → `IsReady = true` (`InitializeAsync` lines 162–185). Marker-before-schema means a schema failure can still drop the owned database.

#### Injection, configuration, and cleanup failure risks

- Identifier injection into `CREATE`/`DROP`/`ALTER` is blocked by the name regex plus quoting.
- Connection strings are parsed with `SqlConnectionStringBuilder`. Catalog is overwritten for master and test connections.
- Schema SQL comes from the repository script, not from test input. A compromised or edited script is the remaining content risk; current-script simulation did not find a surviving `Personnel` catalog switch.
- `AssertTestConnectionString` is called from `CreateFactory`, `Open`, and `EnsureSelfAssessmentCatalogAsync` before use.
- Cleanup refuses uncertain targets. The failure mode is leftover `HR_DI_LIFETIME_*` databases, not `Personnel` drops.

### 3.3 Legacy `HR.Tests/SqlServerFixture.cs` — exact destructive behavior

This file is identical on `efce122`, `413bb9a`, and `8c99691`. It is the collection fixture for the pre-existing SQL suite (`EmployeeDepartmentFlowTests.cs` lines 201–202: `[CollectionDefinition("AuthSession")] public sealed class SqlServerCollection : ICollectionFixture<SqlServerFixture>`). Consumers include `AssignmentTests`, `AuthFlowTests`, `DashboardTests`, `DepartmentRulesTests`, `DirectManagerTests`, `EmployeeDeleteTests`, `EmployeeDepartmentFlowTests`, `EmployeeFileFlowTests`, `EmployeeFormFieldTests`, `InterviewTests`, `LeaveTests`, `LookupSeedTests`, and `PhotoSelfAssessmentUpdateTests`.

Line-by-line destructive path (`HR.Tests/SqlServerFixture.cs` on `efce122`):

| Lines | Behavior |
| --- | --- |
| 14–20 | Reads `HR_TEST_SQL`. Missing value skips. Any non-empty value proceeds. No identity check, no loopback check, no opt-in token. |
| 22–23 | Rewrites the configured string to `InitialCatalog = "master"`. A `Database=Personnel` string still proceeds. |
| 27 | `WaitForServerAsync` retries `master` for 30 attempts × 2 seconds. |
| 28–29 | Opens `master`. |
| 30–36 | If `DB_ID(N'Personnel')` is not null: `ALTER DATABASE Personnel SET SINGLE_USER WITH ROLLBACK IMMEDIATE;` then `DROP DATABASE Personnel;` |
| 37 | `CREATE DATABASE Personnel;` |
| 39 | `File.ReadAllText(FindScript())` |
| 40–46 | GO-split and execute non-skipped batches on the **master** connection. `ShouldSkip` (lines 101–109) does not skip `USE`. |
| 48–53 | Publishes a connection string with `InitialCatalog = "Personnel"`. |
| 55–59 | Any exception becomes `IsAvailable = false` and a skip reason. Drop/create may already have succeeded. |
| 62 | `DisposeAsync` is `Task.CompletedTask`. The recreated `Personnel` database is left in place. |
| 111–122 | `FindScript` looks only for `HR/DB/LastPersonnel.sql`. That file is absent on all three commits. The tree contains `HR/DB/DbScript.sql`. |

Critical ordering: drop and create run at lines 30–37, **before** `FindScript` at line 39. If `HR_TEST_SQL` points at a reachable server, `Personnel` is dropped and an empty `Personnel` database is created, then initialization fails with `FileNotFoundException` for `LastPersonnel.sql`, which is swallowed as a skip. Production data can be destroyed even though the subsequent schema apply cannot succeed on this tree.

No case folding is required for the drop: the identifier is the unquoted name `Personnel`. There is no ownership check and no unique test catalog.

### 3.4 Safety tests on `413bb9a`

`HR.Tests/DiLifetimeSqlFixtureSafetyTests.cs` has 6 facts and 1 theory (7 inline names), 13 offline cases. They cover name generation, production-name rejection, `Database=Personnel` rejection, skip-versus-fail-closed decisions, cleanup ownership flags, and a few schema skip/reject samples. They open no SQL connection.

Gaps (I-10): no test calls `AssertServerIdentity`; no loopback/LocalDB case; no `DROP DATABASE` schema case; no unquoted `Personnel.dbo` case; no live `InitializeAsync`/`DisposeAsync` case; `InvalidOrProductionDatabaseNames_AreRejected` asserts only that the exception message contains `HR_DI_LIFETIME_` (lines 27–30), which is true for every `ValidateDatabaseName` failure, including `Personnel`.

---

## 4. B. Test quality

### 4.1 What the 35 ported tests actually exercise

The 25 offline tests and 10 `SQL-SERVER-REQUIRED` tests on `413bb9a` call real `EmployeeService` methods (`GetAllAsync`, `GetByIdAsync`, `SearchAsync`, `CreateAsync`, `UpdateAsync`, `SoftDeleteAsync`, `HardDeleteAsync`, and related lookups). They are not name-only or reflection scans. Cross-service tests also call `DocumentLinkService.RemoveEmployeeAsync` and `AssessmentService.HistoryAsync` with a borrowed context.

Offline factory tests construct `TrackingContext` with `Server=127.0.0.1,1;Database=unused` (`DiLifetimeSupport.DummySql` lines 13–14). `PersonnelDbContext` maps `HierarchyId`, so queries fail with a `HierarchyId` provider error after `Enter()` has already created a context. Disposal assertions on that failure path are real. Successful query, tracked-entity, and transaction behavior is deferred to the unexecuted SQL tests (I-5, D-1).

`413bb9a` versus `8c99691`: the 25 offline test files are unchanged. `DiLifetimeSqlServerTests.cs` differs only by a comment that the tests skip unless `HR_DI_LIFETIME_SQL_OPT_IN` is set. `DiLifetimeSupport.cs` is unchanged. The fixture rewrite and the new safety tests are the substantive delta.

### 4.2 Context ownership and disposal

Positive evidence:

- `IndependentPublicOperations_ReceiveIndependentContexts` (`DiLifetimeContextOwnershipTests.cs` lines 13–30) asserts three distinct contexts and `DisposeCalls == 1` each.
- `Context_IsDisposedAfterSuccessfulFactoryOperationPath_WhenTheQueryThrows` (lines 33–45) asserts `DisposeAsyncCalls == 1`, `IsDisposed`, and a later `ObjectDisposedException`.
- `Exceptions_DoNotLeakTheOperationContext` (lines 48–79) covers unauthorized, null, and validation failures.
- `Cancellation_DoesNotLeakTheOperationContext` (lines 82–109) cancels an in-flight connection open through `HoldAndCancelInterceptor`.
- `AssessmentService_DoesNotDisposeABorrowedContext` (lines 123–139) asserts the borrowed context survives service dispose.
- `DocumentLinkService_UsesTheCallerContext_AndDoesNotOpenItsOwn` (`DiLifetimeCrossServiceTests.cs` lines 62–82) asserts `DisposeCalls == 0` on the caller context.
- SQL tests assert `DisposeCalls` after successful reads and after forced save/commit/start failures.

Limits:

- Offline “successful path” tests succeed only in the sense that disposal still happens after the HierarchyId failure. The test name `Context_IsDisposedAfterSuccessfulFactoryOperationPath_WhenTheQueryThrows` records that compromise.
- `CompositionRootFactory_CreatesIndependentContexts_ForEmployeeServiceOperations` (lines 111–120) never constructs `EmployeeService`. It only checks that the composition-root factory returns two contexts and that `PersonnelDbContext` is not resolvable.
- Factory-mode `EmployeeService.Dispose` (`HR.Core/Services/Data/EmployeeService.cs` lines 902–905) disposes only an owned context. Operation contexts are disposed by `await using Enter()`. Tests that assert `DisposeAsyncCalls` match that design.
- UI `using var service = new DepartmentService(_dbContextFactory)` disposes the service, not a long-lived context. Per-operation contexts are disposed inside `Enter()`. That is consistent, and the lifetime suite does not construct the UI pages.

### 4.3 Nested `AsyncLocal` scope and parallel isolation

`EmployeeService.Enter` (`EmployeeService.cs` lines 907–915) reuses `_operation.Value` when set, otherwise creates a factory context and stores it in `AsyncLocal<PersonnelDbContext?>`. `OperationScope.DisposeAsync` (lines 934–941) clears the ambient value and disposes the context.

Covered:

- Nested `SearchAsync` → `GetAllAsync` reuse (`DiLifetimeNestedOperationTests.cs` lines 9–22 and 24–46)
- Scope clear and next-call isolation (lines 48–64)
- Nested failure does not poison the next call (lines 66–81)
- In-flight nested search does not leak into a parallel `GetByIdAsync` (lines 83–122)
- Barrier / `TaskCompletionSource` concurrency (`DiLifetimeConcurrencyTests.cs` lines 9–31, 33–69, 71–94)
- Nested cancel disposes the shared context (`DiLifetimeFailurePathTests.cs` lines 103–129)

Not covered (I-7, D-6):

- Nested reuse inside `DepartmentService.CreateAsync`, which calls `ExistsTitleAsync` while already inside `Enter()` (`DepartmentService.cs` lines 116–128)
- Nested reuse on `AssessmentService` factory mode and `InterviewService` factory mode
- `Task.WhenAll` specifically (tests use `Task.Run` pairs)
- UI-thread re-entrancy / overlapping `Loaded` reloads

The nested/concurrency tests are among the stronger parts of the suite. They still observe failure-path queries offline.

### 4.4 Cross-service context and transactions

`EmployeeService.CreateAsync` (`EmployeeService.cs` lines 223–247) enters one operation, calls `DocumentLinkService.SyncEmployeeAsync(Db, employee)`, begins one transaction, saves, then `new AssessmentService(Db).RecordSelfAssessmentAsync(...)`, then commits.

Offline `Create_CreatesOneOperationContext_BeforeDocumentAndAssessmentServicesCanRun` (`DiLifetimeCrossServiceTests.cs` lines 34–59) throws on HierarchyId during validation/query **before** those collaborators run. It proves one context was created and disposed. It does not prove shared-context writes (I-6).

The SQL test `Create_SharesOneContextAndOneTransaction_WithDocumentLinkAndAssessmentServices` (`DiLifetimeSqlServerTests.cs` lines 108–148) is the real assertion: one create, one transaction start/commit, command contexts identical to the operation context, `Document` and `Assessment` SQL, assessment write while a transaction is current, then persistence checks. That test was not executed (D-1).

Rollback tests (`AssessmentFailure_RollsBackTheEmployeeInsert_AndDisposesTheContext`, `TransactionCommitFailure_RollsBack_AndDisposesTheContext`, `IndependentCreates_RemainIsolated_WhenOneTransactionFails`) are likewise SQL-only and unexecuted.

`AssessmentService.SaveAttemptAsync` (`AssessmentService.cs` lines 286–292) starts a transaction only when `CurrentTransaction` is null, which is the shared-transaction design the SQL test intends to prove.

### 4.5 Missing coverage and false-positive possibilities

| Item | Evidence | Risk |
| --- | --- | --- |
| Tautological count | `SuccessfulIndependentReads_UseAndDisposeSeparateContexts` line 28: `Assert.True(first.Count >= 0)` | Always true; later count equality still has value |
| Offline HierarchyId failures | Most `[Fact]` lifetime tests `Assert.Contains("HierarchyId", error.Message)` | Pass if `Enter()` creates and disposes, even if the service method never reaches its success path |
| Cross-service offline create | `DiLifetimeCrossServiceTests.cs` lines 49–53 | Passes before document/assessment collaborators run |
| Composition-root test name | `DiLifetimeContextOwnershipTests.cs` lines 111–120 | Does not exercise `EmployeeService` |
| Safety-test message assertion | `DiLifetimeSqlFixtureSafetyTests.cs` line 30 | Weak oracle |
| SQL tests skipped by default | `RequireConnectionAsync` skip when opt-in absent | Correct for offline CI; successful persistence remains unproven |
| No UI runtime tests on `413bb9a` | Lifetime tests never construct `DepartmentsPage`, `InterviewInfo`, or `AssessmentEditorPage` | Factory routing on those pages is untested on the test branch |
| `UiCreationSiteAuditTests` on `efce122` | Source `Contains` / regex scans (lines 18–103) | Detects literal constructor text; misses renamed locals, `HR/Services`, and `HR.Core` |
| Shared SQL database | Static fixture, one `HR_DI_LIFETIME_*` catalog for the process | Tests insert employees and rely on generated national codes; leftover rows can affect later counts if isolation fails |
| `ProfileCompletenessOwnedContext_IsDisposedWithTheReader` | `UiCreationSiteAuditTests.cs` lines 123–129 | Constructs parameterless `ProfileCompletenessReader()`, which constructs `new PersonnelDbContext()` (`ProfileCompleteness.cs` lines 112–117). Dispose-then-`ReadAllAsync` is intended to throw `ObjectDisposedException` before a query. The constructor still resolves `PersonnelConnection` (`PersonnelConnection.cs` lines 11–12 fallback `Database=Personnel`) |

`DiFinalizationFactoryLifetimeTests` on `efce122` adds three useful factory tests (`AssessmentCreate_CreatesOneContext_AndDisposesItWhenTheQueryThrows`, `DepartmentSequentialReads_DoNotShareAContextAcrossIndependentOperations`, `InterviewListThenReplace_UseIndependentContexts`). Those tests are absent from `413bb9a`. They still use the HierarchyId failure path.

---

## 5. C. Hardened DI implementation on `efce122`

Parent `2f03184` already injected the factory into overview, assessment center, supplementary, dashboard, employee list, and several services. `efce122` routes the remaining UI consumers named in the task.

### 5.1 Morgan fix 1 — department pages

**`DepartmentsPage`**

- Constructor requires the factory (`HR/Pages/DepartmentsPage.xaml.cs` lines 27–35).
- `LoadDepartmentsAsync` uses `using var service = new DepartmentService(_dbContextFactory)` then `GetAllAsync` and `CountMembersAsync` (lines 37–44). Those are two factory operations, two contexts, each disposed by `Enter()`.
- Card click navigates to `new DepartmentDetailPage(_dbContextFactory, model)` (line 112).
- Add navigates to `new AddDepartmentPage(_dbContextFactory)` (line 116).
- Org chart navigates to `new OrgChartPage(_dbContextFactory)` (line 119).
- `MainWindow` caches the page: `GetPage(() => new DepartmentsPage(_dbContextFactory), "departments")` (`MainWindow.xaml.cs` lines 196–200). Reload is `Loaded += LoadDepartmentsAsync` (line 34).
- Failure path: catch shows `MessageBox`; `using` still disposes the service (lines 87–89).

**`AddDepartmentPage`**

- Factory constructors at lines 30–45, including edit mode `(factory, departmentId)`.
- `InitAsync` uses factory `DepartmentService` and `EmployeeService` (lines 52, 65).
- `LoadForEditAsync` uses factory `DepartmentService` (line 104). Load failure after a missing department returns without throwing (lines 106–110).
- `SaveDepartmentBtn_Click` creates a fresh factory `DepartmentService` per save (lines 171–177). Catch shows a warning; `finally` clears `_isSaving` (lines 189–195). `using` covers success and failure.
- Cancel navigates to `new DepartmentsPage(_dbContextFactory)` (line 284).
- Edit entry: `DepartmentDetailPage.EditDepartment_Click` → `new AddDepartmentPage(_dbContextFactory, _department.Id)` (line 335).

**`DepartmentDetailPage`**

- Constructor requires the factory (lines 36–44).
- `BindDepartmentCoreAsync` uses factory `DepartmentService` for `GetByIdAsync` and `ListMembersAsync` (lines 175–179). Two operations, two contexts.
- `DeleteDepartment_Click` uses factory `DepartmentService.DeleteAsync` (lines 351–360) and returns to `new DepartmentsPage(_dbContextFactory)`.
- `LoadStaffAsync` uses factory `EmployeeService` then `EmployeeListPage.ApplyRosterMetricsAsync(_staff, _dbContextFactory)` (lines 414–419).
- Staff rows receive the factory: `new EmployeeRowControl { DbContextFactory = _dbContextFactory, ... }` (line 438).
- Chart load uses `await using var db = _dbContextFactory.CreateDbContext()` (lines 465–470).
- Back uses `NavigationService.GoBack` when possible (lines 368–372); otherwise the cached page remains. Reload paths are `Loaded`, staff refresh, and tab selection.
- Dashboard can open detail: `new DepartmentDetailPage(_dbContextFactory, ...)` (`DashboardPage.xaml.cs` line 196).

On `2f03184` / `413bb9a`, these three pages still contained `new DepartmentService()` (`DepartmentsPage.xaml.cs` line 42, `AddDepartmentPage.xaml.cs` lines 52/104/172, `DepartmentDetailPage.xaml.cs` lines 175/351). `efce122` replaces those six sites.

XAML for these pages declares `x:Class` only. Instantiation is code-behind / `MainWindow`, which is required because the constructors no longer have a parameterless overload.

### 5.2 Morgan fix 2 — `InterviewInfo` / `AddEmployeePage`

- `InterviewInfo` constructor now requires the factory (`HR/Controls/AddEmployees/InterviewInfo.xaml.cs` lines 18–22).
- `PersistAsync` uses `using var interviews = new InterviewService(_dbContextFactory)` (lines 36–51). `ListAsync` and `ReplaceAsync` are separate factory operations; each `Enter()` creates and disposes its own context. Empty `_drafts` returns before any service is created (line 38).
- `AddEmployeePage.GetOrCreate` constructs `new InterviewInfo(_dbContextFactory)` (line 162). On `413bb9a` this site was `new InterviewInfo()`.
- Save path after create/update calls `PersistAsync` (`AddEmployeePage.xaml.cs` lines 275–276 and 284–285).
- `InterviewInfo.xaml` is a `UserControl` with no nested interview control instantiation. The section is created only from `GetOrCreate`.
- Edit and create navigation both pass the factory: `EmployeeListPage` line 350 `new AddEmployeePage(_dbContextFactory)`; `EmployeeRowControl.EditBtn_Click` line 126 `new AddEmployeePage(RequireFactory(), Employee.Id)`.

`InterviewService` factory constructor (`InterviewService.cs` lines 43–47) rejects a null factory. Parameterless/`null` db constructor still does `new PersonnelDbContext()` (lines 29–34). UI on `efce122` no longer calls that constructor.

### 5.3 Morgan fix 3 — `AssessmentEditorPage` / `EmployeeAssessmentCenterPage`

- `AssessmentEditorPage` constructor requires the factory (`AssessmentEditorPage.xaml.cs` lines 15–21).
- `Save_Click` uses `using var assessments = new AssessmentService(_dbContextFactory)` then `CreateAsync` (lines 97–108). Catch writes `StatusText`; `using` disposes the service (lines 113–115). Success navigates back when possible (lines 110–111).
- The only production navigation site is `EmployeeAssessmentCenterPage.BtnNewTest_Click`: `NavigationService?.Navigate(new AssessmentEditorPage(_dbContextFactory))` (lines 585–593). On `413bb9a` this was `new AssessmentEditorPage()`.
- `MainWindow` constructs the center with the factory (`MainWindow.xaml.cs` line 184).
- Center operations already used the factory on `2f03184` (`EmployeeAssessmentCenterPage.xaml.cs` lines 63, 206, 360, 380, 572). `efce122` changes only the editor navigation line.

`AssessmentEditorPage.xaml` is `x:Class` only. A XAML parameterless create would fail at runtime; no such XAML create exists.

### 5.4 Morgan fix 4 — `EmployeeListPage` / `ProfileCompletenessReader`

On `413bb9a` / `2f03184`, `ApplyRosterMetricsAsync` still did `new ProfileCompletenessReader()` (`EmployeeListPage.xaml.cs` line 146), which owns `new PersonnelDbContext()`.

On `efce122` (`EmployeeListPage.xaml.cs` lines 141–165):

```csharp
await using var completenessDb = dbContextFactory.CreateDbContext();
using (var completeness = new ProfileCompletenessReader(completenessDb))
{
    var reports = await completeness.ReadAllAsync();
    ...
}
using var assessments = new AssessmentService(dbContextFactory);
```

- The context comes from the injected factory.
- `ProfileCompletenessReader(PersonnelDbContext)` sets `_owns = false` (`ProfileCompleteness.cs` lines 118–122), so reader dispose does not dispose the borrowed context (`Dispose` lines 155–158).
- `await using` disposes `completenessDb` on success and on exception.
- `UiCreationSiteAuditTests.ProfileCompletenessBorrowedContext_StaysAlive_AfterReaderDispose` (lines 105–121) asserts the borrowed tracking context is not disposed by the reader.

Callers of `ApplyRosterMetricsAsync`: `EmployeeListPage.LoadEmployeesAsync` line 126, `DepartmentDetailPage.LoadStaffAsync` line 419, `EmployeeAssessmentCenterPage.LoadPeopleAsync` line 68. All pass a factory.

`DashboardService` still constructs `new ProfileCompletenessReader(_db)` with its own owned or factory-created context (`DashboardService.cs` line 91). That is borrowed-context use, not a parameterless reader.

### 5.5 Disposal on success and failure

Factory-mode services dispose per-operation contexts in `OperationScope.DisposeAsync` (`EmployeeService.cs` 934–941, `DepartmentService.cs` 411–418, `AssessmentService.cs` 557–564, `InterviewService.cs` 123–130). UI `using` disposes the service wrapper. `async void` click handlers catch exceptions and still leave `using`/`await using` to run.

Gaps that are not factory bypasses:

- `EmployeeService` public methods do not take `CancellationToken` (D-2). Lifetime cancel tests cancel the connection-open interceptor instead.
- `AddEmployeePage` creates `lookupDb` from the factory and relies on `LookupResolver.Dispose` to dispose it (`LookupResolver.cs` lines 96–102; `AddEmployeePage.xaml.cs` lines 86–113 and 228–293). Load failure disposes `lookupDb` explicitly. Success uses `using (lookups)`.
- Department detail `Back_Click` uses frame `GoBack`; cached pages keep the injected factory.

### 5.6 Remaining production paths that bypass `IDbContextFactory<PersonnelDbContext>`

UI scan of `HR/` on `efce122` found **no** remaining `new DepartmentService()`, `new InterviewService()`, `new AssessmentService()`, `new EmployeeService()`, `new InterviewInfo()`, `new AssessmentEditorPage()`, or `new ProfileCompletenessReader()` call sites. `App.xaml.cs` resolves the factory once (lines 36–37, 57–58) and passes it to `LookupCache`, `LoginWindow`, and `MainWindow`. `GetRequiredService` appears only in `App.xaml.cs`.

Latent bypass constructors still exist and still call `PersonnelConnection.Resolve()`, whose fallback is `Server=.;Database=Personnel;...` (`PersonnelConnection.cs` lines 11–12):

| Location | Constructor | Production UI caller on `efce122` |
| --- | --- | --- |
| `HR.Core/Services/Data/DepartmentService.cs` 38 | `DepartmentService()` → `new PersonnelDbContext()` | None found |
| `HR.Core/Services/Data/EmployeeService.cs` 37 | `EmployeeService()` | None found |
| `HR.Core/Services/Assessments/AssessmentService.cs` 19–24 | `AssessmentService(db = null)` | None found |
| `HR.Core/Services/Files/InterviewService.cs` 29–34 | `InterviewService(db = null)` | None found |
| `HR.Core/Services/Data/ProfileCompleteness.cs` 112–117 | `ProfileCompletenessReader(db = null)` | None found in `HR/` |
| `HR.Core/Services/Auth/AuthService.cs` 15–20 | `AuthService(db = null)` | None found; `LoginWindow`/`UsersPage` pass the factory |
| `HR.Core/Services/Data/DashboardService.cs` 11–16 | `DashboardService(db = null)` | None found |
| `HR.Core/Services/Data/GeoService.cs` 33 | `GeoService()` | None found |
| `HR.Core/Services/Data/LeaveService.cs` 16–21 | `LeaveService(db = null)` | None found; `LeaveWindow` uses the factory |
| `HR/Services/Data/LookupService.cs` 24–26 | `LookupService()` → `new PersonnelDbContext()` | None found (`new LookupService` has no production caller) |
| `HR.Core/Data/PersonnelDbContext.cs` 9–11 | parameterless context | Used by the constructors above |

These latent constructors are IMPORTANT (I-11): any future `new DepartmentService()` in UI or a helper immediately targets `Personnel` through `OnConfiguring`. `UiCreationSiteAuditTests` scans `HR/Pages`, `HR/Controls`, `HR/App.xaml.cs`, and `HR/Composition` only (lines 10–16). It does not scan `HR/Services` or `HR.Core`. `LookupService()` is therefore outside the UI regex, and the Core parameterless constructors remain callable.

`LookupCache` uses the factory through `EfLookupStore` (`LookupCache.cs` lines 166–171, `LookupStore.cs` 57–61). `App.OnStartup` calls `LookupCache.UseFactory` (line 37). That path does not bypass the factory.

`OrgChartPage.ReloadAsync` creates a factory context and borrows it into `new DepartmentService(db)` (lines 30–32). That is factory-created, borrowed, and disposed by `await using`.

No production Service Locator of `PersonnelDbContext` was found outside the composition root.

---

## 6. D. Compatibility

### 6.1 Branch topology

`413bb9a` was ported onto `2f03184`, **not** onto `efce122`. Production UI on `413bb9a` still contains the four Morgan bypasses. Hardening lives only on `efce122`. Lifetime tests live only on `413bb9a`. `efce122` contains neither `DiLifetime*.cs` nor the rewritten fixture.

### 6.2 Files that require adaptation after combining hardening with the lifetime tests

`git merge-tree` of `413bb9a` and `efce122` reported no textual conflicts. Adaptation is still required for a coherent tree:

| File | Why adaptation is required |
| --- | --- |
| `HR.Tests/DiLifetimeSqlFixture.cs` | Present only on `413bb9a`. Must be brought onto the hardened tree. Do not bring the `8c99691` version. |
| `HR.Tests/DiLifetimeSqlFixtureSafetyTests.cs` | Present only on `413bb9a`. |
| `HR.Tests/DiLifetimeSupport.cs` | Present only on `413bb9a`. Defines `internal` `TrackingFactory` / `TrackingContext` used by the lifetime tests. Nested private `TrackingFactory` types in other test classes do not collide. |
| `HR.Tests/DiLifetimeContextOwnershipTests.cs` | Present only on the test commits. Compiles against `efce122` `EmployeeService` factory API, which is unchanged from `2f03184`. |
| `HR.Tests/DiLifetimeNestedOperationTests.cs` | Same. |
| `HR.Tests/DiLifetimeConcurrencyTests.cs` | Same. |
| `HR.Tests/DiLifetimeCrossServiceTests.cs` | Same. Uses `AssessmentService(PersonnelDbContext)`, which still exists on `efce122`. |
| `HR.Tests/DiLifetimeFailurePathTests.cs` | Same. |
| `HR.Tests/DiLifetimeSqlServerTests.cs` | Same. Must keep the `413bb9a` fixture, not the `8c99691` fixture. |
| `HR.Tests/DiFinalizationFactoryLifetimeTests.cs` | `413bb9a` matches `2f03184` (19 facts). `efce122` adds 3 facts (22 total). After merge, keep the `efce122` file. |
| `HR.Tests/UiCreationSiteAuditTests.cs` | Present only on `efce122`. Must be kept. It would fail on `413bb9a` production sources because those sources still contain `new DepartmentService()`, `new InterviewInfo()`, `new AssessmentEditorPage()`, and `new ProfileCompletenessReader()`. |
| `HR/Pages/DepartmentsPage.xaml.cs` | Keep `efce122` factory routing. |
| `HR/Pages/AddDepartmentPage.xaml.cs` | Keep `efce122`. |
| `HR/Pages/DepartmentDetailPage.xaml.cs` | Keep `efce122`. |
| `HR/Pages/AddEmployeePage.xaml.cs` | Keep `efce122` `new InterviewInfo(_dbContextFactory)`. |
| `HR/Controls/AddEmployees/InterviewInfo.xaml.cs` | Keep `efce122` factory constructor. A leftover `new InterviewInfo()` would not compile. |
| `HR/Pages/AssessmentEditorPage.xaml.cs` | Keep `efce122` factory constructor. |
| `HR/Pages/EmployeeAssessmentCenterPage.xaml.cs` | Keep `efce122` `new AssessmentEditorPage(_dbContextFactory)`. |
| `HR/Pages/EmployeeListPage.xaml.cs` | Keep `efce122` factory-created completeness context. |
| `HR.Tests/SqlServerFixture.cs` | Unchanged on all three commits. Still destructive. Must be rewritten or disabled before any `HR_TEST_SQL` run. Existing SQL collection tests still depend on it. |
| `docs/di-lifetime-tests-002/DI-LIFETIME-TEST-REPORT.md` | Present on `413bb9a` only. Optional docs; not required for compile. |
| `docs/di-lifetime-tests-001/DI-LIFETIME-TEST-REPORT.md` | Present on `8c99691` only. Historical. |

`8c99691` tests versus `efce122`:

- `EmployeeService(IDbContextFactory<PersonnelDbContext>)` already existed on `8c99691`.
- `AssessmentService(IDbContextFactory<PersonnelDbContext>)` did **not** exist on `8c99691` (`AssessmentService` then had only `PersonnelDbContext? db = null`). The ported lifetime tests do not call the assessment factory constructor; they use the borrowed constructor. They can compile against `efce122`.
- The `8c99691` fixture must not be the merge source.

Constructor / assertion mismatches after hardening:

- No lifetime-test assertion names `new DepartmentService()` or the other Morgan sites. Hardening does not invalidate those assertions.
- `UiCreationSiteAuditTests.DepartmentInterviewAssessmentAndCompletenessCallSites_UseTheInjectedFactory` asserts exact `efce122` source strings. Those assertions fail on `413bb9a` UI sources.
- `HR.Tests.csproj` is identical on `413bb9a` and `efce122` and already references `Xunit.SkippableFact`.

---

## 7. Finding catalog

### BLOCKER

**B-1. Predecessor DI lifetime fixture drops and recreates `Personnel`.**  
`8c99691` `HR.Tests/DiLifetimeSqlFixture.cs` lines 69–103 and 81–88. Opt-in is `HR_TEST_SQL`. The fixture connects to `master`, executes `ALTER DATABASE Personnel SET SINGLE_USER WITH ROLLBACK IMMEDIATE`, `DROP DATABASE Personnel`, and `CREATE DATABASE Personnel`, then applies schema and points tests at `InitialCatalog = "Personnel"`. Failures become skip reasons after the drop may already have happened. This commit must not be executed against any server that can contain production `Personnel`.

**B-2. Legacy `SqlServerFixture` still drops and recreates `Personnel`, including on the hardened commit.**  
`HR.Tests/SqlServerFixture.cs` lines 14–37 and 111–122, identical on `efce122`, `413bb9a`, and `8c99691`. When `HR_TEST_SQL` is set, the collection fixture drops `Personnel` if it exists and creates a new `Personnel` database **before** `FindScript()`. `FindScript` requires `HR/DB/LastPersonnel.sql`, which is absent; the tree has `HR/DB/DbScript.sql`. Initialization can therefore destroy `Personnel`, create an empty replacement, fail to find the script, and skip. `DisposeAsync` is a no-op (line 62). The existing SQL collection tests still use this fixture.

### IMPORTANT

**I-1. Rewritten fixture does not enforce loopback, LocalDB, port, instance, or machine identity.**  
`ValidateConfiguredConnection` (`413bb9a` `DiLifetimeSqlFixture.cs` lines 545–577) requires a non-empty `DataSource` and rejects `AttachDbFilename` and non-master catalogs. `AssertServerIdentity` (lines 637–658) matches an operator-supplied string to `@@SERVERNAME` or `ServerName` and only checks that `MachineName` is present. A remote server can be targeted if the operator opts in, supplies a matching identity, and the instance has no database named `Personnel`.

**I-2. Rewritten fixture cleanup is not owned by xUnit and is not crash-safe.**  
`DiLifetimeSqlFixture` implements `IAsyncLifetime` (line 117) but is constructed only by the static helper (lines 79–96). No collection fixture registration exists. Disposal is attempted on `ProcessExit` (lines 99–114). Testhost kill or a swallowed ProcessExit exception leaves `HR_DI_LIFETIME_*` databases behind.

**I-3. Create-without-marker failure leaves an isolated database and refuses drop.**  
`InitializeAsync` sets `_createdByThisFixture` at line 178 and writes the marker at line 181. If marker write fails, `DisposeAsync` → `AssertCleanupTarget` (lines 666–670) throws because `ownershipMarkerWritten` is false. The leftover name is fail-closed and isolated, and it still requires manual cleanup on the test server.

**I-4. Schema safety filters have parser gaps, even though the current script simulates clean.**  
`ShouldSkipSchemaBatch` / `AssertSchemaBatchIsSafe` (lines 681–706) miss unquoted `Personnel.dbo`, `DROP DATABASE`, and dynamic SQL. GO splitting is the naive `^\s*GO\s*$` regex (line 383). Current `DbScript.sql` simulation: 0 surviving unsafe batches. The guard is script-specific, not a full T-SQL parser.

**I-5. Most offline lifetime tests prove disposal after HierarchyId failure, not successful operations.**  
Dummy SQL is a closed endpoint (`DiLifetimeSupport.cs` lines 13–14). Success-path persistence is confined to 10 unexecuted SQL tests.

**I-6. Offline cross-service create/hard-delete tests do not reach document or assessment collaborators.**  
`DiLifetimeCrossServiceTests.cs` lines 12–59 throw on HierarchyId after one context is created. Shared-context and shared-transaction claims depend on unexecuted SQL tests.

**I-7. Nested `AsyncLocal` coverage is EmployeeService-only; UI factory routing has no runtime test on `413bb9a`.**  
Department nested `CreateAsync` → `ExistsTitleAsync` (`DepartmentService.cs` lines 116–128) is untested by the lifetime suite. `413bb9a` does not contain `UiCreationSiteAuditTests`.

**I-8. `UiCreationSiteAuditTests` is a source scan with a narrow root set and weak owned-reader coverage.**  
`efce122` `HR.Tests/UiCreationSiteAuditTests.cs` lines 10–16 scan only Pages, Controls, App, and Composition. `HR/Services/Data/LookupService.cs` is outside that scan. `ProfileCompletenessOwnedContext_IsDisposedWithTheReader` (lines 123–129) constructs the parameterless reader.

**I-9. Hardening and lifetime tests are unmerged siblings.**  
`413bb9a` production UI still has the four Morgan bypasses. `efce122` has the production fixes and creation-site tests, and does not have the lifetime tests or the rewritten fixture. Reviewing either commit alone overstates readiness of the combined change.

**I-10. Fixture safety tests do not exercise identity matching, loopback policy, drop guards, or fixture lifecycle.**  
`DiLifetimeSqlFixtureSafetyTests.cs` never calls `AssertServerIdentity` or `InitializeAsync`. The production-name theory’s message assertion (line 30) is tautological.

**I-11. Parameterless / null-context service constructors still open `Personnel` through `PersonnelConnection.Resolve()`.**  
Examples: `DepartmentService()` line 38, `EmployeeService()` line 37, `AssessmentService()` lines 19–24, `InterviewService()` lines 29–34, `ProfileCompletenessReader()` lines 112–117, `LookupService()` lines 24–26, `PersonnelDbContext()` lines 9–21. No current `HR/` UI caller was found on `efce122`. The constructors remain a latent production bypass.

**I-12. One SQL success test uses a tautological assertion, and the process-wide SQL catalog is shared across tests.**  
`DiLifetimeSqlServerTests.cs` line 28 `Assert.True(first.Count >= 0)`. The static fixture keeps one database for the process; tests insert rows and do not recreate the catalog per test.

### DEFERRED

**D-1. The 10 `SQL-SERVER-REQUIRED` lifetime tests were not executed in this review or, according to the `413bb9a` report, in the implementation validation.** Successful reads, shared transactions, and rollback remain unproven on a live server.

**D-2. `EmployeeService` public methods do not accept `CancellationToken`.** Cancel tests cancel connection open through `HoldAndCancelInterceptor` (`DiLifetimeSupport.cs` lines 181–217).

**D-3. `DbScript.sql` does not seed `self-sliders` assessment levels.** The rewritten fixture inserts four levels after schema apply (`DiLifetimeSqlFixture.cs` lines 399–423). That seed is unexecuted here.

**D-4. GO-split edge cases (`GO` inside comments/strings, `GO n`) are untested.** The current script uses plain `GO` lines only.

**D-5. `UsersPage` stores the factory without a null check** (`UsersPage.xaml.cs` lines 20–23), unlike the hardened pages that throw `ArgumentNullException`.

**D-6. Department / assessment / interview factory nested-scope and parallel isolation are not in the 35-test lifetime suite.** `efce122` `DiFinalizationFactoryLifetimeTests` adds sequential department and interview cases, still on the HierarchyId failure path.

**D-7. `InterviewInfo.PersistAsync` uses two independent factory operations (`ListAsync` then `ReplaceAsync`).** That is lifetime-correct and not transactional across the two calls (`InterviewInfo.xaml.cs` lines 39–50).

**D-8. `413bb9a` test report claims a successful Release build and offline suite.** This review did not re-run those commands, in keeping with the read-only SQL prohibition and the instruction to inspect real code. Build/test re-execution is deferred to a later authorized validation.

---

## 8. Conditions for any later re-review

A later review can consider APPROVE or APPROVE WITH CONDITIONS only after all of the following are true:

1. `HR.Tests/SqlServerFixture.cs` no longer drops, alters, or recreates `Personnel`, and no longer looks for missing `LastPersonnel.sql` after a destructive create.
2. The `8c99691` fixture is not used. Only the `413bb9a` isolated fixture, or a stricter successor, remains.
3. Lifetime tests and the rewritten fixture are merged onto `efce122` (or a successor that still contains the four Morgan fixes and `UiCreationSiteAuditTests`).
4. The rewritten fixture gains an explicit disposable-server policy (loopback and/or LocalDB, plus identity checks that use machine/instance data, not only an operator string).
5. Fixture initialize/dispose is owned by xUnit, with a documented crash leftover policy that still never targets `Personnel`.
6. SQL tests run only after a separate explicit authorization, on an isolated instance that does not contain `Personnel`, with the new opt-in variables, and with `HR_TEST_SQL` unset unless the legacy fixture has already been rewritten.

Until those conditions hold, SQL execution of this repository’s test fixtures is not approved.

---

## 9. Evidence index (primary files)

Hardened production (`efce122`):

- `HR/Pages/DepartmentsPage.xaml.cs`
- `HR/Pages/AddDepartmentPage.xaml.cs`
- `HR/Pages/DepartmentDetailPage.xaml.cs`
- `HR/Pages/AddEmployeePage.xaml.cs`
- `HR/Controls/AddEmployees/InterviewInfo.xaml.cs`
- `HR/Pages/AssessmentEditorPage.xaml.cs`
- `HR/Pages/EmployeeAssessmentCenterPage.xaml.cs`
- `HR/Pages/EmployeeListPage.xaml.cs`
- `HR/Pages/MainWindow.xaml.cs`
- `HR/App.xaml.cs`
- `HR/Composition/AppComposition.cs`
- `HR.Core/Services/Data/EmployeeService.cs`
- `HR.Core/Services/Data/DepartmentService.cs`
- `HR.Core/Services/Assessments/AssessmentService.cs`
- `HR.Core/Services/Files/InterviewService.cs`
- `HR.Core/Services/Data/ProfileCompleteness.cs`
- `HR.Core/Data/PersonnelDbContext.cs`
- `HR.Core/Data/PersonnelConnection.cs`
- `HR/Services/Data/LookupService.cs`
- `HR.Tests/UiCreationSiteAuditTests.cs`
- `HR.Tests/DiFinalizationFactoryLifetimeTests.cs`
- `HR.Tests/SqlServerFixture.cs`

Lifetime tests and fixtures (`413bb9a` unless noted):

- `HR.Tests/DiLifetimeSqlFixture.cs` (`413bb9a` rewritten; `8c99691` predecessor)
- `HR.Tests/DiLifetimeSqlFixtureSafetyTests.cs`
- `HR.Tests/DiLifetimeSqlServerTests.cs`
- `HR.Tests/DiLifetimeSupport.cs`
- `HR.Tests/DiLifetimeContextOwnershipTests.cs`
- `HR.Tests/DiLifetimeNestedOperationTests.cs`
- `HR.Tests/DiLifetimeConcurrencyTests.cs`
- `HR.Tests/DiLifetimeCrossServiceTests.cs`
- `HR.Tests/DiLifetimeFailurePathTests.cs`
- `HR/DB/DbScript.sql`

---

## 10. Review attestation

- No production or test source was modified.
- No SQL connection was opened.
- No migration was run.
- `Personnel` was not accessed.
- The only intended repository change from this review is this document.
