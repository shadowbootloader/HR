# DI fixture-hardening independent review — TASK-GROK-C-DI-FIXTURE-HARDENING-INDEPENDENT-REVIEW-003

| Field | Value |
| --- | --- |
| Repository | `https://github.com/shadowbootloader/HR` |
| Review type | Independent, read-only security and test-infrastructure review |
| Official recovery baseline / docs parent | `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` |
| Exact implementation target | `46e46f88c46c28d9622bd3df1debf78825737347` |
| Exact implementation parent | `ade90e9d007c3a48ad1e919ee18ca297de0e3fe2` |
| Previous independent review | `c3e0cd7f8b1e00bd40c0a3e202299b8209211fe2` (`docs/di-grok-c-review-002/DI-FIXTURE-SAFETY-INDEPENDENT-REVIEW.md`) |
| Implementation report | `3cd14d886308eedb7937e78f41fa6bbb1bea1331` (`docs/di-sql-fixture-hardening-002/DI-SQL-FIXTURE-HARDENING-REPORT.md`) |
| Hardened DI ancestor | `efce1222099447df2d2efaa723c230e63fc041a8` |
| Lifetime-test port | `b601c840901cad4c00b9f70b95b6a2e0de787db8` |
| Review branch | `docs/di-grok-c-review-003` based exactly on `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` |
| SQL execution | None. No SQL Server, no LocalDB, no migrations, no schema scripts, no `Personnel` access. |
| Verdict | **APPROVE WITH CONDITIONS** |
| First isolated LocalDB execution | **AUTHORIZED only when every condition in section 8 is satisfied; otherwise NOT AUTHORIZED** |

## Findings summary

| Class | Count | IDs |
| --- | --- | --- |
| BLOCKER | 0 | — |
| IMPORTANT | 10 | I-1 (residual machine-identity short-circuit), I-3 (residual leftover catalog), I-4 (residual scanner boundary), I-5, I-6, I-7, I-8, I-10, I-11, I-12 |
| DEFERRED | 4 | D-1, D-2, D-3, D-4 |
| **Open total** | **14** | |

Closed or reduced by `46e46f88` relative to the previous review of `ade90e9d`:

| ID | Previous status on `ade90e9d` | Status on `46e46f88` |
| --- | --- | --- |
| I-1 Failover Partner / aliases | Open residual of I-1 | **CLOSED** for failover, attach-file, aliases, MultiSubnetFailover, User Instance, ApplicationIntent=ReadOnly, Context Connection |
| I-1 machine-identity short-circuit | Open residual of I-1 | **STILL OPEN**, classified **IMPORTANT** |
| N-1 parallel collection isolation | Open | **CLOSED** |
| I-3 marker-failure handling | Open | **PARTIALLY RESOLVED**: fail-closed drop refusal retained; identity now recorded in the error. Leftover catalog remains **IMPORTANT** |
| I-4 scanner gaps for RESTORE/BACKUP/attach/rowset | Open residual of I-4 | **PARTIALLY RESOLVED**: requested constructs now rejected. Scanner-not-parser boundary remains **IMPORTANT** |

No fixture path on `46e46f88` drops, alters, or recreates `Personnel`. Approval remains conditional because live SQL initialize/dispose was not executed, leftover disposable catalogs remain possible after crash or marker failure, the schema checker is still a scanner, 26 SQL tests remain unexecuted, and parameterless production constructors still fall back to `Database=Personnel`.

---

## 1. Scope, method, and commit identity

All required commits were fetched with `git fetch --all --tags` and inspected with read-only `git show`, `git diff`, `git ls-tree`, `git grep`, `git rev-parse`, and `git merge-base`. The working tree stayed on `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` except for creation of this document. Target sources were read from git objects at `46e46f88c46c28d9622bd3df1debf78825737347`. The implementation report was used only as a claim list, then checked against source.

This review did not run `dotnet test`, did not open SQL connections, and did not execute schema scripts. `HR/DB/DbScript.sql` was decoded offline (UTF-16 LE BOM) and scanned for the constructs named in I-4.

| Commit | Role | Parent |
| --- | --- | --- |
| `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` | Official recovery baseline (merge) | `44f48dd7fbce96a3ca49103231f1f0858f84767b` and `49283b34f4f8c7d60c43c768eddd8b33b303d89f` |
| `b601c840901cad4c00b9f70b95b6a2e0de787db8` | Lifetime tests ported onto hardened DI baseline | `efce1222099447df2d2efaa723c230e63fc041a8` |
| `ade90e9d007c3a48ad1e919ee18ca297de0e3fe2` | SQL fixture safety remediation | `b601c840901cad4c00b9f70b95b6a2e0de787db8` |
| `46e46f88c46c28d9622bd3df1debf78825737347` | SQL fixture hardening (this target) | `ade90e9d007c3a48ad1e919ee18ca297de0e3fe2` |
| `3cd14d886308eedb7937e78f41fa6bbb1bea1331` | Implementation report | `46e46f88c46c28d9622bd3df1debf78825737347` |
| `c3e0cd7f8b1e00bd40c0a3e202299b8209211fe2` | Previous independent review | `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` |
| `8c99691169a901b6937b412043aa31afba1832d1` | Historical destructive DI fixture | `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` |

Verified identities:

- `git rev-parse 46e46f88c46c28d9622bd3df1debf78825737347^` = `ade90e9d007c3a48ad1e919ee18ca297de0e3fe2`
- `git rev-parse 3cd14d886308eedb7937e78f41fa6bbb1bea1331^` = `46e46f88c46c28d9622bd3df1debf78825737347`
- `git rev-parse c3e0cd7f8b1e00bd40c0a3e202299b8209211fe2^` = `e36eeb959af3db81482450ddf21d8c0f1d9a9c55`
- `git merge-base e36eeb95 46e46f88` = `e36eeb959af3db81482450ddf21d8c0f1d9a9c55`
- `git merge-base b601c840 46e46f88` = `b601c840901cad4c00b9f70b95b6a2e0de787db8`
- `8c99691` is **not** an ancestor of `46e46f88`. The only remote branch still containing it is `origin/di/lifetime-tests-001`.
- `origin/di/sql-fixture-safety-hardening-002` tip is `3cd14d88`, the docs-only successor of `46e46f88`.

### 1.1 Changed-file scope

`git diff --name-status ade90e9d007c3a48ad1e919ee18ca297de0e3fe2..46e46f88c46c28d9622bd3df1debf78825737347`:

| Status | Path |
| --- | --- |
| A | `HR.Tests/AssemblyInfo.cs` |
| M | `HR.Tests/DiLifetimeSqlFixture.cs` |
| M | `HR.Tests/DisposableSqlCatalog.cs` |
| M | `HR.Tests/EmployeeDepartmentFlowTests.cs` |
| M | `HR.Tests/HR.Tests.csproj` |
| A | `HR.Tests/SqlFixtureHardeningTests.cs` |
| M | `HR.Tests/SqlFixtureSafety.cs` |
| A | `HR.Tests/xunit.runner.json` |

That implementation commit changes **8 files, all under `HR.Tests/`**. Production `HR/`, `HR.Core/`, `HR/DB/`, Recovery paths, and `FeatureEnabled` are identical to `ade90e9d`.

`git diff --name-status b601c840901cad4c00b9f70b95b6a2e0de787db8..46e46f88c46c28d9622bd3df1debf78825737347` adds the earlier `ade90e9d` fixture files and still lists only `HR.Tests/` paths:

