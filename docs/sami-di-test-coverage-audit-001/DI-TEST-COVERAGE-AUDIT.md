# TASK-SAMI-DI-TEST-COVERAGE-AUDIT-001

Independent, read-only test-quality audit of the DI lifetime tests at source candidate `b601c840901cad4c00b9f70b95b6a2e0de787db8`.

| Field | Value |
| --- | --- |
| Repository | `https://github.com/shadowbootloader/HR` |
| Role | Independent Test Quality Auditor |
| Audited source candidate | `b601c840901cad4c00b9f70b95b6a2e0de787db8` (`origin/di/lifetime-tests-003`) |
| Parent of source candidate | `efce1222099447df2d2efaa723c230e63fc041a8` |
| Official recovery baseline (this report's parent) | `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` |
| Report branch | `docs/sami-di-test-coverage-audit-001` |
| SQL / LocalDB / migrations / `Personnel` | Not executed. Not connected. |
| Application source and test files | Not modified |
| Verdict | **Not Sufficient** |

Skipped SQL tests are treated as unexecuted. Passing a skip is not evidence that the claimed behavior holds.

---

## 1. Commit identity and baseline verification

### 1.1 Audited candidate

`git rev-parse origin/di/lifetime-tests-003` = `b601c840901cad4c00b9f70b95b6a2e0de787db8`  
`git rev-parse origin/di/lifetime-tests-003^` = `efce1222099447df2d2efaa723c230e63fc041a8`  
Subject: `test(di): port lifetime tests onto hardened DI baseline`

`git diff --stat efce122..b601c84` adds only:

- `HR.Tests/DiLifetimeConcurrencyTests.cs`
- `HR.Tests/DiLifetimeContextOwnershipTests.cs`
- `HR.Tests/DiLifetimeCrossServiceTests.cs`
- `HR.Tests/DiLifetimeFailurePathTests.cs`
- `HR.Tests/DiLifetimeNestedOperationTests.cs`
- `HR.Tests/DiLifetimeSqlFixture.cs`
- `HR.Tests/DiLifetimeSqlFixtureSafetyTests.cs`
- `HR.Tests/DiLifetimeSqlServerTests.cs`
- `HR.Tests/DiLifetimeSupport.cs`
- `docs/di-lifetime-tests-003/DI-LIFETIME-TEST-REPORT.md`

No `HR/` or `HR.Core/` production file differs between the candidate and its parent. Production lifetime behavior audited here is therefore the hardened implementation at `efce1222099447df2d2efaa723c230e63fc041a8`.

The nine ported test files are blob-identical to `413bb9ad54e50e6442de7f7c9f4d2e085eb9e448` (`origin/di/lifetime-tests-002`). `HR.Tests/DiFinalizationFactoryLifetimeTests.cs` and `HR.Tests/UiCreationSiteAuditTests.cs` are unchanged from the parent.

Inspection used a detached worktree at `/tmp/hr-audit-b601c84`. Nothing from the candidate was merged or cherry-picked.

### 1.2 Official recovery baseline

The official recovery baseline is **`e36eeb959af3db81482450ddf21d8c0f1d9a9c55`**.

Verification, not guesswork:

1. `git branch -a` lists `origin/recovery-baseline/ui-integrated-b1f83b3`. Its tip is the later docs commit `b08211816bd6087fc4db17199d782100d6442bfe`. `git rev-parse origin/recovery-baseline/ui-integrated-b1f83b3^` = `e36eeb959af3db81482450ddf21d8c0f1d9a9c55`.
2. `docs/recovery-baseline-integration-001/BASELINE-INTEGRATION-REPORT.md` on that branch names `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` as the integrated source commit, tree `2ce2d1bbaa3bd898cee6b2655ad1103407e1c085`.
3. `docs/recovery-r1/RECOVERY-R1-IMPLEMENTATION-002-REPORT.md` records source baseline `e36eeb959af3db81482450ddf21d8c0f1d9a9c55`. Recovery R1, R2, and R2.1 descend from that commit.
4. `docs/recovery-r2-review-001/RECOVERY-R2-INDEPENDENT-REVIEW.md` states: `Official source baseline | e36eeb959af3db81482450ddf21d8c0f1d9a9c55`.
5. `git log -1 --format='%H %P %T' e36eeb9` confirms parents `44f48dd7fbce96a3ca49103231f1f0858f84767b` and `49283b34f4f8c7d60c43c768eddd8b33b303d89f`, tree `2ce2d1bbaa3bd898cee6b2655ad1103407e1c085`.
6. `git merge-base --is-ancestor e36eeb9 b601c84` succeeds. The candidate is a later DI descendant; it is not itself the recovery baseline.
7. No tags exist. `master` remains `a246f36e0b40e6f2ba54ddb741b2808ed51f9045` and is not the recovery baseline.

This report branch was created directly at `e36eeb959af3db81482450ddf21d8c0f1d9a9c55`.

---

## 2. Method and execution record

Read-only inspection of production and test source at `b601c84` / `efce122`. Offline `dotnet test` was run on Linux with .NET SDK 10.0.405 against the detached candidate worktree.

Environment for that run:

- `HR_TEST_SQL` unset
- `HR_TEST_SQL_RECOVERY` unset
- `HR_DI_LIFETIME_SQL_OPT_IN` unset
- `HR_DI_LIFETIME_SQL` unset
- `HR_DI_LIFETIME_SQL_SERVER_IDENTITY` unset
- `PERSONNEL_CONNECTION` unset
- No SQL Server, LocalDB, migration, or schema script was executed
- No connection was opened to `Personnel` or any other database

Focused command:

```text
dotnet test HR.Tests/HR.Tests.csproj --filter "FullyQualifiedName~DiLifetime|FullyQualifiedName~DiFinalization|FullyQualifiedName~UiCreationSite|FullyQualifiedName~FactoryLifetime|FullyQualifiedName~LookupCacheLifetime|FullyQualifiedName~AppComposition"
```

Result: **128 total, 118 passed, 10 skipped, 0 failed.** All 10 skips are `DiLifetimeSqlServerTests` with reason `HR_DI_LIFETIME_SQL_OPT_IN` unset.

An additional offline probe invoked `DiLifetimeSqlSafety` helpers only. It opened no SQL connection. That probe confirmed that `AssertSchemaBatchIsSafe` **allows** `SELECT * FROM Personnel.dbo.Employee;` and **rejects** `SELECT * FROM [Personnel].dbo.Employee;`.

Windows/WPF runtime was not executed. This audit does not treat the implementer's `docs/di-lifetime-tests-003/DI-LIFETIME-TEST-REPORT.md` as evidence.

---

## 3. Production lifetime model under test

Inspected at `b601c84` (identical production tree to `efce122`).

### 3.1 Composition

`HR/Composition/AppComposition.cs` registers `IDbContextFactory<PersonnelDbContext>` as a singleton and removes the scoped `PersonnelDbContext` registration. Factory contexts start closed.

### 3.2 `AsyncLocal` / `OperationScope`

`EmployeeService`, `AssessmentService`, `DepartmentService`, and `InterviewService` each keep `AsyncLocal<PersonnelDbContext?> _operation`.

`Enter()`:

- If `_operation.Value != null` or `_factory == null`, return `OperationScope.None` (nested reuse, or borrowed/owned constructor).
- Otherwise create one factory context, store it in `_operation`, and return an owning scope.

`OperationScope.DisposeAsync` clears `_operation.Value` and calls `_db.DisposeAsync()`.

Nested public calls on the same async flow reuse the outer context. Sequential independent calls create a new context. Parallel flows get independent `AsyncLocal` values.

`EmployeeService.SearchAsync` calls `GetAllAsync` when the term is blank. That is the nested `EmployeeService` path the tests actually use.

`AssessmentService.ListAsync` calls seed helpers on the same factory instance. `DepartmentService.CreateAsync` calls `ExistsTitleAsync` after `Enter()`. Those nested paths exist in production.

Borrowed constructors (`new AssessmentService(db)`, and the same pattern on the other services) set `_factory == null`, so `Enter()` is a no-op and disposing the service does not dispose the caller context.

`AuthService` factory mode creates and disposes one context per `RunAsync` call. It does not use `AsyncLocal`.  
`GeoService` factory mode creates one context per operation through `UseAsync`.  
`LeaveService` factory mode creates a context after validation.  
`DashboardService` factory constructor creates **one owned context for the service instance**.

No production service method in `HR.Core/Services` accepts a `CancellationToken`.

### 3.3 Transaction sharing — actual production order

`EmployeeService.CreateAsync`:

1. `Enter()`
2. access / null / validate (`ValidateAsync` queries `Db.Employees`)
3. **`DocumentLinkService.SyncEmployeeAsync(Db, employee)` — before any transaction**
4. `BeginTransactionAsync`
5. add employee, `SaveChangesAsync`
6. `new AssessmentService(Db).RecordSelfAssessmentAsync(...)` if self-assessment is present
7. `CommitAsync`

`EmployeeService.UpdateAsync` uses the same order: `SyncEmployeeAsync` runs **before** `BeginTransactionAsync`; assessment recording runs inside the transaction.

`EmployeeService.HardDeleteAsync` has **no transaction**. It loads the employee, then `DocumentLinkService.RemoveEmployeeAsync(Db, employeeId)`, then `SaveChangesAsync`.

`AssessmentService.SaveAttemptAsync` starts a transaction only when `CurrentTransaction` is null, so a borrowed assessment service can join an already-open `EmployeeService` transaction.

`DocumentLinkService` never owns a context. It uses the caller-supplied `PersonnelDbContext`. `SyncEmployeeAsync` always queries `db.Documents` even when the employee has no files.

The implementer report's claim that `CreateAsync` shares one transaction with `DocumentLinkService` is not what the production code does. Document linking is on the same **context**, and outside the later **transaction**.

---

## 4. Complete test inventory

Counts below are xUnit cases. The `InvalidOrProductionDatabaseNames_AreRejected` theory contributes 7 cases.

Mechanism legend:

- **Runtime-closed**: production service + tracking factory/context; query fails because the SQL endpoint is closed or `HierarchyId` mapping throws. No successful persistence.
- **Runtime-tracker**: production object constructed; assertions are dispose/create counters, sometimes without a query.
- **Runtime-fake**: in-memory fake store, not `PersonnelDbContext`.
- **Static/source**: regex or `File.ReadAllText` / `Contains` against source files.
- **Helper-only**: pure functions; no fixture `InitializeAsync`, no SQL.
- **SQL-required**: skipped unless the dedicated DI SQL opt-in is set.

### 4.1 Files introduced by the candidate

| File | Class | Cases | Offline vs SQL | Mechanism |
| --- | --- | --- | --- | --- |
| `HR.Tests/DiLifetimeSupport.cs` | helpers only | 0 | n/a | Tracking factory/context, interceptors |
| `HR.Tests/DiLifetimeSqlFixture.cs` | `DiLifetimeSql` / `DiLifetimeSqlFixture` / `DiLifetimeSqlSafety` | 0 | SQL setup, unused in this audit | Fail-closed fixture |
| `HR.Tests/DiLifetimeSqlFixtureSafetyTests.cs` | `DiLifetimeSqlFixtureSafetyTests` | 13 | Offline, executed, 13 passed | Helper-only |
| `HR.Tests/DiLifetimeContextOwnershipTests.cs` | `DiLifetimeContextOwnershipTests` | 6 | Offline, executed, 6 passed | Runtime-closed + tracker |
| `HR.Tests/DiLifetimeNestedOperationTests.cs` | `DiLifetimeNestedOperationTests` | 5 | Offline, executed, 5 passed | Runtime-closed + hold interceptor |
| `HR.Tests/DiLifetimeConcurrencyTests.cs` | `DiLifetimeConcurrencyTests` | 3 | Offline, executed, 3 passed | Runtime-closed + barrier/hold |
| `HR.Tests/DiLifetimeCrossServiceTests.cs` | `DiLifetimeCrossServiceTests` | 5 | Offline, executed, 5 passed | Runtime-closed; collaborator paths not reached on EmployeeService writes |
| `HR.Tests/DiLifetimeFailurePathTests.cs` | `DiLifetimeFailurePathTests` | 6 | Offline, executed, 6 passed | Runtime-closed + factory throw + cancel |
| `HR.Tests/DiLifetimeSqlServerTests.cs` | `DiLifetimeSqlServerTests` | 10 | SQL-required, **10 skipped** | Would be real SQL runtime; **unexecuted** |

Candidate-added executable cases: 25 offline passed + 13 helper passed + 10 SQL skipped = 48.

### 4.2 DI lifetime files already present on the parent

| File | Class | Cases | Offline vs SQL | Mechanism |
| --- | --- | --- | --- | --- |
| `HR.Tests/DiFinalizationFactoryLifetimeTests.cs` | `DiFinalizationFactoryLifetimeTests` | 22 | Offline, executed, 22 passed | Runtime-closed + tracker |
| `HR.Tests/UiCreationSiteAuditTests.cs` | `UiCreationSiteAuditTests` | 6 | Offline, executed, 6 passed | 4 static/source + 2 runtime-tracker |
| `HR.Tests/EmployeeServiceFactoryLifetimeTests.cs` | `EmployeeServiceFactoryLifetimeTests` | 8 | Offline, executed, 8 passed | Runtime-closed + tracker |
| `HR.Tests/AuthServiceFactoryLifetimeTests.cs` | `AuthServiceFactoryLifetimeTests` | 3 | Offline, executed, 3 passed | Tracker; one path throws before query |
| `HR.Tests/DashboardServiceFactoryLifetimeTests.cs` | `DashboardServiceFactoryLifetimeTests` | 3 | Offline, executed, 3 passed | Runtime-tracker |
| `HR.Tests/GeoServiceFactoryLifetimeTests.cs` | `GeoServiceFactoryLifetimeTests` | 7 | Offline, executed, 7 passed | Runtime-closed + tracker |
| `HR.Tests/LeaveServiceFactoryLifetimeTests.cs` | `LeaveServiceFactoryLifetimeTests` | 6 | Offline, executed, 6 passed | Validation-before-create; factory throw; borrowed dispose |
| `HR.Tests/LookupCacheLifetimeTests.cs` | `LookupCacheLifetimeTests` | 23 | Offline, executed, 23 passed | Runtime-fake (`FakeLookupStore`) |
| `HR.Tests/AppCompositionFactoryTests.cs` | `AppCompositionFactoryTests` | 2 | Offline, executed, 2 passed | Real `AppComposition.Build()`; contexts created, not queried |

Parent DI lifetime cases in the focused run: 80, all passed.

Focused total: 48 + 80 = 128. Matches the executed run.

### 4.3 Method inventory — candidate-added tests

**`DiLifetimeSqlFixtureSafetyTests`** (helper-only, executed):

- `GeneratedDatabaseName_UsesRequiredPrefixAndUniqueToken`
- `InvalidOrProductionDatabaseNames_AreRejected` (7 inline names)
- `ConnectionStringTargetingPersonnel_IsRejectedWithoutConnecting`
- `OfflineRun_WithoutOptIn_SkipsWithoutConnecting`
- `ExplicitOptIn_WithMissingOrUnsafeConfiguration_FailsClosed`
- `CleanupTarget_RequiresOwnedPrefixedDatabaseAndMarker`
- `SchemaBatches_ThatTargetPersonnel_AreSkippedOrRejected`

**`DiLifetimeContextOwnershipTests`** (executed, closed endpoint except composition/borrowed):

- `IndependentPublicOperations_ReceiveIndependentContexts`
- `Context_IsDisposedAfterSuccessfulFactoryOperationPath_WhenTheQueryThrows`
- `Exceptions_DoNotLeakTheOperationContext`
- `Cancellation_DoesNotLeakTheOperationContext`
- `CompositionRootFactory_CreatesIndependentContexts_ForEmployeeServiceOperations`
- `AssessmentService_DoesNotDisposeABorrowedContext`

**`DiLifetimeNestedOperationTests`** (executed, closed endpoint):

- `NestedSearch_ReusesTheOuterOperationContext`
- `NestedSearch_DoesNotOpenASecondContext_ThatCouldStartAnIndependentTransaction`
- `OperationScope_IsClearedAfterCompletion_SoTheNextCallGetsANewContext`
- `NestedFailure_ClearsScope_AndDoesNotPoisonTheFollowingOperation`
- `AsyncExecution_DoesNotLeakScopeIntoAnUnrelatedOperation`

**`DiLifetimeConcurrencyTests`** (executed, closed endpoint):

- `TwoIndependentOperations_DoNotShareADbContext`
- `ParallelOperations_KeepDistinctContexts_WhileBothAreInFlight`
- `ScopeState_DoesNotCrossContaminateParallelExecutionFlows`

**`DiLifetimeCrossServiceTests`** (executed, closed endpoint):

- `HardDelete_CreatesOneOperationContext_BeforeDocumentLinkServiceCanRun`
- `Create_CreatesOneOperationContext_BeforeDocumentAndAssessmentServicesCanRun`
- `DocumentLinkService_UsesTheCallerContext_AndDoesNotOpenItsOwn`
- `AssessmentService_UsesTheCallerContext_AndDoesNotOpenItsOwn`
- `IndependentCreateAttempts_RemainIsolated_WhenValidationFailsOnSeparateContexts`

**`DiLifetimeFailurePathTests`** (executed):

- `NestedCallException_DisposesTheSharedOperationContextOnce`
- `FactoryCreationFailure_DoesNotLeaveAContext_AndTheNextCallCanCreateOne`
- `FactoryCreationFailure_DuringAWrite_DoesNotCallSaveChanges`
- `QueryFailure_DisposesTheContext_AndAFollowUpOperationStillWorks`
- `UnauthorizedWrite_StillDisposesTheContextCreatedByEnter`
- `CancellationDuringNestedSearch_DisposesTheSingleSharedContext`

**`DiLifetimeSqlServerTests`** (skipped, unverified):

- `SuccessfulIndependentReads_UseAndDisposeSeparateContexts`
- `NestedSearch_ReusesContext_AndDoesNotStartATransaction`
- `ConcurrentReads_DoNotShareTrackedEntities`
- `Create_SharesOneContextAndOneTransaction_WithDocumentLinkAndAssessmentServices`
- `HardDelete_PassesTheOperationContextToDocumentLinkService`
- `AssessmentFailure_RollsBackTheEmployeeInsert_AndDisposesTheContext`
- `SaveChangesFailure_OnSoftDelete_DisposesTheContext_AndLeavesTheRowUnchanged`
- `TransactionCommitFailure_RollsBack_AndDisposesTheContext`
- `TransactionStartFailure_DisposesTheContext_AndDoesNotPersist`
- `IndependentCreates_RemainIsolated_WhenOneTransactionFails`

### 4.4 Method inventory — parent DI files requested by name

**`DiFinalizationFactoryLifetimeTests`** (22, executed):

- `AssessmentFactoryConstructor_DoesNotCreateAContext_AndDisposeDoesNotDisposeTheFactory`
- `AssessmentCreate_CreatesOneContext_AndDisposesItWhenTheQueryThrows`
- `AssessmentReads_CreateOneContext_AndDisposeItWhenTheQueryThrows`
- `AssessmentList_ReusesTheOperationContext_WhenItSeedsThenQueries`
- `AssessmentSaveAttempt_DisposesTheContext_WhenTheEmployeeCheckThrows`
- `AssessmentEmptyEmployee_DoesNotCreateAContext`
- `AssessmentParameterlessConstructor_OwnsItsContext_AndUseAfterDisposeThrows`
- `AssessmentBorrowedContext_StaysAlive_AfterServiceDispose`
- `DepartmentFactoryConstructor_DoesNotCreateAContext_AndDisposeDoesNotDisposeTheFactory`
- `DepartmentReads_CreateOneContext_AndDisposeItWhenTheQueryThrows`
- `DepartmentSequentialReads_DoNotShareAContextAcrossIndependentOperations`
- `DepartmentCreate_ReusesTheOperationContext_WhenTitleCheckRunsInsideTheSameOperation`
- `DepartmentUnauthorizedCreate_DoesNotCreateAContext`
- `DepartmentParameterlessConstructor_OwnsItsContext_AndUseAfterDisposeThrows`
- `DepartmentBorrowedContext_StaysAlive_AfterServiceDispose`
- `InterviewFactoryConstructor_DoesNotCreateAContext_AndDisposeDoesNotDisposeTheFactory`
- `InterviewList_CreatesOneContext_AndDisposesItWhenTheQueryThrows`
- `InterviewListThenReplace_UseIndependentContexts`
- `InterviewReplace_DisposesTheContext_WhenTheQueryThrows`
- `InterviewUnauthorizedReplace_DoesNotCreateAContext`
- `InterviewParameterlessConstructor_OwnsItsContext_AndUseAfterDisposeThrows`
- `InterviewBorrowedContext_StaysAlive_AfterServiceDispose`

**`UiCreationSiteAuditTests`** (6, executed):

- `UiCode_DoesNotConstructServicesWithParameterlessOrOwnedContexts` — static/source
- `UiCode_DoesNotConstructPersonnelDbContextDirectly` — static/source
- `ProductionCode_DoesNotResolveServicesFromTheRootProvider` — static/source
- `DepartmentInterviewAssessmentAndCompletenessCallSites_UseTheInjectedFactory` — static/source
- `ProfileCompletenessBorrowedContext_StaysAlive_AfterReaderDispose` — runtime-tracker
- `ProfileCompletenessOwnedContext_IsDisposedWithTheReader` — runtime-tracker

---

## 5. Real behavioral coverage

### 5.1 Verified runtime coverage (executed in this audit)

These statements were proven by the offline run. They are real production-service executions, but almost all of them stop at a closed SQL endpoint or a `HierarchyId` mapping failure. They prove create/dispose/reuse on **failure**, not successful reads or writes.

**Factory construction and borrowed ownership**

- Factory constructors of `EmployeeService`, `AssessmentService`, `DepartmentService`, `InterviewService`, `GeoService`, `LeaveService`, and `AuthService` do not create a context at construction.
- Disposing those factory-mode services does not dispose the factory.
- Borrowed-context constructors leave the caller context alive after service dispose (`EmployeeService`, `AssessmentService`, `DepartmentService`, `InterviewService`, `DashboardService`, `LeaveService`, `ProfileCompletenessReader`).
- Parameterless/owned constructors dispose the owned context with the service; later use throws `ObjectDisposedException`.
- `DashboardService(factory)` creates one owned context at construction and disposes it with the service.
- `AppComposition.Build()` returns a singleton factory, independent closed contexts, and no resolvable `PersonnelDbContext`.

**Per-operation create/dispose on the closed endpoint**

- Independent `EmployeeService` reads each create one context and dispose it after the query throws.
- The same pattern holds for the exercised `AssessmentService`, `DepartmentService`, `InterviewService`, and `GeoService` operations.
- After a failed operation, a later operation receives a new context.
- `EmployeeService.Dispose()` after factory operations does not prevent the next operation from creating a context (`FactoryDispose_DoesNotStopTheNextOperationFromCreatingAContext`).

**`AsyncLocal` nested reuse — failure path only**

- `EmployeeService.SearchAsync(" ")` creates one context, reuses it for nested `GetAllAsync`, and disposes it once.
- While that nested search is held at connection open, only one context exists and `CurrentTransaction` is null.
- After nested completion or nested failure, the next call gets a new context.
- A nested `SearchAsync` held in flight does not leak its context into a parallel `GetByIdAsync`.
- `AssessmentService.ListAsync` creates one context for seed-then-query, then disposes it when the query throws.
- `DepartmentService.CreateAsync` creates one context for the nested title check, then disposes it when the query throws.

**Concurrency — failure path only, `EmployeeService` only**

- Two parallel `EmployeeService` operations blocked in `CreateDbContext` receive distinct contexts.
- Two held in-flight reads keep distinct live contexts with empty change trackers.
- Nested search and independent `GetByIdAsync` create two contexts.

**Failure, cancel, and factory throw**

- Unauthorized, null, and validation failures on `EmployeeService.CreateAsync` still dispose the context created by `Enter()`.
- Unauthorized `UpdateAsync` still disposes the context created before the access check.
- A throwing factory leaves no context; the next call can create one.
- `SoftDeleteAsync` with a throwing factory never reaches `SaveChanges`.
- Cancelling connection-open during `GetAllAsync` or nested `SearchAsync` disposes the operation context; a later operation is independent.
- `AssessmentService.SaveAttemptAsync` with empty employee id creates no context.
- Unauthorized `DepartmentService.CreateAsync` and `InterviewService.ReplaceAsync` create no context.
- `LeaveService` access/type/date checks create no context.
- `AuthService.SetActiveAsync` self-deactivation creates one context and records one `DisposeAsync` call. The test context's `DisposeAsync` override does **not** call `base.DisposeAsync()`.

**Collaborator objects in isolation**

- `DocumentLinkService.RemoveEmployeeAsync(db, ...)` uses the supplied context and does not dispose it. The call fails on the closed endpoint.
- `AssessmentService(db).HistoryAsync` uses the supplied context and does not dispose it. The call fails on the closed endpoint.

**Fixture helper invariants (no connection)**

- Generated names match `HR_DI_LIFETIME_` + 32 hex digits and reject `Personnel`, `master`, and malformed names.
- A connection string whose catalog is `Personnel` is rejected without connecting.
- Missing opt-in skips; wrong opt-in or `Personnel` catalog fails closed; a master catalog with identity proceeds at the decision-helper level.
- Cleanup helper requires owned prefixed name and marker.
- Whole-batch `USE [Personnel]`, `CREATE DATABASE`, and `ALTER DATABASE` are skipped; `[Personnel].dbo` is rejected.

### 5.2 Inferred / static / unexecuted coverage

**Unexecuted SQL-required behavior (10 skipped tests).** None of the following is verified:

- Successful independent reads and disposal after a completed query
- Successful nested search reuse with no transaction
- Concurrent reads returning distinct tracked instances
- `CreateAsync` sharing one context with `DocumentLinkService` and `AssessmentService`
- `HardDeleteAsync` issuing `Document` commands on the operation context
- Assessment `SaveChanges` failure rolling back the employee insert
- Soft-delete `SaveChanges` failure leaving `IsDeleted` false
- Commit failure rollback
- Transaction-start failure with no persist
- Isolation of a successful create from a later failed create

**Static / source-text coverage**

- Four `UiCreationSiteAuditTests` methods scan source. They prove current files do not match a forbidden regex list and that selected files contain selected factory-construction strings. They do not execute UI code, do not prove disposal of page-created contexts, and do not scan every factory call site.

**Name-versus-behavior gaps on executed tests**

See section 6. Several passing tests assert create counts or source strings while their names claim collaborator execution, transaction safety, or `EmployeeService` operations.

**Fixture live lifecycle**

`DiLifetimeSqlFixture.InitializeAsync` / `DisposeAsync` never ran. Unverified live guarantees:

- connect to `master`
- server-identity match against `@@SERVERNAME` / `SERVERPROPERTY`
- refuse the instance if `DB_ID(N'Personnel')` is not null
- create unique database, write ownership marker, apply `DbScript.sql`, seed levels
- drop only the owned marked database
- process-exit cleanup

**Fake LookupCache coverage**

`LookupCacheLifetimeTests` prove cache session/gate behavior against `FakeLookupStore`. They do not prove `LookupCache` factory/`PersonnelDbContext` lifetime.

### 5.3 What offline tests do **not** exercise

- Successful `SaveChanges`
- Real SQL transactions, commits, or rollbacks
- `DocumentLinkService.SyncEmployeeAsync` during `EmployeeService.CreateAsync` / `UpdateAsync`
- `AssessmentService.RecordSelfAssessmentAsync` during employee save
- `UpdateAsync` context sharing or rollback
- `DepartmentService` logo sync sharing
- Assessment / Department / Interview concurrency
- Service-level cancellation tokens (the APIs have none)
- Live fail-closed SQL fixture behavior

`CreateAsync` with a valid employee fails in `ValidateAsync` on the first `Db.Employees` query (`HierarchyId`). That is **before** `SyncEmployeeAsync` and **before** `AssessmentService`. `HardDeleteAsync` fails on the initial employee load, **before** `RemoveEmployeeAsync`.

---

## 6. Tests that claim behavior but assert mocks, names, reflection, or source text

These methods are called out by file and test name. Passing them is not behavioral proof of the named claim.

### 6.1 Source-text / regex only

| File | Method | What it actually asserts |
| --- | --- | --- |
| `HR.Tests/UiCreationSiteAuditTests.cs` | `UiCode_DoesNotConstructServicesWithParameterlessOrOwnedContexts` | UI `.cs` files do not match a fixed regex list |
| `HR.Tests/UiCreationSiteAuditTests.cs` | `UiCode_DoesNotConstructPersonnelDbContextDirectly` | UI `.cs` files do not contain `new PersonnelDbContext(` |
| `HR.Tests/UiCreationSiteAuditTests.cs` | `ProductionCode_DoesNotResolveServicesFromTheRootProvider` | Non-test `.cs` files do not contain `GetRequiredService<` / `GetService<` except `HR/App.xaml.cs` |
| `HR.Tests/UiCreationSiteAuditTests.cs` | `DepartmentInterviewAssessmentAndCompletenessCallSites_UseTheInjectedFactory` | Selected files `Contains` selected factory-construction strings |

Gaps in those scans: `HR/Pages/OrgChartPage.xaml.cs` constructs `new DepartmentService(db)` on a page-created context; `HR/Pages/AddEmployeePage.xaml.cs` calls `_dbContextFactory.CreateDbContext()` for lookups; `HR/Pages/EmployeeListPage.xaml.cs`, `HR/Pages/DepartmentDetailPage.xaml.cs`, and `HR/Controls/AddEmployees/BasicInfo.xaml.cs` also create factory contexts. The positive `Contains` list does not require those sites, and the forbidden list does not cover borrowed `DepartmentService(db)`.

### 6.2 Names that overclaim executed behavior

| File | Method | Claimed | Actual |
| --- | --- | --- | --- |
| `HR.Tests/DiLifetimeContextOwnershipTests.cs` | `Context_IsDisposedAfterSuccessfulFactoryOperationPath_WhenTheQueryThrows` | Successful factory operation path | Query throws; disposal after failure |
| `HR.Tests/DiLifetimeContextOwnershipTests.cs` | `CompositionRootFactory_CreatesIndependentContexts_ForEmployeeServiceOperations` | `EmployeeService` operations | Two `factory.CreateDbContext()` calls; `EmployeeService` is never constructed |
| `HR.Tests/DiLifetimeCrossServiceTests.cs` | `HardDelete_CreatesOneOperationContext_BeforeDocumentLinkServiceCanRun` | Hard delete reaches `DocumentLinkService` | Fails on employee load; `DocumentLinkService` never runs |
| `HR.Tests/DiLifetimeCrossServiceTests.cs` | `Create_CreatesOneOperationContext_BeforeDocumentAndAssessmentServicesCanRun` | Create reaches document and assessment services | Fails in `ValidateAsync`; collaborators never run |
| `HR.Tests/DiLifetimeNestedOperationTests.cs` | `NestedSearch_DoesNotOpenASecondContext_ThatCouldStartAnIndependentTransaction` | Nested search cannot start an independent transaction | Held at connection open; asserts `CurrentTransaction` is null before any command |
| `HR.Tests/EmployeeServiceFactoryLifetimeTests.cs` | `CreateAndUpdate_CreateOneContext_AndDisposeItBeforeAnySave` | Create/update lifetime around save | Unsigned-in null arguments; access/null rejection after `Enter()` |
| `HR.Tests/DiLifetimeSqlServerTests.cs` | `Create_SharesOneContextAndOneTransaction_WithDocumentLinkAndAssessmentServices` | Document link and assessment share one transaction | Unexecuted. Even the written assertions require a transaction only on `AssessmentAttempt` commands, not on `Document` commands. Production runs `SyncEmployeeAsync` **before** `BeginTransactionAsync`. |
| `HR.Tests/AuthServiceFactoryLifetimeTests.cs` | `SetActiveAsync_DisposesTheFactoryContext_WhenSelfDeactivationThrows` | Factory context is disposed | Counter increments; override returns `ValueTask.CompletedTask` without disposing the EF context |
| `HR.Tests/LeaveServiceFactoryLifetimeTests.cs` | `L5_ValidRegister_CreatesAContextOnlyAfterValidation_AndTheNextCallWaits` | Valid register creates a context | Factory throws on create; no context is obtained or disposed |
| `HR.Tests/LookupCacheLifetimeTests.cs` | all 23 methods | Lookup cache lifetime | `FakeLookupStore`; no `PersonnelDbContext` |

`DiLifetimeSqlFixtureSafetyTests` methods are honest helper tests. They do not claim to run the fixture against SQL. They also do not cover the live fixture.

---

## 7. `DiLifetimeSqlFixture` safety review

Static design is substantially safer than `HR.Tests/SqlServerFixture.cs`. Live behavior is unverified.

### 7.1 What the source does

- Dedicated opt-in: `HR_DI_LIFETIME_SQL_OPT_IN=CREATE_DISPOSABLE_HR_DI_LIFETIME_DATABASE`
- Requires `HR_DI_LIFETIME_SQL` and `HR_DI_LIFETIME_SQL_SERVER_IDENTITY`
- Missing opt-in skips; present but unsafe configuration throws
- Configured catalog must be empty or `master`; `Personnel` and `AttachDbFilename` rejected
- Unique database name `HR_DI_LIFETIME_` + 32 hex; `Personnel` / system catalogs rejected
- After connecting to `master`, identity must match; instance refused if `Personnel` exists
- Create only if the generated name does not already exist
- Ownership table `dbo.__HR_DI_LIFETIME_OWNER` with fixture instance id
- Drop requires created-by-this-fixture, matching name, and matching marker
- Open catalog `Personnel` aborts
- Schema batches that `CREATE`/`ALTER DATABASE` or whole-batch `USE [Personnel]` / `USE [master]` are skipped; remaining batches are checked by `AssertSchemaBatchIsSafe`
- `HR_TEST_SQL` is ignored by this fixture

Offline helper tests executed and passed for the helper subset listed in section 4.3.

### 7.2 Gaps, edge cases, bypasses

1. **Live fixture never executed.** Skip-without-opt-in was observed. Connect, identity, `Personnel`-present refusal, create, schema, marker, and drop were not.
2. **Unbracketed three-part names bypass the schema guard.** Offline probe: `AssertSchemaBatchIsSafe("SELECT * FROM Personnel.dbo.Employee;", ownedName)` returned without throwing. The current `HR/DB/DbScript.sql` uses bracketed `[Personnel]` forms, so this candidate script is still filtered by the existing skip/reject rules. The guard itself is incomplete.
3. **`DiLifetimeSqlFixture` implements `IAsyncLifetime` but no test class uses `IClassFixture<DiLifetimeSqlFixture>` or a collection fixture.** SQL tests call static `DiLifetimeSql.RequireConnectionAsync()`. Cleanup depends on `AppDomain.ProcessExit`, which swallows exceptions.
4. **`UseTempStorage()` sets `HR_FILE_STORAGE` and creates a temp directory.** `DisposeAsync` never calls `ClearTempStorage`.
5. **Create-then-marker-failure leak.** `CREATE DATABASE` sets `_createdByThisFixture = true` before `WriteOwnershipMarkerAsync`. If marker write fails, `DisposeAsync` calls `AssertCleanupTarget(..., ownershipMarkerWritten: false)`, which throws and refuses drop. Fail-closed for safety; the disposable database can remain.
6. **Safety tests never instantiate `DiLifetimeSqlFixture`.** Helper coverage is not fixture coverage.
7. **`SqlServerFixture` remains destructive.** If `HR_TEST_SQL` is set, `InitializeAsync` drops and recreates `Personnel`, then looks for `HR/DB/LastPersonnel.sql`, which is **absent** on this candidate (`HR/DB/DbScript.sql` is present). A suite run with the documented project variable can destroy `Personnel` and then fail schema load. DI lifetime tests do not use this fixture; the suite still contains it. Fourteen test files reference `SqlServerFixture` or `HR_TEST_SQL`.

---

## 8. Missing success, failure, cancellation, concurrency, and exception paths

| Area | Present and executed | Missing or unexecuted |
| --- | --- | --- |
| Success reads | Closed-endpoint failure only | Successful `GetAllAsync` / `SearchAsync` / department / assessment / interview reads |
| Success writes | None offline | Successful create/update/soft-delete/hard-delete/interview replace |
| Nested `AsyncLocal` | `SearchAsync`→`GetAllAsync`; assessment list seed; department create title check; all on throw | Nested success; `UpdateAsync` nested title/document/assessment; factory-mode `RecordSelfAssessmentAsync` |
| Transaction share | None executed | Create/update assessment join; proof that document link is **outside** the transaction |
| Rollback | None executed | Assessment failure, commit failure, start failure, update rollback |
| Cancellation | Connection-open cancel via interceptor | No production `CancellationToken`; no cancel during `SaveChanges` or commit |
| Concurrency | `EmployeeService` closed-endpoint only | Assessment/Department/Interview/Auth/Geo/Leave parallel operations; concurrent writes |
| Exception after collaborator start | None | Failure inside `SyncEmployeeAsync` or `RecordSelfAssessmentAsync` |
| Fixture live safety | Helper-only | Initialize/Dispose, `Personnel` present, identity mismatch, drop ownership |
| UI runtime | Source scans + completeness reader dispose | Page-created context disposal |

---

## 9. Findings

Exact counts: **Blocker 3**, **Important 12**, **Deferred 6**. Total 21.

### 9.1 Blocker

**B-1. SQL-required lifetime proofs were not executed.**  
`DiLifetimeSqlServerTests` — all 10 methods listed in section 4.3 — skipped because `HR_DI_LIFETIME_SQL_OPT_IN` was unset. Those tests are the only cases that attempt successful reads, tracked-entity isolation, create-time collaborator commands, rollback, and commit/start failure. Skipped means unverified. DI approval cannot rest on them.

**B-2. Offline cross-service tests never enter `DocumentLinkService` or `AssessmentService` from `EmployeeService` writes.**  
`DiLifetimeCrossServiceTests.Create_CreatesOneOperationContext_BeforeDocumentAndAssessmentServicesCanRun` fails in `ValidateAsync` on the closed `HierarchyId` endpoint, before `SyncEmployeeAsync` (`EmployeeService.cs` line 237) and before `RecordSelfAssessmentAsync` (line 245).  
`DiLifetimeCrossServiceTests.HardDelete_CreatesOneOperationContext_BeforeDocumentLinkServiceCanRun` fails on the initial employee query, before `RemoveEmployeeAsync` (line 555).  
The passing assertions prove one context was created and disposed. They do not prove collaborator sharing.

**B-3. The suite still contains a fixture that drops `Personnel`.**  
`HR.Tests/SqlServerFixture.cs` lines 31–37 drop and recreate `Personnel` whenever `HR_TEST_SQL` is set. `FindScript` requires `LastPersonnel.sql`, which is absent. README still documents `HR_TEST_SQL` as the database-test switch and warns that the fixture drops `Personnel`. A DI validation run that sets the historical variable is unsafe. The new DI fixture's isolation does not remove this suite-level hazard.

### 9.2 Important

**I-1. Live `DiLifetimeSqlFixture` initialize/dispose path is untested.**  
`DiLifetimeSqlFixtureSafetyTests` never construct the fixture or call `InitializeAsync` / `DisposeAsync`. Server identity, `Personnel`-present refusal, create, marker, schema apply, and owned drop are source-inferred only.

**I-2. Schema guard allows unbracketed `Personnel.dbo` references.**  
`ProductionThreePartPattern` matches only `\[Personnel\]\s*\.`. Offline probe allowed `Personnel.dbo.Employee`.

**I-3. Fixture cleanup ownership is process-exit based and incomplete.**  
No xUnit fixture lifetime is wired. `ProcessExit` swallows errors. Temp storage is not cleared. A database created before a failed marker write is not dropped.

**I-4. Offline DI tests predominantly prove closed-endpoint failure, not successful production paths.**  
`DiLifetimeSupport.DummySql` is `Server=127.0.0.1,1;...Connect Timeout=1`. Passing disposal tests show that `OperationScope.DisposeAsync` ran after an exception. They do not show disposal after a completed query or save.

**I-5. `AsyncLocal` nested coverage is narrow.**  
Executed nested reuse is `EmployeeService.SearchAsync` blank-term delegation, `AssessmentService.ListAsync` seed helpers, and `DepartmentService.CreateAsync` title check, all ending in throw. No nested success path. No nested `UpdateAsync`. No factory-mode nested assessment write.

**I-6. `UpdateAsync` sharing and rollback are untested.**  
Production `UpdateAsync` repeats the create pattern: document sync before the transaction, assessment inside it. Neither offline nor SQL tests cover `UpdateAsync` collaborator sharing or rollback. `EmployeeServiceFactoryLifetimeTests.CreateAndUpdate_CreateOneContext_AndDisposeItBeforeAnySave` uses null arguments.

**I-7. Cancellation tests do not match production cancellation APIs.**  
No `HR.Core/Services` method takes `CancellationToken`. `Cancellation_DoesNotLeakTheOperationContext` and `CancellationDuringNestedSearch_DisposesTheSingleSharedContext` cancel a held connection-open interceptor. That is a useful dispose-on-abort check. It is not service cancellation coverage.

**I-8. Several passing tests overclaim, as listed in section 6.**  
Especially `CompositionRootFactory_CreatesIndependentContexts_ForEmployeeServiceOperations`, the two offline cross-service write tests, and the four source-scan UI tests.

**I-9. Some lifetime tests use non-disposing or non-creating doubles.**  
`AuthServiceFactoryLifetimeTests.SetActiveAsync_DisposesTheFactoryContext_WhenSelfDeactivationThrows` overrides `DisposeAsync` without disposing. `LeaveServiceFactoryLifetimeTests.L5_ValidRegister_CreatesAContextOnlyAfterValidation_AndTheNextCallWaits` never receives a context. `LookupCacheLifetimeTests` use `FakeLookupStore`.

**I-10. Concurrency and nested-scope tests cover only `EmployeeService`.**  
`AssessmentService`, `DepartmentService`, and `InterviewService` have the same `AsyncLocal` design. No parallel or nested-success tests exist for them.

**I-11. `HardDeleteAsync` atomicity is untested.**  
Production hard delete has no transaction. The skipped SQL test checks same-context `Document` commands and row removal. No test asserts rollback if `SaveChanges` fails after document-row removal is staged, or file-side effects.

**I-12. Document-link work sits outside the employee transaction, and no executed test detects that.**  
`CreateAsync` / `UpdateAsync` call `SyncEmployeeAsync` before `BeginTransactionAsync`. The skipped create test asserts one transaction start/commit and that `AssessmentAttempt` commands ran inside a transaction. It does not assert that `Document` commands ran inside that transaction. The implementer report's shared-transaction claim for document linking is not supported by production order.

### 9.3 Deferred

**D-1.** Windows/WPF interactive validation of page lifetimes was not run.  
**D-2.** Process-kill / crash orphan `HR_DI_LIFETIME_*` databases are not covered.  
**D-3.** `LookupCache` real SQL session lifetime is not covered; current tests use a fake store.  
**D-4.** UI-owned factory contexts (`AddEmployeePage`, `EmployeeListPage`, `OrgChartPage`, `DepartmentDetailPage`, `BasicInfo`) have no runtime disposal tests.  
**D-5.** `AsyncLocal` flow across `ConfigureAwait(false)` or custom execution contexts is not probed. Current tests use default xUnit async flow plus `Task.Run`.  
**D-6.** `DashboardService` keeps one owned context for the service instance, unlike per-operation services. Tests record that model; they do not compare it with page lifetime under reload races.

---

## 10. Recommendations

Add tests; do not treat skipped SQL tests as passed. Proposed names are exact.

### 10.1 Required before DI approval

1. Execute the existing 10 `DiLifetimeSqlServerTests` on an isolated server with the three DI opt-in variables, after an independent fixture safety review. Record pass/fail. Do not infer success from skip.
2. Add offline or SQL tests that actually enter collaborators:
   - `HR.Tests/DiLifetimeCrossServiceTests.cs`: `CreateAsync_InvokesDocumentLinkAndAssessment_OnTheSameOperationContext`
   - `HR.Tests/DiLifetimeCrossServiceTests.cs`: `HardDeleteAsync_InvokesDocumentLinkService_OnTheOperationContext`
3. Remove or rewrite `HR.Tests/SqlServerFixture.cs` so no test path drops `Personnel`. Point schema load at the script that actually exists, or stop using this fixture.

### 10.2 Important follow-up tests

| File | Proposed method | Purpose |
| --- | --- | --- |
| `HR.Tests/DiLifetimeSqlFixtureSafetyTests.cs` | `UnbracketedPersonnelThreePartName_IsRejected` | Close I-2 |
| `HR.Tests/DiLifetimeSqlFixtureSafetyTests.cs` | `FixtureInitialize_WithoutOptIn_DoesNotConnect` | Exercise fixture object, not only helpers |
| `HR.Tests/DiLifetimeSqlServerTests.cs` | `Fixture_RefusesServerThatContainsPersonnel` | Live isolation; SQL-required |
| `HR.Tests/DiLifetimeSqlServerTests.cs` | `Fixture_DropsOnlyOwnedMarkedDatabase` | Live cleanup; SQL-required |
| `HR.Tests/DiLifetimeSqlServerTests.cs` | `CreateAsync_DocumentLinkRunsOnTheOperationContext_OutsideOrInsideTheTransaction` | Record actual `CommandHadTransaction` for `Document` commands |
| `HR.Tests/DiLifetimeSqlServerTests.cs` | `UpdateAsync_SharesContext_WithDocumentLinkAndAssessment_AndRollsBackOnAssessmentFailure` | Close I-6 / I-12 |
| `HR.Tests/DiLifetimeSqlServerTests.cs` | `SuccessfulAssessmentDepartmentAndInterviewOperations_DisposeTheirContexts` | Success-path disposal beyond `EmployeeService` |
| `HR.Tests/DiLifetimeNestedOperationTests.cs` | `AssessmentRecordSelfAssessment_FactoryMode_ReusesNestedScope` | Nested assessment write |
| `HR.Tests/DiLifetimeConcurrencyTests.cs` | `ParallelAssessmentReads_DoNotShareADbContext` | Close I-10 |
| `HR.Tests/DiLifetimeConcurrencyTests.cs` | `ParallelDepartmentReads_DoNotShareADbContext` | Close I-10 |
| `HR.Tests/DiLifetimeFailurePathTests.cs` | `HardDelete_SaveChangesFailure_DisposesContext` | Close I-11 |
| `HR.Tests/DiLifetimeContextOwnershipTests.cs` | `CompositionRootFactory_EmployeeServiceOperations_CreateIndependentContexts` | Make the existing name true |
| `HR.Tests/AuthServiceFactoryLifetimeTests.cs` | `SetActiveAsync_ActuallyDisposesTheFactoryContext` | Call `base.DisposeAsync` in the tracker |
| `HR.Tests/UiCreationSiteAuditTests.cs` | `UiOwnedFactoryContexts_AreDisposedOnTheCreatingPage` | Runtime or at least complete source inventory of `CreateDbContext` sites |

### 10.3 Fixture hardening

- Wire SQL tests to `ICollectionFixture<DiLifetimeSqlFixture>` or an equivalent deterministic dispose.
- Call `ClearTempStorage` from fixture dispose.
- If marker write fails after create, drop only after re-validating the generated name and `Personnel` absence, or document the leak as an accepted fail-closed residue and test it.
- Reject unbracketed three-part `Personnel` names.

---

## 11. Verdict

**Not Sufficient** for DI approval.

Justification:

1. The only tests that claim successful persistence, rollback, tracked-entity isolation, and create-time collaborator SQL were skipped in this audit and remain unverified.
2. The executed offline suite proves useful failure-path lifetime behavior: factory services create one context per public operation, nested `SearchAsync` reuses that context, parallel `EmployeeService` calls do not share a context, and dispose runs after closed-endpoint failure. That is not enough to approve DI.
3. Offline tests whose names claim `DocumentLinkService` / `AssessmentService` participation during `CreateAsync` / `HardDeleteAsync` never reach those collaborators.
4. Production `CreateAsync` / `UpdateAsync` run document linking **before** the transaction. The skipped SQL test and the implementer report describe a shared transaction that the code does not open for document linking. No executed test records that fact.
5. Live fail-closed fixture behavior is unexecuted. Helper tests passed, including a demonstrated unbracketed `Personnel.dbo` guard hole.
6. `SqlServerFixture` can still drop `Personnel` if `HR_TEST_SQL` is set.

Approval requires executed SQL evidence on the isolated DI fixture, collaborator tests that actually invoke `DocumentLinkService` and `AssessmentService`, and removal of the destructive `Personnel` fixture. Until then the suite is a partial failure-path lifetime net, not an approval-grade DI proof.

---

## 12. Scope confirmation

- Application source: not modified
- Test files: not modified
- SQL, LocalDB, migrations, schema scripts: not executed
- `Personnel`: not connected
- Candidate branch: not merged, not cherry-picked
- This report is the only file added on the docs-only branch based at `e36eeb959af3db81482450ddf21d8c0f1d9a9c55`
