# DI lifetime tests — TASK-DI-LIFETIME-TESTS-003

Implementation baseline: `efce1222099447df2d2efaa723c230e63fc041a8`  
Exact parent of this commit: `efce1222099447df2d2efaa723c230e63fc041a8`  
Branch: `di/lifetime-tests-003`  
Source of the ported tests: `413bb9ad54e50e6442de7f7c9f4d2e085eb9e448` (`origin/di/lifetime-tests-002`, TASK-DI-LIFETIME-TESTS-002)  
Scope: test files under `HR.Tests` and this report. Application source, migrations, schema scripts, Recovery, `FeatureEnabled`, and `HR.Tests/SqlServerFixture.cs` were not changed.

## Architecture under test

Inspected on the exact hardened implementation baseline `efce1222099447df2d2efaa723c230e63fc041a8` before porting:

- Composition root `HR/Composition/AppComposition.cs` registers `IDbContextFactory<PersonnelDbContext>` as a singleton and removes the shared `PersonnelDbContext` from the root provider.
- `EmployeeService(IDbContextFactory<PersonnelDbContext>)` keeps the factory, creates one context per public operation in `Enter()`, stores it in `AsyncLocal<PersonnelDbContext?>`, and disposes it in `OperationScope.DisposeAsync`.
- Nested public calls reuse the ambient operation context because `Enter()` returns `OperationScope.None` when `_operation.Value` is already set. `SearchAsync` still delegates to `GetAllAsync`.
- `DocumentLinkService` never owns a context. `EmployeeService.CreateAsync`, `UpdateAsync`, and `HardDeleteAsync` pass the operation `Db`.
- `AssessmentService(PersonnelDbContext)` borrows the caller context. `Enter()` returns `OperationScope.None` when the service was constructed without a factory, so nested `RecordSelfAssessmentAsync` / `EnsureSelfAssessmentAsync` stay on the borrowed context. `SaveAttemptAsync` starts a transaction only when `CurrentTransaction` is null, so a shared context joins the `EmployeeService` transaction.
- `AssessmentService`, `DepartmentService`, and `InterviewService` also have factory constructors with their own `AsyncLocal` scopes. The ported borrowed-context tests still use the borrowed constructors and continue to prove that disposing the borrowed service does not dispose the caller context.
- `EmployeeService.CreateAsync` begins one transaction, saves the employee, records self-assessment on the same context, then commits. Failures after the employee insert are expected to roll back with that transaction.
- Independent public operations each call `Enter()` on their own async flow, so concurrent calls receive distinct contexts.
- Morgan's commit `efce1222099447df2d2efaa723c230e63fc041a8` routes remaining UI consumers through the injected factory. Those production call sites were left unchanged. The creation-site regression tests added on that commit were left unchanged.

The 35 tests from `di/lifetime-tests-002` compiled and kept their original intent on this baseline. The nine ported test files are byte-identical to `413bb9ad54e50e6442de7f7c9f4d2e085eb9e448`. No application source edits were required. No incompatibilities were discovered.

## Files changed

- `HR.Tests/DiLifetimeSupport.cs`
- `HR.Tests/DiLifetimeContextOwnershipTests.cs`
- `HR.Tests/DiLifetimeNestedOperationTests.cs`
- `HR.Tests/DiLifetimeConcurrencyTests.cs`
- `HR.Tests/DiLifetimeCrossServiceTests.cs`
- `HR.Tests/DiLifetimeFailurePathTests.cs`
- `HR.Tests/DiLifetimeSqlServerTests.cs`
- `HR.Tests/DiLifetimeSqlFixture.cs` (fail-closed `HR_DI_LIFETIME` fixture preserved from tests-002)
- `HR.Tests/DiLifetimeSqlFixtureSafetyTests.cs` (offline fail-closed invariant checks; no SQL connection)
- `docs/di-lifetime-tests-003/DI-LIFETIME-TEST-REPORT.md`

