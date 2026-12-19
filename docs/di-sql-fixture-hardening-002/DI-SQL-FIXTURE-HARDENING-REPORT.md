# DI SQL fixture hardening report — TASK-DI-SQL-FIXTURE-HARDENING-002

| Field | Value |
| --- | --- |
| Repository | `https://github.com/shadowbootloader/HR` |
| Branch | `di/sql-fixture-safety-hardening-002` |
| Exact parent | `ade90e9d007c3a48ad1e919ee18ca297de0e3fe2` |
| Implementation commit | `46e46f88c46c28d9622bd3df1debf78825737347` |
| Independent review read first | `c3e0cd7f8b1e00bd40c0a3e202299b8209211fe2:docs/di-grok-c-review-002/DI-FIXTURE-SAFETY-INDEPENDENT-REVIEW.md` |
| SQL execution | None. No SQL Server, no LocalDB, no migrations, no schema scripts, no `Personnel` access. |
| Historical destructive commit | `8c99691169a901b6937b412043aa31afba1832d1` is not an ancestor of this branch and was not executed. |
| Pull request / merge | None. |

## Scope

This change addresses the four findings required by TASK-DI-SQL-FIXTURE-HARDENING-002:

- **I-1** Failover Partner and connection-string aliases
- **N-1** Parallel collection isolation for process-wide environment variables
- **I-3** Ownership-marker failure after `CREATE DATABASE`
- **I-4** SQL scanner hardening

Only `HR.Tests/` fixture and test sources were changed in the implementation commit. Recovery, `FeatureEnabled`, application DI architecture, `HR/`, `HR.Core/`, and `HR/DB/` were not modified.

## Changed files

Implementation commit `46e46f88c46c28d9622bd3df1debf78825737347` (parent `ade90e9d007c3a48ad1e919ee18ca297de0e3fe2`):

- `HR.Tests/SqlFixtureSafety.cs`
- `HR.Tests/DisposableSqlCatalog.cs`
- `HR.Tests/SqlFixtureHardeningTests.cs`
- `HR.Tests/AssemblyInfo.cs`
- `HR.Tests/xunit.runner.json`
- `HR.Tests/HR.Tests.csproj`
- `HR.Tests/EmployeeDepartmentFlowTests.cs`
- `HR.Tests/DiLifetimeSqlFixture.cs`

This report commit adds only:

- `docs/di-sql-fixture-hardening-002/DI-SQL-FIXTURE-HARDENING-REPORT.md`

## I-1 — Failover Partner and connection-string aliases

`ValidateConfiguredConnection` now calls `ValidateConnectionDestinations` before any fixture connection is built.

Rejected before connect:

- Any non-empty `SqlConnectionStringBuilder.FailoverPartner`, including the `Failover Partner=` alias
- `AttachDbFilename` / `Initial File Name`
- `Context Connection` when the key is present and true; Microsoft.Data.SqlClient also refuses to parse `Context Connection=true`, which remains fail-closed
- `User Instance=true`
- `MultiSubnetFailover=true`
- `ApplicationIntent=ReadOnly`
- Remote or otherwise non-allowlisted `DataSource` values supplied through `Server`, `Data Source`, `Addr`, `Address`, or `Network Address`

`BuildMasterConnection` and `BuildTestConnection` re-parse the configured string, reject unvalidated destinations, clear `FailoverPartner`, `AttachDBFilename`, `UserInstance`, `MultiSubnetFailover`, and `Context Connection`, then re-validate the sanitized builder. The published strings therefore cannot retain an unchecked failover destination.

`AssertTestConnectionString` repeats the destination checks on the fixture-published test string.

Focused negative tests in `SqlFixtureHardeningTests` prove failover strings and unsafe aliases fail in `ValidateConfiguredConnection`, `EvaluateSetup`, `BuildMasterConnection`, and `BuildTestConnection`. Those methods never open a `SqlConnection`.

## N-1 — Parallel collection isolation

`HR.Tests` previously declared:

- `[CollectionDefinition("AuthSession")]` with no parallelization flag
- `[CollectionDefinition("DiLifetimeSql")]` with no parallelization flag
- no `xunit.runner.json`
- no assembly `CollectionBehavior`

Those two collections mutate process-wide state, including `HR_FILE_STORAGE`, `PERSONNEL_CONNECTION`, and `AuthSession`. xUnit could run the collections in parallel.

The isolation policy is now explicit and does not depend on test order:

1. `[assembly: CollectionBehavior(DisableTestParallelization = true)]` in `HR.Tests/AssemblyInfo.cs`
2. `[CollectionDefinition("AuthSession", DisableParallelization = true)]`
3. `[CollectionDefinition("DiLifetimeSql", DisableParallelization = true)]`
4. `HR.Tests/xunit.runner.json` with `parallelizeAssembly: false` and `parallelizeTestCollections: false`, copied to the test output