- `HR.Tests/AssemblyInfo.cs`
- `HR.Tests/DiLifetimeSqlFixture.cs`
- `HR.Tests/DiLifetimeSqlFixtureSafetyTests.cs`
- `HR.Tests/DiLifetimeSqlServerTests.cs`
- `HR.Tests/DisposableSqlCatalog.cs`
- `HR.Tests/EmployeeDepartmentFlowTests.cs`
- `HR.Tests/HR.Tests.csproj`
- `HR.Tests/SqlFixtureHardeningTests.cs`
- `HR.Tests/SqlFixtureSafety.cs`
- `HR.Tests/SqlFixtureSafetyTests.cs`
- `HR.Tests/SqlServerFixture.cs`
- `HR.Tests/xunit.runner.json`

`git diff --name-only e36eeb959af3db81482450ddf21d8c0f1d9a9c55..46e46f88c46c28d9622bd3df1debf78825737347` also lists production DI files. Those production diffs come from ancestors `2f03184` and `efce122`, which sit between `e36eeb95` and `b601c840`. They are the hardened DI baseline, not fixture-hardening work:

- `HR.Core/Services/Assessments/AssessmentService.cs`
- `HR.Core/Services/Data/DepartmentService.cs`
- `HR.Core/Services/Files/InterviewService.cs`
- UI pages/controls under `HR/`

`git diff --name-only efce1222099447df2d2efaa723c230e63fc041a8..46e46f88c46c28d9622bd3df1debf78825737347` outside `HR.Tests/` is only `docs/di-lifetime-tests-003/DI-LIFETIME-TEST-REPORT.md`. Production sources on `46e46f88` match `efce122`. `HR/DB/DbScript.sql` is identical to `e36eeb95`. No Recovery path and no `FeatureEnabled` source change appears in `e36eeb95..46e46f88`. `git grep FeatureEnabled` on `46e46f88` hits only documentation.

The implementation report commit `3cd14d88` adds only `docs/di-sql-fixture-hardening-002/DI-SQL-FIXTURE-HARDENING-REPORT.md`.

---

## 2. Verdict

**APPROVE WITH CONDITIONS**

`46e46f88` closes the four assigned hardening items far enough that a first isolated LocalDB run can be considered: failover and alternate destinations are rejected before connect, assembly parallelization is disabled, marker-write failure remains fail-closed with catalog identity in the error, and the schema scanner now rejects backup/restore/attach/rowset constructs.

Conditions that remain in force are listed in section 8. Until that authorized live run proves create, schema apply, marker write, and owned drop, this approval covers fixture **safety of the code**, not live SQL correctness.

**First isolated LocalDB execution is AUTHORIZED only when every condition in section 8 is satisfied. If any condition is unmet, LocalDB execution is NOT AUTHORIZED.**

---

## 3. Mandatory checks

### 3.1 Exact ancestry and production scope

Confirmed:

- Parent of `46e46f88` is exactly `ade90e9d`.
- `46e46f88` changes only the eight `HR.Tests/` files listed above.
- The chain `b601c840..46e46f88` changes only `HR.Tests/`.
- The chain `e36eeb95..46e46f88` includes earlier DI production edits from `2f03184`/`efce122`. Those edits are outside the fixture-hardening commits.
- Recovery files, `FeatureEnabled`, application DI architecture, and `HR/DB/` were not modified by `ade90e9d` or `46e46f88`.

Historical destructive fixtures remain off this ancestry:

- `b601c840:HR.Tests/SqlServerFixture.cs` lines 14–37 still opt in on any non-empty `HR_TEST_SQL` and execute `DROP DATABASE Personnel` / `CREATE DATABASE Personnel`.
- `8c99691:HR.Tests/DiLifetimeSqlFixture.cs` lines 69–87 still drop and recreate `Personnel`.
- Neither commit is the tree under review. Operators must not execute `origin/di/lifetime-tests-001` or parent `b601c840` `SqlServerFixture`.

### 3.2 I-1 — Failover Partner and connection-string aliases

**Assigned failover/alias work: CLOSED on `46e46f88`.**

Parent `ade90e9d` `ValidateConfiguredConnection` checked `DataSource`, `AttachDBFilename`, and catalog only. `BuildMasterConnection` / `BuildTestConnection` copied the configured builder and overwrote `InitialCatalog` (and MARS on the test string). `FailoverPartner` was never read.

On `46e46f88`, `ValidateConfiguredConnection` (`HR.Tests/SqlFixtureSafety.cs` lines 122–143) parses the string and calls `ValidateConnectionDestinations` (lines 150–194) before any fixture connection is built.

`ValidateConnectionDestinations` rejects, before connect:

| Check | Lines | Rejected input |
| --- | --- | --- |
| Context Connection | 154–157, 226–235 | key present and true |
| Empty DataSource when required | 159–162 | missing server |
| Local allowlist | 164–165, 237–292 | remote / non-allowlisted `DataSource` |
| `FailoverPartner` | 167–171 | any non-empty value, including `Failover Partner=` |
| `AttachDBFilename` | 173–176 | `AttachDbFilename` and `Initial File Name` (builder alias) |
| `UserInstance` | 178–181 | `User Instance=true` |
| `MultiSubnetFailover` | 183–187 | `MultiSubnetFailover=true` |
| `ApplicationIntent.ReadOnly` | 189–193 | secondary routing |

Comment at lines 146–148 records that `SqlConnectionStringBuilder` maps `Server`, `Data Source`, `Addr`, `Address`, and `Network Address` onto `DataSource`, and maps `Initial File Name` onto `AttachDBFilename`. `ValidateConfiguredConnection` then reads `builder.DataSource` through `ValidateLocalDataSource`, so those aliases share the same allowlist.

Allowlisted hosts remain exact-match, case-insensitive (`IsAllowlistedLocalHost` lines 968–976): `localhost`, `127.0.0.1`, `::1`, `(local)`, `.`. LocalDB is accepted only as `(localdb)\InstanceName` with instance regex `^[A-Za-z0-9][A-Za-z0-9_-]{0,127}$` (lines 42–44, 272–279). `(localdb)` alone is rejected.

`BuildMasterConnection` (lines 302–320) and `BuildTestConnection` (lines 322–343):

1. Re-validate the configured string.
2. Call `ParseAndSanitizeConfiguredConnection` (lines 196–212), which validates destinations, clears unvalidated keys, then re-validates.
3. Force `InitialCatalog` to `master` or the generated disposable name.
4. Call `ClearUnvalidatedDestinations` again (lines 214–224): empty `FailoverPartner` and `AttachDBFilename`, `UserInstance=false`, `MultiSubnetFailover=false`, `Context Connection=false` when present, and `ApplicationIntent=ReadWrite` if it was ReadOnly.
5. Re-validate destinations and throw if failover, attach-file, context connection, or MultiSubnetFailover survived sanitization.

`AssertTestConnectionString` (lines 345–365) repeats destination checks on the published test string, requires a prefix-validated catalog, and rejects a remaining `FailoverPartner`.

Negative tests in `HR.Tests/SqlFixtureHardeningTests.cs` never open a `SqlConnection`:

- `FailoverPartner_IsRejectedBeforeAnyConnection` (lines 14–39) covers `Failover Partner=prod-sql,1433`, `FailoverPartner=prod-sql`, `Failover Partner=localhost`, and `Failover Partner=10.0.0.8`, and asserts rejection in `ValidateConfiguredConnection`, `EvaluateSetup`, `BuildMasterConnection`, and `BuildTestConnection`.
- `UnsafeConnectionAliasesAndDestinations_AreRejectedBeforeAnyConnection` (lines 41–64) covers `Addr=prod-sql`, `Address=sql.example.com`, `Network Address=10.0.0.8,1433`, `Data Source=SERVER01\SQLEXPRESS`, `Initial File Name`, `AttachDbFilename`, `Context Connection=true`, `MultiSubnetFailover=True`, `User Instance=True`, and `ApplicationIntent=ReadOnly`.
- `BuiltConnections_CannotPreserveFailoverOrAttachDestinations` (lines 66–77) asserts sanitized master and test strings.