`docs/di-lifetime-tests-002/DI-LIFETIME-TEST-REPORT.md` was not copied. It does not exist on the baseline.

## Preserved Morgan creation-site coverage

Confirmed unchanged from `efce1222099447df2d2efaa723c230e63fc041a8`:

- `HR.Tests/UiCreationSiteAuditTests.cs` remains present with all 6 facts:
  - `UiCode_DoesNotConstructServicesWithParameterlessOrOwnedContexts`
  - `UiCode_DoesNotConstructPersonnelDbContextDirectly`
  - `ProductionCode_DoesNotResolveServicesFromTheRootProvider`
  - `DepartmentInterviewAssessmentAndCompletenessCallSites_UseTheInjectedFactory`
  - `ProfileCompletenessBorrowedContext_StaysAlive_AfterReaderDispose`
  - `ProfileCompletenessOwnedContext_IsDisposedWithTheReader`
- `HR.Tests/DiFinalizationFactoryLifetimeTests.cs` remains present, including Morgan's three added facts:
  - `AssessmentCreate_CreatesOneContext_AndDisposesItWhenTheQueryThrows`
  - `DepartmentSequentialReads_DoNotShareAContextAcrossIndependentOperations`
  - `InterviewListThenReplace_UseIndependentContexts`
- Morgan's UI source changes on `HR/Pages/*` and `HR/Controls/AddEmployees/InterviewInfo.xaml.cs` were not reverted.

## Scope confirmation

`git diff --stat efce1222099447df2d2efaa723c230e63fc041a8` after the port shows only the files listed above. Confirmed:

- No application source changes under `HR/` or `HR.Core/`
- No Recovery changes
- No migration or schema changes (`HR/DB/` untouched)
- No `FeatureEnabled` changes
- No changes to `HR.Tests/SqlServerFixture.cs`
- No overwrite or removal of Morgan's regression tests

## Ported tests

35 tests from TASK-DI-LIFETIME-TESTS-002: 25 offline, 10 marked `SQL-SERVER-REQUIRED`. Plus 13 offline fixture-safety tests.

### A. Context ownership

| Test | What it proves |
| --- | --- |
| `IndependentPublicOperations_ReceiveIndependentContexts` | Three public reads create three distinct contexts; each is disposed. |
| `Context_IsDisposedAfterSuccessfulFactoryOperationPath_WhenTheQueryThrows` | After the operation, the context is disposed and a later query throws `ObjectDisposedException`. |
| `Exceptions_DoNotLeakTheOperationContext` | Unauthorized, null, and validation failures still dispose the context created by `Enter()`. |
| `Cancellation_DoesNotLeakTheOperationContext` | Cancelling an in-flight connection open disposes the context; a later operation gets a new one. |
| `CompositionRootFactory_CreatesIndependentContexts_ForEmployeeServiceOperations` | The composition-root factory returns independent contexts and does not resolve `PersonnelDbContext`. |
| `AssessmentService_DoesNotDisposeABorrowedContext` | Disposing a borrowed `AssessmentService` leaves the caller context alive. |

### B. Nested operations

| Test | What it proves |
| --- | --- |
| `NestedSearch_ReusesTheOuterOperationContext` | `SearchAsync(" ")` calls `GetAllAsync` and creates only one context. |
| `NestedSearch_DoesNotOpenASecondContext_ThatCouldStartAnIndependentTransaction` | While the nested query is held at connection open, only one context exists and no transaction is active. |
| `OperationScope_IsClearedAfterCompletion_SoTheNextCallGetsANewContext` | After nested completion the next public call receives a different context. |
| `NestedFailure_ClearsScope_AndDoesNotPoisonTheFollowingOperation` | A nested query failure disposes the shared context and does not poison the next call. |
| `AsyncExecution_DoesNotLeakScopeIntoAnUnrelatedOperation` | A nested `SearchAsync` held in flight does not leak its context into a parallel `GetByIdAsync`. |

### C. Concurrency

Synchronization uses `Barrier` and `TaskCompletionSource`. No timing sleeps.