Reflection and source checks prove the assembly attribute, both collection definitions, and the runner config are present.

## I-3 — Ownership marker failure

Cleanup remains fail-closed. A database created by this fixture is never dropped unless the ownership marker was written and later verified. Ownership proof was not weakened.

When `CREATE DATABASE` succeeds and marker write or test-connection construction then fails, `DisposableSqlCatalog.InitializeAsync` throws `DescribeMarkerWriteFailure`. That message records:

- the created database name
- the expected server identity
- the stored server fingerprint
- `createdByThisFixture=True`
- `ownershipMarkerWritten=False`
- that the catalog was left untouched

`DisposeAsync` refuses drop when the marker was not written and throws `DescribeCleanupRefusal` with the same identity fields. The uniquely named `HR_TEST_*` / `HR_DI_LIFETIME_*` catalog stays on the instance for manual recovery.

Focused unit tests cover marker-write failure messaging, missing markers, foreign markers, and cleanup refusal when `ownershipMarkerWritten` is false.

### Operator recovery for an orphaned disposable catalog

Use this procedure only on the isolated local test instance that was used for the opted-in run. Do not use it against any instance that contains `Personnel`.

1. Confirm the testhost that created the catalog is no longer running. If a fixture process is still alive, do not drop the catalog.
2. Confirm the leftover name matches exactly one of:
   - `HR_TEST_` followed by 32 uppercase hex characters
   - `HR_DI_LIFETIME_` followed by 32 uppercase hex characters
3. Confirm the name is not `Personnel`, `master`, `model`, `msdb`, or `tempdb`.
4. On that same local instance, confirm `Personnel` is absent. If `Personnel` exists, stop. This recovery path is only for a disposable test instance.
5. Confirm the catalog is the unique leftover from the failed or crashed run. A missing `__HR_TEST_SQL_OWNER` / `__HR_DI_LIFETIME_OWNER` table, or a marker whose instance id does not match a live fixture, is consistent with an orphan. A matching live marker means a fixture still owns the catalog; do not drop it.
6. After those checks, drop only the verified unique name. Do not drop any other catalog. Do not reuse the leftover name for a later fixture run.
7. Re-query the instance and confirm the unique name is gone and `Personnel` is still absent.

The fixture itself will not perform this drop. Automatic cleanup without a verified marker remains forbidden.

## I-4 — SQL scanner hardening

`AssertSchemaBatchIsSafe` now rejects:

- `RESTORE` (`RESTORE DATABASE`, `RESTORE LOG`, and other `RESTORE` statements)
- `BACKUP` (`BACKUP DATABASE`, `BACKUP LOG`, and other `BACKUP` statements)
- `sp_detach_db`
- `sp_attach_db`
- `sp_attach_single_file_db`
- `OPENROWSET`
- `OPENDATASOURCE`
- `OPENQUERY`
- `sp_sqlexec`, in addition to the existing `EXEC` / `EXECUTE` / `sp_executesql` checks

Lexical form is checked first. Unclosed block comments, strings, bracket identifiers, and double-quoted identifiers fail closed. Nested `/* /* ... */ */` comments fail closed as ambiguous. `--` comments, `'...'` / `N'...'` strings with `''` escapes, and quoted identifiers are tokenized so a comment or string cannot hide a later real statement.

Catalog-qualified `Personnel` detection still covers quoted, unquoted, mixed-case, whitespace-split, comment-split, and 2/3/4-part names.

**Scanner boundary:** this checker is a fail-closed lexical scanner, not a complete T-SQL parser. It does not model the full SQL Server grammar, `GO n` repeat semantics, every dynamic-SQL encoding, or every catalog-switch idiom. Ambiguous or unclosed input is rejected. Future edits to `DbScript.sql` still need re-validation.

Adversarial tests cover comments, strings, identifiers, dynamic SQL, catalog-qualified `Personnel` names, backup/restore/attach/rowset constructs, and unclosed lexical forms. `CurrentDbScript_HasNoSurvivingUnsafeBatches` still passes on the current script.

## Static source and connection-string audit

`git diff --name-only ade90e9d007c3a48ad1e919ee18ca297de0e3fe2` for the implementation commit lists only the eight `HR.Tests/` files above.

Confirmed unchanged:

- `HR/`
- `HR.Core/`
- Recovery files
- `FeatureEnabled`
- application DI architecture / composition
- `HR/DB/` schema scripts

`HR.Tests` connection-string audit:

| Occurrence | Role |
| --- | --- |
| Operator `HR_TEST_SQL` / `HR_DI_LIFETIME_SQL` | Validated, including failover and alias checks, before connect |
| `BuildMasterConnection` / `BuildTestConnection` | Sanitize destinations, then force `master` or the generated disposable catalog |
| Negative safety-test strings | Rejection samples, including `Failover Partner`, remote aliases, and `Database=Personnel` |
| Dummy `Server=127.0.0.1,1;Database=unused` | Closed unused endpoint for offline lifetime tests |
| `DashboardTests` `PERSONNEL_CONNECTION` | Existing AuthSession override to the fixture-published disposable string |