`Context Connection=true` is also fail-closed if `Microsoft.Data.SqlClient` refuses to parse it: `ValidateConfiguredConnection` wraps parse failure as `SQL test connection string is invalid.` (lines 124–132).

**I-1 failover/alias finding from the previous review is closed.** The separate `AssertServerIdentity` machine-mismatch short-circuit is investigated in section 3.5 and remains open.

### 3.3 N-1 — Parallel collection isolation

**N-1: CLOSED on `46e46f88`.**

Parent `ade90e9d` declared:

- `[CollectionDefinition("AuthSession")]` with no parallelization flag (`EmployeeDepartmentFlowTests.cs` line 201 on the parent)
- `[CollectionDefinition("DiLifetimeSql")]` with no parallelization flag (`DiLifetimeSqlFixture.cs` line 89 on the parent)
- no `HR.Tests/AssemblyInfo.cs`
- no `HR.Tests/xunit.runner.json`
- `HR.Tests/HR.Tests.csproj` with no runner-config copy

xUnit v2 default parallel mode is `collections`: tests inside one collection run sequentially, and different collections may run in parallel. `AuthSession` and `DiLifetimeSql` mutate process-wide `HR_FILE_STORAGE` (`DiLifetimeSql.UseTempStorage`, `HR.Tests/DiLifetimeSqlFixture.cs` lines 58–63 and 140; many `AuthSession` SQL tests). `DashboardFlowTests.MaterializedSnapshot_StaysReadable_AfterTheOwningContextIsDisposed` sets process-wide `PERSONNEL_CONNECTION` (`HR.Tests/DashboardTests.cs` lines 196–197 and 238). Parallel collections could race those variables.

`46e46f88` now sets three independent controls:

1. `HR.Tests/AssemblyInfo.cs` line 6: `[assembly: CollectionBehavior(DisableTestParallelization = true)]`. In xUnit v2 this selects parallel mode `none`: tests in the assembly run sequentially.
2. `HR.Tests/EmployeeDepartmentFlowTests.cs` line 201: `[CollectionDefinition("AuthSession", DisableParallelization = true)]`.
3. `HR.Tests/DiLifetimeSqlFixture.cs` line 89: `[CollectionDefinition("DiLifetimeSql", DisableParallelization = true)]`.
4. `HR.Tests/xunit.runner.json` lines 1–4: `"parallelizeAssembly": false`, `"parallelizeTestCollections": false`.
5. `HR.Tests/HR.Tests.csproj` lines 27–31: `CopyToOutputDirectory` = `PreserveNewest` for `xunit.runner.json`.

xUnit documentation states that `DisableParallelization = true` on a collection means that collection will not run in parallel against any other test, and that `DisableTestParallelization = true` disables all parallelization in the assembly. `parallelizeTestCollections: false` is the runner-config equivalent. The compiled assembly attribute is the control that does not depend on file copy. The copied `xunit.runner.json` is an additional runner-level control. `HR.Tests` uses xUnit 2.9.3 (`HR.Tests.csproj` line 14), so the v2 `CollectionBehavior` attribute is the matching API.

Presence tests:

- `SqlFixtureHardeningTests.AuthSessionAndDiLifetimeSql_DisableParallelization` (lines 79–94) reflects the assembly attribute and both collection definitions.
- `XunitRunnerConfig_DisablesCollectionParallelization` (lines 96–104) requires the copied output file and both JSON flags false.
- `SourceCollections_DeclareDisableParallelization` (lines 106–116) checks source text.

This review did not execute those tests. Source inspection shows the attributes and copy item are present on `46e46f88`. With assembly parallelization disabled, `AuthSession` cannot race `DiLifetimeSql` or uncollected tests on process-wide environment variables.

N-1 residual note, not a reopening: the hardening tests prove attribute and file presence. They do not run two collections concurrently and observe serialization. That runtime observation is unnecessary once `DisableTestParallelization = true` is compiled into the assembly, provided the runner honors xUnit v2 collection behavior. Operators must not override parallelization with a custom runsettings file that re-enables it.

### 3.4 I-3 — Ownership-marker failure after `CREATE DATABASE`

**I-3: PARTIALLY RESOLVED. Fail-closed drop refusal is retained. Leftover unique catalogs remain IMPORTANT.**

`DisposableSqlCatalog.InitializeAsync` (`HR.Tests/DisposableSqlCatalog.cs` lines 37–76):

1. Validates the configured connection and expected identity (lines 39–40).
2. Opens `master`, asserts the open catalog, reads server identity, and aborts if `Personnel` exists (lines 45–48, 137–169).
3. Creates a unique name, validates it, and aborts on collision **before** create (lines 50–52).
4. Executes `CREATE DATABASE` of the quoted validated name (line 54) and sets `_createdByThisFixture = true` (line 55).
5. Builds the test connection and writes the ownership marker inside a try/catch (lines 57–72). Marker write sets `_ownershipMarkerWritten = true` only after the insert succeeds (`WriteOwnershipMarkerAsync` lines 183–211).
6. Schema apply and self-assessment seed run only after the marker succeeds (lines 74–75).

If `BuildTestConnection` or `WriteOwnershipMarkerAsync` throws after create, `InitializeAsync` wraps the failure in `DescribeMarkerWriteFailure` (lines 64–71; `SqlFixtureSafety.cs` lines 549–566). That message records:

- the created database name
- expected server identity
- stored server fingerprint
- `createdByThisFixture=True`
- `ownershipMarkerWritten=False`
- that the catalog was left untouched
- the underlying marker failure text

`DisposeAsync` (lines 78–135) now refuses drop immediately when `_ownershipMarkerWritten` is false (lines 92–102) and throws `DescribeCleanupRefusal` (lines 527–547) with the same identity fields. `AssertCleanupTarget` (lines 480–506) still requires both `createdByThisFixture` and `ownershipMarkerWritten`. Ownership proof was not weakened: automatic drop without a verified marker remains forbidden.

Cleanup stages:

| Stage | State | Behavior |
| --- | --- | --- |
| Before create | `_createdByThisFixture == false` | `DisposeAsync` returns immediately (lines 80–81). |
| `CREATE DATABASE` throws | flag still false | No drop. If the server created the catalog but the client saw failure, the unique name can remain; cleanup will not drop it. |
| After create, before marker | created true, marker false | Drop refused. Leftover unique `HR_TEST_*` / `HR_DI_LIFETIME_*` catalog remains. |
| After marker, during schema/tests/teardown | marker true | Identity, fingerprint, and marker are re-checked, then only the owned quoted name is dropped (lines 111–127). |
| Abrupt testhost termination | `DisposeAsync` never runs | Leftover unique catalog (D-2). |

Focused tests:

- `MarkerWriteFailure_RecordsCatalogIdentityAndLeavesDropRefused` (`SqlFixtureHardeningTests.cs` lines 118–147)
- `MissingOrForeignMarker_StillRefusesDrop` (lines 149–172)
- Parent `OwnershipMarker_FailClosed_WhenMissingMismatchedOrForeign` (`SqlFixtureSafetyTests.cs` lines 154–169)
- Parent `CleanupTarget_RequiresOwnedPrefixedDatabaseAndMarker` (`DiLifetimeSqlFixtureSafetyTests.cs` lines 93–107)

These tests exercise message helpers and guard predicates. They do not run live `InitializeAsync` after a forced marker failure (I-10 / D-1).