| Test | What it proves |
| --- | --- |
| `TwoIndependentOperations_DoNotShareADbContext` | Two public operations blocked together in `CreateDbContext` receive distinct contexts. |
| `ParallelOperations_KeepDistinctContexts_WhileBothAreInFlight` | Two held operations keep distinct live contexts and empty change trackers. |
| `ScopeState_DoesNotCrossContaminateParallelExecutionFlows` | Nested `SearchAsync` and independent `GetByIdAsync` create two contexts, not one leaked scope. |

### D. Cross-service transaction behavior

| Test | What it proves |
| --- | --- |
| `HardDelete_CreatesOneOperationContext_BeforeDocumentLinkServiceCanRun` | Factory-mode `HardDeleteAsync` creates and disposes one context. |
| `Create_CreatesOneOperationContext_BeforeDocumentAndAssessmentServicesCanRun` | Factory-mode `CreateAsync` with self-assessment still uses one operation context offline. |
| `DocumentLinkService_UsesTheCallerContext_AndDoesNotOpenItsOwn` | `RemoveEmployeeAsync` uses the supplied context and does not dispose it. |
| `AssessmentService_UsesTheCallerContext_AndDoesNotOpenItsOwn` | `HistoryAsync` uses the supplied context and does not dispose it. |
| `IndependentCreateAttempts_RemainIsolated_WhenValidationFailsOnSeparateContexts` | Two failing creates use distinct contexts. |
| SQL tests in sections D/E | Shared context, one transaction, rollback, and isolation on a disposable isolated SQL database. |

### E. Failure paths

| Test | What it proves |
| --- | --- |
| `NestedCallException_DisposesTheSharedOperationContextOnce` | Nested `SearchAsync` failure disposes the single shared context once. |
| `FactoryCreationFailure_DoesNotLeaveAContext_AndTheNextCallCanCreateOne` | A throwing factory leaves no context; the next call can create one. |
| `FactoryCreationFailure_DuringAWrite_DoesNotCallSaveChanges` | `SoftDeleteAsync` fails at factory creation and never reaches `SaveChanges`. |
| `QueryFailure_DisposesTheContext_AndAFollowUpOperationStillWorks` | A query failure disposes the context; the next operation creates a new one. |
| `UnauthorizedWrite_StillDisposesTheContextCreatedByEnter` | `UpdateAsync` creates the context before the access check and still disposes it. |
| `CancellationDuringNestedSearch_DisposesTheSingleSharedContext` | Cancelling nested search disposes the shared context; a later operation is independent. |

## SQL fixture safety design

The fail-closed `HR_DI_LIFETIME` fixture from tests-002 was kept unchanged.

1. **Never drop, alter, or recreate `Personnel`.** Create/drop statements run only against a validated `HR_DI_LIFETIME_<32 hex>` name. `Personnel` is rejected by name validation before any identifier is quoted.
2. **Never use `Personnel` as a target or fallback.** Configured connection strings whose catalog is `Personnel` are rejected before connect. Test connections are built only with the generated database name. Open connections whose catalog is `Personnel` abort immediately.
3. **Dedicated unique database per fixture instance.** Each fixture instance generates `HR_DI_LIFETIME_` plus a GUID `N` token, then validates the prefix and token with `^HR_DI_LIFETIME_[0-9A-F]{32}$`.
4. **Refuse to run if the target database already exists.** After identity checks, `DB_ID` of the generated name must be null. An existing name aborts without reuse or drop.
5. **Explicit test-only opt-in and isolated server identity.** SQL tests skip unless `HR_DI_LIFETIME_SQL_OPT_IN=CREATE_DISPOSABLE_HR_DI_LIFETIME_DATABASE`. Opt-in also requires `HR_DI_LIFETIME_SQL` and `HR_DI_LIFETIME_SQL_SERVER_IDENTITY`. After connecting to `master`, `@@SERVERNAME` or `SERVERPROPERTY('ServerName')` must match the expected identity, and `SERVERPROPERTY('MachineName')` must be present. The instance is refused if a read-only `DB_ID(N'Personnel')` probe finds a `Personnel` database. That probe does not open, alter, or use `Personnel`.
6. **Cleanup targets only the database created by this fixture instance.** Drop requires `createdByThisFixture`, the exact generated name, the `HR_DI_LIFETIME_` prefix, and a matching `dbo.__HR_DI_LIFETIME_OWNER` marker written by this fixture instance.
7. **Any uncertainty aborts without modification.** Missing identity, catalog mismatch, ownership mismatch, unexpected extra marker rows, or a cleanup name that is not the generated name all throw and leave the server unchanged.
8. **Opt-in setup failures fail loudly.** If opt-in is absent, SQL tests skip for an offline run. If opt-in is present and configuration, identity, isolation, create, schema, or marker checks fail, initialization throws. Failures are not converted into skipped tests.