Runtime DDL remains limited to `DisposableSqlCatalog` create/alter/drop of a quoted validated unique name. No fixture path drops, alters, or creates `Personnel`.

SQL environment variables were unset for the offline validation run.

## Build results

Release builds used `TreatWarningsAsErrors=true`.

| Command | Result |
| --- | --- |
| `dotnet build HR.Tests/HR.Tests.csproj -c Release -p:TreatWarningsAsErrors=true` | Succeeded. **0 Warning(s), 0 Error(s)** |
| `dotnet build -c Release -p:TreatWarningsAsErrors=true -p:EnableWindowsTargeting=true` | Succeeded. **0 Warning(s), 0 Error(s)** |

## Offline test counts

All SQL env vars and opt-in tokens were unset:

- `HR_TEST_SQL`
- `HR_TEST_SQL_OPT_IN`
- `HR_TEST_SQL_SERVER_IDENTITY`
- `HR_DI_LIFETIME_SQL`
- `HR_DI_LIFETIME_SQL_OPT_IN`
- `HR_DI_LIFETIME_SQL_SERVER_IDENTITY`
- `HR_PERSONNEL_CONNECTION`
- `PERSONNEL_CONNECTION`

Command:

`dotnet test HR.Tests/HR.Tests.csproj -c Release --no-build`

| Result | Count |
| --- | --- |
| Passed | 333 |
| Failed | 0 |
| Skipped | 26 |
| Total | 359 |

SQL tests: **NOT RUN**. The 26 skipped tests are the 16 legacy `AuthSession` SQL facts and the 10 `DiLifetimeSql` SQL facts. They skip because the opt-in tokens are unset. No SQL connection was opened.

### Focused tests

| Filter | Passed | Failed | Skipped | Total |
| --- | --- | --- | --- | --- |
| `SqlFixtureHardeningTests` | 62 | 0 | 0 | 62 |
| Combined `SqlFixtureHardeningTests` + `SqlFixtureSafetyTests` + `DiLifetimeSqlFixtureSafetyTests` | 134 | 0 | 0 | 134 |
| I-1 connection / failover / alias / Personnel catalog filters | 47 | 0 | 0 | 47 |
| N-1 isolation policy filters | 3 | 0 | 0 | 3 |
| I-3 marker / cleanup filters | 4 | 0 | 0 | 4 |
| I-4 scanner filters, including current `DbScript.sql` | 61 | 0 | 0 | 61 |

## Remaining findings from `DI-FIXTURE-SAFETY-INDEPENDENT-REVIEW.md`

Addressed by this task, with residual notes:

- **I-1** Failover Partner and listed aliases are now rejected. The separate `AssertServerIdentity` machine-check short-circuit, when the expected machine part is an allowlisted local host, was outside this task's I-1 scope and remains open.
- **I-3** Marker failure still refuses drop. Error messages now record catalog name, server identity, fingerprint, and state. Manual recovery remains an operator procedure.
- **I-4** The requested constructs are now rejected. The checker remains a scanner, not a full T-SQL parser.
- **N-1** Cross-collection parallelization is disabled by assembly, collection, and runner policy.

Still open or deferred from the independent review:

| ID | Status |
| --- | --- |
| I-2 | Partially resolved on the parent; crash leftovers remain D-2 |
| I-5 | Offline lifetime tests still prove disposal mainly on the HierarchyId failure path |
| I-6 | Offline cross-service tests still do not reach document/assessment collaborators |
| I-7 | Nested factory coverage remains EmployeeService-heavy |
| I-8 | UI creation-site audit remains a narrow source scan |
| I-10 | Safety tests still do not run live fixture initialize/dispose |
| I-11 | Parameterless production constructors still fall back to `Personnel` |
| I-12 | SQL collections still share one catalog for the process |
| D-1 | 26 SQL tests and live fixture initialize/dispose were not executed |
| D-2 | Abrupt testhost termination cannot guarantee drop |
| D-3 | Historical destructive commit `8c99691` remains on `origin/di/lifetime-tests-001` and must not be executed |
| D-4 | `GO n` and comment-on-GO-line cases remain approximated |

## Attestation

- No SQL Server or LocalDB connection was opened.
- No SQL script, migration, or schema command was executed.
- `Personnel` was not accessed.
- Recovery, `FeatureEnabled`, and application DI architecture were not modified.
- Commit `8c99691169a901b6937b412043aa31afba1832d1` was not executed.
- No existing branch or commit was modified.
- No pull request was created.
- No merge was performed.