Operator recovery for an orphaned disposable catalog is an operator procedure. The fixture itself will not drop an unmarked catalog. Exact steps are in section 6.

### 3.5 Residual I-1 — `AssertServerIdentity` machine-mismatch short-circuit

**Severity: IMPORTANT. Not a BLOCKER for a first isolated LocalDB run that meets section 8. Not DEFERRED, because the predicate is live code on the initialize and cleanup path.**

`AssertServerIdentity` on `46e46f88` is byte-for-byte the same predicate as on `ade90e9d`. `46e46f88` did not change it. Current location: `HR.Tests/SqlFixtureSafety.cs` lines 423–469.

Line-by-line:

1. Lines 430–434: expected identity must be non-empty length ≥ 2; `@@SERVERNAME` and `MachineName` must be non-empty. Null `ServerName` is allowed.
2. Lines 436–445: expected identity, after trim/upper and optional `tcp:`/`lpc:` strip (`NormalizeIdentity` lines 394–407), must equal normalized `@@SERVERNAME` **or** `SERVERPROPERTY('ServerName')`. If neither matches, identity fails **before** the machine check.
3. Lines 447–456: machine check. Throw only when **all** of the following are true:
   - `MachineName` ≠ machine part of expected identity
   - `MachineName` ≠ machine part of `@@SERVERNAME`
   - `MachineName` is **not** an allowlisted local host (`localhost`, `127.0.0.1`, `::1`, `(local)`, `.`)
   - machine part of expected identity is **not** an allowlisted local host
4. Lines 458–468: instance check runs only when `InstanceName` is non-empty **and** expected identity contains `\instance`.

The short-circuit is the last two disjuncts of the machine `if`. A machine mismatch is ignored when either the actual machine name or the expected machine part is an allowlisted local host string.

When it triggers:

| Scenario | DataSource allowlist | Name match | Machine short-circuit |
| --- | --- | --- | --- |
| Intended LocalDB run: `HR_TEST_SQL=Server=(localdb)\MSSQLLocalDB;...` and identity = actual `@@SERVERNAME`, typically `COMPUTER\MSSQLLocalDB` | Passes `(localdb)\InstanceName` | Passes if operator copied `@@SERVERNAME` / `ServerName` | Usually unused: `MachineName` is the Windows computer name and matches the machine part of `@@SERVERNAME` |
| Operator sets identity to `localhost` while LocalDB `@@SERVERNAME` is `COMPUTER\MSSQLLocalDB` | Passes | **Fails** at lines 442–445 | Not reached |
| `@@SERVERNAME` or `ServerName` has been set to `localhost`, `.`, `(local)`, `127.0.0.1`, or `::1`, and the operator supplies that same string | Passes if DataSource is allowlisted | Passes | **Triggers**: expected machine part is allowlisted, so a differing `MachineName` is ignored |
| Loopback TCP `localhost,1433` or `127.0.0.1,1433` that is actually an SSH tunnel, port forward, or hosts-file redirect to another SQL Server | **Passes**, because the allowlist inspects the connection host, not the process that answers | Passes only if the operator supplies the answering server’s `@@SERVERNAME` / `ServerName` | If that identity’s machine part is a real computer name, the short-circuit does **not** fire; the machine check then requires `MachineName` to match that computer name or `@@SERVERNAME` machine part. If the operator instead uses a rewritten local alias as identity, the short-circuit **does** fire |
| Named pipe / `(local)` / `.` on the same Windows machine | Passes | Depends on supplied identity | Same rules as above |

Exploitability on a real isolated LocalDB run:

- The intended LocalDB path uses `(localdb)\InstanceName` and an identity equal to the instance `@@SERVERNAME`. That path does not need the short-circuit. The short-circuit is not the LocalDB success path.
- `(localdb)` is **not** in `IsAllowlistedLocalHost`. Supplying identity `(localdb)\MSSQLLocalDB` does not by itself arm the expected-machine short-circuit.
- The short-circuit becomes relevant when identity is a local alias that also matches `@@SERVERNAME`/`ServerName`. A sysadmin can rewrite `@@SERVERNAME`. Combined with a loopback tunnel, that is an identity-control gap.
- Even if the short-circuit accepts the server, `ReadAndAssertServerAsync` still probes `DB_ID(N'Personnel')` (`DisposableSqlCatalog.cs` lines 149, 163–167) and refuses setup if `Personnel` exists. Drop still requires a unique validated name and a matching ownership marker. The short-circuit cannot make the fixture drop `Personnel`.
- The remaining impact is connecting fixture create/drop to a server whose machine identity was not independently proven, after the operator already opted in and supplied a matching server name.

Classification:

- **BLOCKER** would require a demonstrated path on `46e46f88` that drops, alters, or opens `Personnel`, or that lets an un-opted-in run create catalogs. The short-circuit does not do that.
- **DEFERRED** would fit a documentation-only or future-parser concern. This predicate executes on every opted-in initialize and cleanup.
- **IMPORTANT** is the correct class: residual identity weakness, condition the live run (require real `@@SERVERNAME`, forbid tunnels/port forwards/hosts-file redirects, forbid identity values `localhost` / `.` / `(local)` / `127.0.0.1` / `::1`), and do not treat it as a reason to keep an isolated LocalDB instance with no `Personnel` permanently unauthorized.

`SqlFixtureSafetyTests.ServerIdentity_MatchAndMismatch_AreDistinguished` (lines 140–151) covers match, mismatch, empty machine name, and fingerprint change. It does not cover the short-circuit.

### 3.6 I-4 — SQL scanner

**Assigned scanner work: PARTIALLY RESOLVED. Requested constructs are now rejected. The checker remains a fail-closed scanner, not a T-SQL parser. Residual I-4 stays IMPORTANT.**

`AssertSchemaBatchIsSafe` (`SqlFixtureSafety.cs` lines 618–637):

1. Validates the owned database name.
2. Calls `AssertSqlLexicalFormIsClosed` (lines 639–779): unclosed `--` is not applicable; unclosed `/* */`, `'...'`, `[...]`, and `"..."` fail closed; nested `/* /* ... */ */` fails closed as ambiguous.
3. Strips comments, then comments and strings.
4. Rejects database-level mutation, `USE`, unsafe dynamic SQL, catalog-qualified `Personnel`, backup/restore/attach/detach, and remote rowset constructs.

New detectors:

- `ContainsBackupRestoreOrAttachDetach` (lines 1240–1245): `\bRESTORE\b`, `\bBACKUP\b`, `\bsp_detach_db\b`, `\bsp_attach_db\b`, `\bsp_attach_single_file_db\b`
- `ContainsRemoteRowsetConstruct` (lines 1247–1250): `\bOPENROWSET\b`, `\bOPENDATASOURCE\b`, `\bOPENQUERY\b`
- `ContainsUnsafeDynamicSql` (lines 1252–1280): `sp_executesql`, `sp_sqlexec`, `EXEC(` / `EXEC @` / `EXEC '` / `EXEC N'`, and any `EXEC` other than `sys.sp_addextendedproperty`

Those backup/restore and rowset checks run on both `stripped` (comments and strings removed) **and** `withoutComments` (strings retained) (lines 629–632). The practical effect is fail-closed over-rejection: a forbidden token inside a string or bracket identifier is still rejected. `SqlFixtureHardeningTests.ForbiddenTokensInsideStringsOrIdentifiers_AreStillRejectedFailClosed` (lines 204–220) documents that behavior. Comment-only `RESTORE` remains allowed (`SafeBatch_WithCommentOnlyKeywords_IsAccepted` lines 271–283).