`HR_TEST_SQL` is not an opt-in for these tests and is ignored by this fixture.

Offline safety tests in `DiLifetimeSqlFixtureSafetyTests` exercise name validation, `Personnel` rejection, skip-versus-fail-closed decisions, cleanup ownership rules, and schema-batch guards without opening a SQL connection.

## SQL-SERVER-REQUIRED

These behaviors need a real SQL Server because `PersonnelDbContext` maps `HierarchyId`, InMemory/SQLite cannot build that model, and successful persistence cannot run on the offline closed endpoint. Each test has trait `Requirement=SQL-SERVER-REQUIRED` and skips unless the dedicated DI lifetime SQL opt-in is set.

| Test | Behavior |
| --- | --- |
| `SuccessfulIndependentReads_UseAndDisposeSeparateContexts` | Successful `GetAllAsync` calls use and dispose independent contexts. |
| `NestedSearch_ReusesContext_AndDoesNotStartATransaction` | Nested search reuses one context and starts no transaction. |
| `ConcurrentReads_DoNotShareTrackedEntities` | Parallel `GetByIdAsync` calls use distinct contexts and return distinct instances. |
| `Create_SharesOneContextAndOneTransaction_WithDocumentLinkAndAssessmentServices` | `CreateAsync` runs `DocumentLinkService` and `AssessmentService` on the same context; one transaction starts and commits; assessment writes occur while that transaction is current. |
| `HardDelete_PassesTheOperationContextToDocumentLinkService` | `HardDeleteAsync` issues `Document` commands on the operation context and removes the employee. |
| `AssessmentFailure_RollsBackTheEmployeeInsert_AndDisposesTheContext` | A forced second `SaveChanges` failure rolls back the employee insert. |
| `SaveChangesFailure_OnSoftDelete_DisposesTheContext_AndLeavesTheRowUnchanged` | `SoftDeleteAsync` `SaveChanges` failure disposes the context and leaves `IsDeleted` false. |
| `TransactionCommitFailure_RollsBack_AndDisposesTheContext` | A forced commit failure leaves the employee unpersisted and disposes the context. |
| `TransactionStartFailure_DisposesTheContext_AndDoesNotPersist` | A forced transaction-start failure disposes the context and persists nothing. |
| `IndependentCreates_RemainIsolated_WhenOneTransactionFails` | A successful create remains committed when a later independent create fails at commit. |

## Validation

Environment:

- .NET SDK 10.0.405
- `HR_TEST_SQL` unset
- `HR_DI_LIFETIME_SQL_OPT_IN` unset
- `HR_DI_LIFETIME_SQL` unset
- `HR_DI_LIFETIME_SQL_SERVER_IDENTITY` unset
- `PERSONNEL_CONNECTION` unset
- No connection was opened to SQL Server, LocalDB, or any `Personnel` database

Release build:

```
dotnet build HR.slnx -c Release -p:EnableWindowsTargeting=true -p:TreatWarningsAsErrors=true
```

- Succeeded
- Warnings: 0
- Errors: 0

