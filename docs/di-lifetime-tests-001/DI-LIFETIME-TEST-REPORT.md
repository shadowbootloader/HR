# DI lifetime tests — TASK-DI-LIFETIME-TESTS-001

Baseline: `e36eeb959af3db81482450ddf21d8c0f1d9a9c55`  
Branch: `di/lifetime-tests-001`  
Scope: tests under `HR.Tests` and this report. Application source, migrations, and SQL scripts were not changed.

## Architecture under test

- Composition root `HR/Composition/AppComposition.cs` registers `IDbContextFactory<PersonnelDbContext>` as a singleton and removes the shared `PersonnelDbContext` from the root provider.
- `EmployeeService(IDbContextFactory<PersonnelDbContext>)` keeps the factory, creates one context per public operation in `Enter()`, stores it in `AsyncLocal<PersonnelDbContext?>`, and disposes it in `OperationScope.DisposeAsync`.
- Nested public calls reuse the ambient operation context because `Enter()` returns `OperationScope.None` when `_operation.Value` is already set.
- `DocumentLinkService` never owns a context; `EmployeeService.CreateAsync`, `UpdateAsync`, and `HardDeleteAsync` pass the operation `Db`.
- `AssessmentService(PersonnelDbContext)` borrows the caller context. `SaveAttemptAsync` starts a transaction only when `CurrentTransaction` is null, so a shared context joins the `EmployeeService` transaction.

## Newly added tests

35 tests in total: 25 offline, 10 marked `SQL-SERVER-REQUIRED`.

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
| SQL tests in section D/E | Shared context, one transaction, rollback, and isolation on a real SQL Server. |

### E. Failure paths

| Test | What it proves |
| --- | --- |
| `NestedCallException_DisposesTheSharedOperationContextOnce` | Nested `SearchAsync` failure disposes the single shared context once. |
| `FactoryCreationFailure_DoesNotLeaveAContext_AndTheNextCallCanCreateOne` | A throwing factory leaves no context; the next call can create one. |
| `FactoryCreationFailure_DuringAWrite_DoesNotCallSaveChanges` | `SoftDeleteAsync` fails at factory creation and never reaches `SaveChanges`. |
| `QueryFailure_DisposesTheContext_AndAFollowUpOperationStillWorks` | A query failure disposes the context; the next operation creates a new one. |
| `UnauthorizedWrite_StillDisposesTheContextCreatedByEnter` | `UpdateAsync` creates the context before the access check and still disposes it. |
| `CancellationDuringNestedSearch_DisposesTheSingleSharedContext` | Cancelling nested search disposes the shared context; a later operation is independent. |

## SQL-SERVER-REQUIRED

These behaviors need a real SQL Server because `PersonnelDbContext` maps `HierarchyId`, InMemory/SQLite cannot build that model, and `EnsureCreated` fails on SQL Server cascade paths. Each test has trait `Requirement=SQL-SERVER-REQUIRED` and skips unless `HR_TEST_SQL` is set.

The fixture applies `HR/DB/DbScript.sql`, which is the schema script present on this baseline. It also inserts the four `self-sliders` levels when that catalog row has none, so `AssessmentService.EnsureSelfAssessmentAsync` can update existing level rows instead of issuing updates for unsaved GUID keys.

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

- .NET SDK 10.0.116
- `HR_TEST_SQL` unset for the official offline suite
- Existing `SqlServerFixture` still looks for `HR/DB/LastPersonnel.sql`, which is not on this baseline; the pre-existing 16 SQL tests therefore skip even if a server is present

Offline suite (`dotnet test HR.Tests/HR.Tests.csproj -c Release`):

- Total: 197
- Passed: 171
- Failed: 0
- Skipped: 26

Baseline before these tests: Total 162, Passed 146, Skipped 16, Failed 0.  
Added: 35 tests (25 passed offline, 10 skipped as `SQL-SERVER-REQUIRED`).

Release build:

- `dotnet build HR.slnx -c Release -p:EnableWindowsTargeting=true` succeeded, 0 warnings, 0 errors
- Same build with `-warnaserror` succeeded, 0 warnings, 0 errors

Local SQL verification, not part of the official offline count: with `HR_TEST_SQL` pointing at a local SQL Server 2025 instance, the 10 `SQL-SERVER-REQUIRED` tests passed (Failed 0, Passed 10, Skipped 0, Total 10).

## Deferred notes

- `EmployeeService` public methods do not accept `CancellationToken`. Cancellation tests cancel the in-flight connection open through a test interceptor.
- Offline query paths use a closed SQL endpoint and fail on model or connection errors after `Enter()` has created the context. Successful persistence, tracked writes, and real transactions are covered only by the `SQL-SERVER-REQUIRED` tests.
- `DbScript.sql` stores `self-sliders` with no level rows. Production `ApplyStoredLevels` then adds levels with explicit GUIDs, and EF issues `UPDATE` statements that affect 0 rows. The SQL fixture seeds those four levels so the shared-context create path can be exercised. That production catalog gap is recorded here and was not changed.