Catalog-qualified `Personnel` detection (`ContainsProductionCatalogReference` lines 1282–1307) still tokenizes quoted and unquoted identifiers and flags `Personnel` when adjacent to `.` or preceded by `USE` / `CREATE|ALTER|DROP DATABASE`. Tests cover mixed case, whitespace, comment splits, and 2/3/4-part names (`SqlFixtureHardeningTests.cs` lines 236–254; `SqlFixtureSafetyTests.cs` lines 114–128). `PersonnelCode` is not treated as a catalog (`SqlFixtureSafetyTests.cs` lines 130–138; `SqlFixtureHardeningTests.cs` lines 280–282).

Adversarial coverage added in `SqlFixtureHardeningTests.cs`:

| Area | Test | Lines |
| --- | --- | --- |
| RESTORE / BACKUP / detach / attach / rowset | `BackupRestoreAttachAndRowsetConstructs_AreRejected` | 174–190 |
| Comment-obfuscated or nested comments | `CommentObfuscatedOrNestedBackupRestore_FailsClosed` | 192–202 |
| Tokens inside strings/identifiers | `ForbiddenTokensInsideStringsOrIdentifiers_AreStillRejectedFailClosed` | 204–220 |
| Dynamic SQL and OPENROWSET | `DynamicSqlAndRemoteRowset_AreRejected` | 222–234 |
| Catalog-qualified Personnel | `CatalogQualifiedPersonnelNames_AreRejected` | 236–254 |
| Unclosed strings/comments/identifiers | `UnclosedLexicalForms_FailClosed` | 256–269 |

`SplitSqlBatches` now also calls `AssertSqlLexicalFormIsClosed` first (line 570).

Offline decode of current `HR/DB/DbScript.sql` at `46e46f88`:

- 3718 lines, 873 plain `GO` separators, 0 `GO n`
- 0 occurrences of `RESTORE`, `BACKUP`, `sp_detach_db`, `sp_attach_db`, `sp_attach_single_file_db`, `OPENROWSET`, `OPENDATASOURCE`, `OPENQUERY`, `sp_sqlexec`, `sp_executesql`
- Remaining `Personnel` catalog statements are the known setup batches (`CREATE DATABASE [Personnel]`, `ALTER DATABASE [Personnel]`, `USE [Personnel]`, `EXEC [Personnel].[dbo].[sp_fulltext_database]`, `EXEC sys.sp_db_vardecimal_storage_format N'Personnel'`, final `ALTER DATABASE [Personnel] SET READ_WRITE`)
- Other `EXEC` batches are `sys.sp_addextendedproperty`

`CurrentDbScript_HasNoSurvivingUnsafeBatches` (`SqlFixtureSafetyTests.cs` lines 233–249) still encodes the current-script claim. This review did not execute that xUnit fact. Independent token grep found none of the newly forbidden constructs in the current script.

Scanner limitations, stated honestly:

- This is a lexical scanner, not a complete T-SQL parser. It does not model the full SQL Server grammar.
- `GO n` is consumed as one separator; the batch is not repeated (D-4). Current `DbScript.sql` uses plain `GO` only.
- `GO -- comment` is not a separator (`IsGoBatchSeparator` lines 1147–1181).
- Dynamic SQL built from `CHAR()`, hex, concatenation that is not `EXEC(`, or `sp_executesql` synonyms beyond the listed names is not fully modeled. Common `EXEC` / `sp_executesql` / `sp_sqlexec` forms are rejected.
- A 1-part `FROM Personnel` is not flagged unless adjacent to `.` or a `USE`/`DATABASE` keyword. In T-SQL that is a table in the current catalog. `USE Personnel` is rejected separately.
- Linked-server four-part names that do not contain the token `Personnel` are outside the catalog detector. `OPENQUERY` is now rejected.
- Fail-closed over-rejection of tokens inside strings can reject a future script that mentions `BACKUP` in a string literal.
- Future edits to `DbScript.sql` still need re-validation.

Present-script exploitability is low because the current script contains none of the newly detected constructs and surviving `Personnel` setup batches are skipped. Residual I-4 remains IMPORTANT because a future script could still hide an unmodeled construct, and live schema apply has not been executed.

### 3.7 I-5, I-6, I-7, I-8, I-10, I-11, I-12

These findings were re-evaluated against `46e46f88`. None of them is a BLOCKER for a first isolated LocalDB run. Several remain conditions or coverage gaps.

| ID | Status on `46e46f88` | Blocks first isolated LocalDB run? | Evidence |
| --- | --- | --- | --- |
| I-5 | **STILL OPEN**, IMPORTANT | No. Coverage gap, not a Personnel route. | Offline lifetime tests still use `DiLifetimeSupport.DummySql` = `Server=127.0.0.1,1;Database=unused;...` (`HR.Tests/DiLifetimeSupport.cs` lines 13–14). `DiLifetimeNestedOperationTests.NestedSearch_ReusesTheOuterOperationContext` (`HR.Tests/DiLifetimeNestedOperationTests.cs` lines 10–18) still proves disposal on the HierarchyId failure path. Successful persistence lives in the 10 unexecuted `DiLifetimeSqlServerTests`. |
| I-6 | **STILL OPEN**, IMPORTANT | No. | `DiLifetimeCrossServiceTests` remain offline (`HR.Tests/DiLifetimeCrossServiceTests.cs` lines 9–18, DummySql at lines 66 and 87). Shared-transaction proof is still in unexecuted `DiLifetimeSqlServerTests.Create_SharesOneContextAndOneTransaction_WithDocumentLinkAndAssessmentServices` (lines 122–132). |
| I-7 | **STILL OPEN**, IMPORTANT | No. | Nested AsyncLocal coverage remains EmployeeService-heavy (`DiLifetimeNestedOperationTests.cs` lines 10–18; SQL nested search at `DiLifetimeSqlServerTests.cs` lines 54–60). `efce122` `UiCreationSiteAuditTests` and `DiFinalizationFactoryLifetimeTests` are present. Nested `DepartmentService` reuse is still outside the lifetime suite. |
| I-8 | **STILL OPEN**, IMPORTANT | No. | `UiCreationSiteAuditTests.UiRoots` remain `HR/Pages`, `HR/Controls`, `HR/App.xaml.cs`, `HR/Composition` (lines 10–16). `ProfileCompletenessOwnedContext_IsDisposedWithTheReader` still constructs the parameterless reader (lines 123–129). |
| I-10 | **STILL OPEN**, IMPORTANT | Conditions the run: live initialize/dispose is unproven. Does not by itself make the code unsafe. | Safety tests still never call live `DisposableSqlCatalog.InitializeAsync` / `DisposeAsync`. New hardening tests are offline predicate/message checks. |
| I-11 | **STILL OPEN**, IMPORTANT | Conditions the run. See section 3.8. Does not block if `PERSONNEL_CONNECTION` is controlled and the isolated instance has no `Personnel`. | Parameterless constructors remain. `PersonnelConnection.Fallback` is still `Server=.;Database=Personnel;...` (`HR.Core/Data/PersonnelConnection.cs` lines 11–12). `HR/appsettings.json` still contains the same Personnel string. |
| I-12 | **STILL OPEN**, IMPORTANT | No. Shared catalog is an isolation/quality issue inside one collection. | `SuccessfulIndependentReads_UseAndDisposeSeparateContexts` still asserts a unique created id (`DiLifetimeSqlServerTests.cs` lines 26–39). The collection still shares one catalog. `EmployeeDepartmentFlowTests.cs` line 191 still uses personnel code `P100`. |

I-11 detail, including whether the 26 SQL tests can fall back to `Personnel`, is in the next section.