Complete offline suite (`dotnet test HR.Tests/HR.Tests.csproj -c Release --no-build`):

- Total: 238
- Passed: 212
- Failed: 0
- Skipped: 26

Baseline on `efce1222099447df2d2efaa723c230e63fc041a8` before these tests: Total 190, Passed 174, Skipped 16, Failed 0.  
Added: 35 ported tests (25 passed offline, 10 skipped as `SQL-SERVER-REQUIRED`) and 13 offline fixture-safety tests (13 passed).

Focused DI lifetime tests (`dotnet test HR.Tests/HR.Tests.csproj -c Release --no-build --filter FullyQualifiedName~DiLifetime`):

- Total: 48
- Passed: 38
- Failed: 0
- Skipped: 10

The 38 passed focused tests are the 25 ported offline lifetime tests plus the 13 fixture-safety tests. The 10 skipped tests are the `SQL-SERVER-REQUIRED` cases.

Focused creation-site tests (`dotnet test HR.Tests/HR.Tests.csproj -c Release --no-build --filter "FullyQualifiedName~UiCreationSiteAudit|FullyQualifiedName~DiFinalizationFactoryLifetime"`):

- Total: 28
- Passed: 28
- Failed: 0
- Skipped: 0

Those 28 tests are Morgan's 6 `UiCreationSiteAuditTests` facts plus the 22 `DiFinalizationFactoryLifetimeTests` facts, including the three creation-site/lifetime facts Morgan added on the baseline.

Combined focused DI lifetime and creation-site tests (`--filter "FullyQualifiedName~DiLifetime|FullyQualifiedName~UiCreationSiteAudit|FullyQualifiedName~DiFinalizationFactoryLifetime"`):

- Total: 76
- Passed: 66
- Failed: 0
- Skipped: 10

### Skipped tests (complete offline suite)

Legacy `HR_TEST_SQL` skips (16). These use the unmodified `HR.Tests/SqlServerFixture.cs` and skip because `HR_TEST_SQL` was unset:

1. `HR.Tests.AssignmentTests.AssignedTest_StaysPending_UntilItIsSubmitted`
2. `HR.Tests.AssignmentTests.DeletedEmployee_DropsOutOfAssessmentLists`
3. `HR.Tests.AssignmentTests.SecondPendingAssignment_OfTheSameTest_IsRejected`
4. `HR.Tests.AuthFlowTests.InitialAdmin_Login_Lockout_AndViewerCannotMutate`
5. `HR.Tests.DashboardFlowTests.DatabaseSnapshot_CountsARealHire_AndIsEmptyWithoutPeople`
6. `HR.Tests.DashboardFlowTests.MaterializedSnapshot_StaysReadable_AfterTheOwningContextIsDisposed`
7. `HR.Tests.DepartmentRulesTests.Edit_SavesRolesAndSecurity_AndDelete_BlocksChildrenAndEmployees`
8. `HR.Tests.DirectManagerTests.DepartmentIsOptional_AndDirectManagerComesFromThatDepartment`
9. `HR.Tests.EmployeeDeleteTests.SoftDelete_HidesFromRoster_AndHardDelete_ClearsRelatedRows`
10. `HR.Tests.EmployeeDepartmentFlowTests.ListAddSaveEditDeleteRestoreHardDelete_AndDepartmentDelete`
11. `HR.Tests.EmployeeFileFlowTests.Create_StoresResumeAndIdCard_ReplaceAndRemove_DoNotDuplicate`
12. `HR.Tests.EmployeeFormFieldFlowTests.CreateAndEdit_RoundTripPostalCodeAndPosition`
13. `HR.Tests.InterviewTests.SaveInterview_StoresTranscriptAndAudio_AndReadsThemBack`
14. `HR.Tests.LeaveFlowTests.RegisterAndEndLeave_ChangesRosterStatus_AndViewerCannotRegister`
15. `HR.Tests.LookupSeedTests.ClosedLookups_AreSeededWithStableIds`
16. `HR.Tests.PhotoSelfAssessmentUpdateTests.Update_WithExistingSelfAssessment_AndANewPhoto_Saves`