### 3.8 Connection-route audit for the 26 SQL tests

`git grep [SkippableFact]` on `46e46f88:HR.Tests` finds exactly **26** SQL facts: 16 legacy `AuthSession` facts and 10 `DiLifetimeSql` facts.

Legacy 16:

| File | Count | Connection used after skip |
| --- | --- | --- |
| `AssignmentTests.cs` | 3 | `_sql.PersonnelConnection` with explicit `UseSqlServer` |
| `AuthFlowTests.cs` | 1 | `_sql.PersonnelConnection` |
| `DashboardTests.cs` | 2 | one explicit `_sql.PersonnelConnection`; one parameterless path after env override |
| `DepartmentRulesTests.cs` | 1 | `_sql.PersonnelConnection` |
| `DirectManagerTests.cs` | 1 | `_sql.PersonnelConnection` |
| `EmployeeDeleteTests.cs` | 1 | `_sql.PersonnelConnection` |
| `EmployeeDepartmentFlowTests.cs` | 1 | `_sql.PersonnelConnection` |
| `EmployeeFileFlowTests.cs` | 1 | `_sql.PersonnelConnection` |
| `EmployeeFormFieldTests.cs` | 1 | `_sql.PersonnelConnection` |
| `InterviewTests.cs` | 1 | `_sql.PersonnelConnection` |
| `LeaveTests.cs` | 1 | `_sql.PersonnelConnection` |
| `LookupSeedTests.cs` | 1 | `_sql.PersonnelConnection` |
| `PhotoSelfAssessmentUpdateTests.cs` | 1 | `_sql.PersonnelConnection` |

DI lifetime 10: all in `DiLifetimeSqlServerTests.cs`. Each calls `DiLifetimeSql.RequireConnectionAsync()`, then `DiLifetimeSql.CreateFactory()` / `DiLifetimeSql.Open(connection)`. Those helpers call `DiLifetimeSqlSafety.AssertTestConnectionString` (`DiLifetimeSqlFixture.cs` lines 48, 75, 82), which requires an `HR_DI_LIFETIME_` catalog and re-checks destinations.

Fixture publication path:

- Legacy fixture reads only `HR_TEST_SQL_OPT_IN`, `HR_TEST_SQL`, `HR_TEST_SQL_SERVER_IDENTITY` (`SqlServerFixture.cs` lines 25–29).
- DI fixture reads only `HR_DI_LIFETIME_SQL_OPT_IN`, `HR_DI_LIFETIME_SQL`, `HR_DI_LIFETIME_SQL_SERVER_IDENTITY` (`DiLifetimeSqlFixture.cs` lines 109–112).
- `HR_TEST_SQL` alone cannot start setup (`EvaluateSetup` lines 67–68; `SqlServerFixture.cs` lines 39–44).
- After initialize, `SqlServerFixture.PersonnelConnection` is the disposable catalog string, then `AssertTestConnectionString` requires an `HR_TEST_` name (lines 56–58). The property name is historical; the catalog is never `Personnel`.
- There is no `HR_PERSONNEL_CONNECTION` variable in the fixture or production resolver. Production uses `PERSONNEL_CONNECTION` (`PersonnelConnection.EnvironmentVariable`, line 9).

`PersonnelConnection.Resolve()` (`HR.Core/Data/PersonnelConnection.cs` lines 14–46):

1. `PERSONNEL_CONNECTION` if set
2. else `appsettings.json` next to `AppContext.BaseDirectory`, key `ConnectionStrings:Personnel`
3. else Fallback `Server=.;Database=Personnel;Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=True`

`HR.Tests` does not copy `HR/appsettings.json`. A testhost whose base directory lacks that file therefore falls through to Fallback when `PERSONNEL_CONNECTION` is unset. Fallback targets `Server=.` and catalog `Personnel`.

Parameterless constructors that call `new PersonnelDbContext()` and therefore `OnConfiguring` → `PersonnelConnection.Resolve()`:

- `PersonnelDbContext()` (`HR.Core/Data/PersonnelDbContext.cs` lines 9–24)
- `DepartmentService()` (line 38), `EmployeeService()` (line 37), `GeoService()` (line 33)
- `DashboardService(db = null)`, `AuthService(db = null)`, `AssessmentService(db = null)`, `InterviewService(db = null)`, `LeaveService(db = null)`, `ProfileCompletenessReader(db = null)`

Audit of the 26 SQL tests:

- 15 of the 16 legacy facts open `PersonnelDbContext` with explicit `UseSqlServer(_sql.PersonnelConnection, ...)`. They do not call `Resolve()`.
- The remaining legacy fact, `DashboardTests.MaterializedSnapshot_StaysReadable_AfterTheOwningContextIsDisposed` (lines 192–239), **does** invoke parameterless constructors: `new DashboardService()` (line 200) and `new ProfileCompletenessReader()` (line 210). It first sets `PERSONNEL_CONNECTION` to `_sql.PersonnelConnection` (lines 196–197) and restores the previous value in `finally` (line 238). After a successful fixture initialize, `_sql.PersonnelConnection` is the disposable `HR_TEST_*` string, already asserted by `AssertTestConnectionString`. With N-1 closed, another collection cannot clear that variable mid-test.
- All 10 DI SQL facts use the fixture connection through `AssertTestConnectionString`. They do not construct parameterless services.

Could a SQL fact accidentally call `PersonnelConnection.Resolve()` and hit `Personnel`?

- If `DashboardTests` ran with `IsAvailable == true` and the env override failed to apply, `Resolve()` would use Fallback `Server=.;Database=Personnel`. The test sets the override before constructing the services. Operators must still start with `PERSONNEL_CONNECTION` unset, and must not point `.` at an instance that contains `Personnel`.
- If the fixture published a string whose catalog was `Personnel`, `AssertTestConnectionString` would throw before `IsAvailable` becomes true (`SqlServerFixture.cs` lines 56–59). Collection tests skip or fail before the Dashboard override.
- `AuthFlowTests` constructs `new AuthService(db)` with an explicit context (line 27), not the parameterless constructor.

Other tests that run in the same process during a full `dotnet test`, and that are **not** among the 26 SQL facts:

- `EmployeeServiceFactoryLifetimeTests.ParameterlessConstructor_OwnsItsContext_AndUseAfterDisposeThrows` (`HR.Tests/EmployeeServiceFactoryLifetimeTests.cs` lines 73–79) constructs `new EmployeeService()`, which constructs `new PersonnelDbContext()`. The test disposes immediately and then expects `ObjectDisposedException` from `GetAllAsync()`. Construction configures the fallback string; the test does not query.
- `DiFinalizationFactoryLifetimeTests.DepartmentParameterlessConstructor_OwnsItsContext_AndUseAfterDisposeThrows` (lines 232–237) does the same with `new DepartmentService()`.
- `UiCreationSiteAuditTests.ProfileCompletenessOwnedContext_IsDisposedWithTheReader` (lines 123–129) constructs `new ProfileCompletenessReader()`, disposes, then expects `ObjectDisposedException`.
- `AppCompositionFactoryTests` and `DiLifetimeContextOwnershipTests.CompositionRootFactory_CreatesIndependentContexts_ForEmployeeServiceOperations` call `AppComposition.Build()`, which configures `PersonnelConnection.Resolve()` (`HR/Composition/AppComposition.cs` lines 26–31). Those tests create contexts and assert `ConnectionState.Closed` or independent instances. They do not open a query.

Those offline parameterless constructions are an I-11 residual: they resolve the Personnel fallback string. They are not one of the 26 SQL facts, and the cited tests dispose before querying. A first LocalDB run of the full suite still loads them in the same process. Condition: the machine used for the run must not treat an accidental open of `Server=.;Database=Personnel` as acceptable. Prefer an isolated Windows account / machine whose default `.` instance is the disposable LocalDB or is absent, and keep `PERSONNEL_CONNECTION` unset except for the Dashboard test’s temporary override.

Local `TrackingContext` types in factory-lifetime tests pass `Server=127.0.0.1,1;Database=unused` into `DbContextOptions`, so those borrowed-context tests do not call `Resolve()`.

No SQL fixture reads `HR_PERSONNEL_CONNECTION`. No fixture path opens catalog `Personnel`.

### 3.9 Cleanup, identity, and orphan recovery

Pre-create (`DisposableSqlCatalog.InitializeAsync` lines 45–52; `ReadAndAssertServerAsync` lines 137–169):

- Open catalog must be `master` (`AssertOpenCatalog` lines 367–381).
- Identity query reads `@@SERVERNAME`, `ServerName`, `MachineName`, `InstanceName`, and `DB_ID(N'Personnel')`.
- `AssertServerIdentity` must pass.
- `Personnel` must be absent.
- Generated name must match `^HR_TEST_[0-9A-F]{32}$` or `^HR_DI_LIFETIME_[0-9A-F]{32}$` (`ValidateDatabaseName` lines 95–105).
- Collision aborts without drop or reuse (`AssertNoCollision` lines 113–120).

Pre-drop (`DisposeAsync` lines 78–135):

- Created flag required.
- Identity fields and fingerprint required.
- Marker-written flag required (new explicit check at lines 92–102).
- `AssertCleanupTarget` re-validates the unique name.
- Master is reopened; catalog asserted; identity re-read; fingerprint must match (`AssertServerFingerprint` lines 471–478).
- Marker table must contain exactly one row matching this fixture GUID and database name (`AssertOwnershipMarkerAsync` lines 213–252; `AssertOwnershipMarker` lines 508–525).
- Drop target is `_databaseName`, the name this instance created, after `QuoteValidatedDatabaseName`.
- Drop is confirmed by a second `DB_ID` check.

`ExecuteAsync` refuses any command when the open catalog is `Personnel` (lines 304–309).

The fixture will not auto-drop an unmarked leftover. Manual recovery is required and is safe only on the isolated disposable instance.

---

## 4. Open finding catalog

### BLOCKER

None on `46e46f88`.

### IMPORTANT

**I-1 residual. `AssertServerIdentity` ignores a machine mismatch when the expected or actual machine part is an allowlisted local host.**  
`HR.Tests/SqlFixtureSafety.cs` lines 447–456. Unchanged from `ade90e9d`. See section 3.5. Failover Partner is closed. This residual does not drop `Personnel`. It weakens machine proof after a matching server name.

**I-3 residual. Create-without-marker still leaves a unique catalog and refuses drop.**  
`DisposableSqlCatalog.cs` lines 54–72 and 92–102. Diagnostics now record name, identity, fingerprint, and flags. Automatic drop without a verified marker remains forbidden. Manual recovery is required on the disposable instance.

**I-4 residual. Schema safety remains a scanner, not a parser.**  
See section 3.6. Requested RESTORE/BACKUP/attach/rowset constructs are now rejected. Current `DbScript.sql` contains none of those tokens. `GO n` remains approximated. Future script edits need re-validation.

**I-5. Offline lifetime tests still prove disposal mainly on the HierarchyId failure path.**  
`DiLifetimeSupport.DummySql` lines 13–14. Successful reads and writes remain in unexecuted SQL tests.

**I-6. Offline cross-service tests still do not reach document/assessment collaborators.**  
`DiLifetimeCrossServiceTests.cs` lines 9–18. Shared-context claims still depend on unexecuted SQL tests.

**I-7. Nested factory coverage is still EmployeeService-heavy.**  
`DiLifetimeNestedOperationTests.cs` lines 10–18.

**I-8. UI creation-site audit remains a narrow source scan.**  
`UiCreationSiteAuditTests.cs` lines 10–16 and 123–129.

**I-10. Safety tests still do not run live fixture initialize/dispose.**  
Offline coverage improved. Live ownership, identity query, schema apply, and drop confirmation remain unexecuted.

**I-11. Parameterless production constructors still fall back to `Personnel`.**  
`PersonnelConnection.cs` lines 11–12; `PersonnelDbContext.cs` lines 9–24. Among the 26 SQL tests, only `DashboardTests.cs` lines 192–239 query through parameterless constructors, and that fact first redirects `PERSONNEL_CONNECTION` to the fixture string. Offline tests also construct parameterless services and dispose before query. Latent production bypass; unchanged by `46e46f88`.

**I-12. SQL collections still share one catalog for the process.**  
Sequential tests can see rows created by earlier tests in the same collection. `EmployeeDepartmentFlowTests.cs` line 191 still uses `P100`.

### DEFERRED

**D-1. 26 SQL tests and live fixture initialize/dispose were not executed.**  
This review opened no SQL connection. Live create/schema/drop and successful persistence remain unproven.

**D-2. Abrupt testhost termination cannot guarantee drop.**  
Documented in `DisposableSqlCatalog.cs` lines 8–9 and `DiLifetimeSqlFixture.cs` lines 10–11. Leftover catalogs keep the unique prefix. `Personnel` is never the leftover target.

**D-3. Historical destructive commit `8c99691` remains on `origin/di/lifetime-tests-001`.**  
It is not on `46e46f88`. Parent `b601c840` `SqlServerFixture` is also destructive. Operators must not check out or execute those trees against any server that can contain `Personnel`.

**D-4. `GO n` and comment-on-GO-line cases are approximated.**  
Current `DbScript.sql` uses plain `GO` lines only.

N-1 is closed and is omitted from the open catalog.

---

## 5. Implementation-report claim check

Claims in `3cd14d88:docs/di-sql-fixture-hardening-002/DI-SQL-FIXTURE-HARDENING-REPORT.md` that this review confirmed from source:

- Parent of the implementation commit is `ade90e9d`.
- Only the eight listed `HR.Tests/` files changed.
- Failover Partner and the listed aliases are rejected before connect.
- `BuildMasterConnection` / `BuildTestConnection` sanitize destinations.
- Assembly, collection, and runner policy disable parallelization; `xunit.runner.json` is copied to output.
- Marker failure remains fail-closed and now records catalog identity.
- Scanner rejects the requested backup/restore/attach/rowset constructs and fails closed on unclosed lexical forms.
- Residual `AssertServerIdentity` machine short-circuit remains open; the report itself records that.

Claims this review did **not** re-execute:

- Release builds with `TreatWarningsAsErrors=true`
- Offline test counts 333 passed / 26 skipped / 359 total
- Focused hardening-test pass counts

Those execution claims are consistent with the source layout (26 `[SkippableFact]` methods; hardening tests are offline), but they are not independently re-measured here.

---

## 6. Operator manual orphan recovery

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

---

## 7. What this review did not do

- Did not modify production or test source.
- Did not open a SQL Server or LocalDB connection.
- Did not execute migrations, schema scripts, or `DbScript.sql`.
- Did not access `Personnel`.
- Did not run `dotnet test`.
- Did not create a pull request.
- Did not merge.
- Did not modify any existing branch or commit.

---

## 8. Conditions for the first isolated LocalDB run

**First isolated LocalDB execution is AUTHORIZED only if every condition below is true. If any condition is false, LocalDB execution is NOT AUTHORIZED.**

### 8.1 Tree and forbidden commits