DI lifetime `SQL-SERVER-REQUIRED` skips (10). These skip because `HR_DI_LIFETIME_SQL_OPT_IN` was unset:

17. `HR.Tests.DiLifetimeSqlServerTests.AssessmentFailure_RollsBackTheEmployeeInsert_AndDisposesTheContext`
18. `HR.Tests.DiLifetimeSqlServerTests.ConcurrentReads_DoNotShareTrackedEntities`
19. `HR.Tests.DiLifetimeSqlServerTests.Create_SharesOneContextAndOneTransaction_WithDocumentLinkAndAssessmentServices`
20. `HR.Tests.DiLifetimeSqlServerTests.HardDelete_PassesTheOperationContextToDocumentLinkService`
21. `HR.Tests.DiLifetimeSqlServerTests.IndependentCreates_RemainIsolated_WhenOneTransactionFails`
22. `HR.Tests.DiLifetimeSqlServerTests.NestedSearch_ReusesContext_AndDoesNotStartATransaction`
23. `HR.Tests.DiLifetimeSqlServerTests.SaveChangesFailure_OnSoftDelete_DisposesTheContext_AndLeavesTheRowUnchanged`
24. `HR.Tests.DiLifetimeSqlServerTests.SuccessfulIndependentReads_UseAndDisposeSeparateContexts`
25. `HR.Tests.DiLifetimeSqlServerTests.TransactionCommitFailure_RollsBack_AndDisposesTheContext`
26. `HR.Tests.DiLifetimeSqlServerTests.TransactionStartFailure_DisposesTheContext_AndDoesNotPersist`

## SQL tests not executed

The 10 `SQL-SERVER-REQUIRED` DI lifetime tests were **not executed**.

Reason: this task forbids executing SQL tests, setting SQL opt-in environment variables, and connecting to SQL Server, LocalDB, or `Personnel`. The rewritten fixture is fail-closed and was not authorized for a SQL run. No SQL opt-in environment variables were set. No connection was made to production SQL Server, LocalDB, or any existing `Personnel` database. These tests are reported as skipped in the offline runs, not as passed.

The 16 legacy SQL tests that depend on `HR.Tests/SqlServerFixture.cs` were also not executed. That fixture was not modified and `HR_TEST_SQL` was not set.

## Personnel is never targeted

Confirmed for this fixture and for this validation run:

- The rewritten fixture never drops, alters, recreates, or opens `Personnel`.
- `Personnel` is never used as a test catalog or fallback.
- Offline tests use `Database=unused` on a closed local endpoint, or skip before any SQL connection.
- This validation run did not set SQL opt-in variables and did not connect to SQL Server.

## Incompatibilities

None. The tests-002 files compiled and passed on `efce1222099447df2d2efaa723c230e63fc041a8` without adaptation. Morgan's source changes and creation-site tests remained in place.

## Remaining limitations

- Successful persistence, tracked writes, and real transactions remain covered only by the unexecuted `SQL-SERVER-REQUIRED` tests.
- `EmployeeService` public methods do not accept `CancellationToken`. Cancellation tests cancel the in-flight connection open through a test interceptor.
- `DbScript.sql` stores `self-sliders` with no level rows. The fixture seeds those four levels on the isolated test database only, after a future authorized SQL run. That production catalog gap was not changed.
- If setup fails after `CREATE DATABASE` and before the ownership marker is written, cleanup refuses to drop because ownership is uncertain. That fail-closed leftover would be an isolated `HR_DI_LIFETIME_*` database, never `Personnel`.
- The pre-existing `HR.Tests/SqlServerFixture.cs` still contains drop/create logic for `Personnel` when `HR_TEST_SQL` is set. It was not modified in this task, was not executed, and is outside the rewritten DI lifetime fixture.
- SQL execution remains blocked until independent review and explicit authorization of the new fixture.