1. Check out exactly `46e46f88c46c28d9622bd3df1debf78825737347`, or the docs-only successor `3cd14d886308eedb7937e78f41fa6bbb1bea1331` whose test tree is identical to `46e46f88`.
2. Do not execute `8c99691169a901b6937b412043aa31afba1832d1`.
3. Do not execute `origin/di/lifetime-tests-001`.
4. Do not execute parent `b601c840901cad4c00b9f70b95b6a2e0de787db8` `SqlServerFixture`.
5. Do not execute `ade90e9d007c3a48ad1e919ee18ca297de0e3fe2` for this first run: that parent still accepts `Failover Partner`.
6. Do not execute official baseline `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` SQL fixtures; that tree still contains the destructive `Personnel` drop/create path.

### 8.2 Instance

7. Use a dedicated LocalDB instance whose data source is exactly `(localdb)\InstanceName`, where `InstanceName` matches `^[A-Za-z0-9][A-Za-z0-9_-]{0,127}$`. Example shape: `(localdb)\HRDISPOSABLE`.
8. `(localdb)` alone is forbidden.
9. The instance must contain no `Personnel` database before the run.
10. The instance must not be a production, shared, or developer default instance that already holds application data.
11. Do not use SSH tunnels, port forwards, hosts-file redirects, or SQL aliases that make a remote server appear as `localhost`, `127.0.0.1`, `.`, or `(localdb)`.
12. Do not put `Failover Partner`, `AttachDbFilename`, `Initial File Name`, `User Instance=true`, `MultiSubnetFailover=true`, `ApplicationIntent=ReadOnly`, or `Context Connection=true` in the connection string.

### 8.3 Environment variables

Set these exactly for the collection being authorized. Leave the other collection’s opt-in unset unless that collection is also authorized in the same isolated run.

Legacy `AuthSession` collection:

| Variable | Required value |
| --- | --- |
| `HR_TEST_SQL_OPT_IN` | `CREATE_DISPOSABLE_HR_TEST_DATABASE` |
| `HR_TEST_SQL` | `Server=(localdb)\InstanceName;Database=master;Trusted_Connection=True;TrustServerCertificate=True` |
| `HR_TEST_SQL_SERVER_IDENTITY` | the instance `@@SERVERNAME` or `SERVERPROPERTY('ServerName')`, **not** `localhost`, `.`, `(local)`, `127.0.0.1`, or `::1` |

DI `DiLifetimeSql` collection:

| Variable | Required value |
| --- | --- |
| `HR_DI_LIFETIME_SQL_OPT_IN` | `CREATE_DISPOSABLE_HR_DI_LIFETIME_DATABASE` |
| `HR_DI_LIFETIME_SQL` | `Server=(localdb)\InstanceName;Database=master;Trusted_Connection=True;TrustServerCertificate=True` |
| `HR_DI_LIFETIME_SQL_SERVER_IDENTITY` | the instance `@@SERVERNAME` or `SERVERPROPERTY('ServerName')`, with the same prohibition on local-alias identity values |

Also required:

13. `HR_TEST_SQL` alone is insufficient. The matching opt-in token must be present and exact, ordinal, after trim.
14. Start with `PERSONNEL_CONNECTION` unset.
15. Start with `HR_PERSONNEL_CONNECTION` unset. The fixtures do not read it; leaving it unset avoids operator confusion.
16. Do not pre-set `PERSONNEL_CONNECTION` to `Server=.;Database=Personnel;...`.
17. Do not disable the compiled xUnit parallelization controls with custom runsettings that re-enable collection parallelization.

### 8.4 Pre-run checks

18. Confirm `git rev-parse HEAD` is `46e46f88` or `3cd14d88`.
19. Confirm `Personnel` is absent on the target LocalDB instance.
20. Confirm no leftover `HR_TEST_*` or `HR_DI_LIFETIME_*` catalog remains from an earlier attempt; if one remains, follow section 6 before starting.
21. Confirm `HR.Tests/AssemblyInfo.cs`, both `DisableParallelization = true` collection definitions, and output-copied `xunit.runner.json` are present on the tree under test.
22. Confirm the operator has recorded the expected `@@SERVERNAME` from that LocalDB instance by a method that does not target `Personnel`.

### 8.5 During the run

23. After explicit opt-in, setup failures must fail the run. They must not be treated as skips.
24. `DashboardTests` may temporarily set `PERSONNEL_CONNECTION` to the fixture-published disposable string. That override is allowed only because the fixture string has already passed `AssertTestConnectionString`.
25. Do not construct additional parameterless production services against the live instance.

### 8.6 Post-run checks

26. Confirm no `HR_TEST_*` catalog remains.
27. Confirm no `HR_DI_LIFETIME_*` catalog remains.
28. Confirm `Personnel` is still absent.
29. If a unique leftover remains after crash or marker failure, recover it only by section 6.
30. Unset the opt-in, connection, and identity variables after the run.

Until those live checks succeed, D-1 and I-10 remain open. Passing them would close the live-execution gap; it would not by itself close I-5 through I-8, I-11, I-12, or residual I-1/I-3/I-4.

---

## 9. Evidence index

Target implementation `46e46f88`:

- `HR.Tests/SqlFixtureSafety.cs`
- `HR.Tests/DisposableSqlCatalog.cs`
- `HR.Tests/SqlServerFixture.cs`
- `HR.Tests/DiLifetimeSqlFixture.cs`
- `HR.Tests/SqlFixtureHardeningTests.cs`
- `HR.Tests/SqlFixtureSafetyTests.cs`
- `HR.Tests/DiLifetimeSqlFixtureSafetyTests.cs`
- `HR.Tests/DiLifetimeSqlServerTests.cs`
- `HR.Tests/AssemblyInfo.cs`
- `HR.Tests/xunit.runner.json`
- `HR.Tests/HR.Tests.csproj`
- `HR.Tests/EmployeeDepartmentFlowTests.cs`
- `HR.Tests/DashboardTests.cs`
- `HR.Tests/AuthFlowTests.cs`
- `HR.Tests/LookupSeedTests.cs`
- `HR.Tests/DiLifetimeSupport.cs`
- `HR.Tests/DiLifetimeNestedOperationTests.cs`
- `HR.Tests/DiLifetimeCrossServiceTests.cs`
- `HR.Tests/UiCreationSiteAuditTests.cs`
- `HR.Tests/EmployeeServiceFactoryLifetimeTests.cs`
- `HR.Tests/DiFinalizationFactoryLifetimeTests.cs`
- `HR.Tests/AppCompositionFactoryTests.cs`
- `HR/DB/DbScript.sql`
- `HR.Core/Data/PersonnelConnection.cs`
- `HR.Core/Data/PersonnelDbContext.cs`
- `HR/Composition/AppComposition.cs`
- `HR/appsettings.json`

Parent / historical / review:

- `ade90e9d:HR.Tests/SqlFixtureSafety.cs` (no `FailoverPartner` check; collection parallelization unset)
- `b601c840:HR.Tests/SqlServerFixture.cs` (destructive `Personnel` drop)
- `8c99691:HR.Tests/DiLifetimeSqlFixture.cs` (destructive `Personnel` drop)
- `c3e0cd7f:docs/di-grok-c-review-002/DI-FIXTURE-SAFETY-INDEPENDENT-REVIEW.md`
- `3cd14d88:docs/di-sql-fixture-hardening-002/DI-SQL-FIXTURE-HARDENING-REPORT.md`

---

## 10. Review attestation

- No production or test source was modified.
- No SQL connection was opened.
- No LocalDB instance was created or contacted.
- No SQL script or migration was executed.
- `Personnel` was not accessed.
- No pull request was created.
- No merge was performed.
- No existing branch or commit was modified.
- The only intended repository change from this review is this document.
