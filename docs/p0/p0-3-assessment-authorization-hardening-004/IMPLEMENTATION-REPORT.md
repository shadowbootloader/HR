# P0-3 Assessment Authorization Test Hardening — Implementation Report

Task: `TASK-SAMI-P0-3-ASSESSMENT-AUTHORIZATION-TEST-HARDENING-004`

## Parent and branch

| Item | Value |
|---|---|
| Exact parent SHA | `03caf4df5db157660a6eaa87543f8d793ec3c564` |
| Branch | `p0/p0-3-assessment-authorization-hardening-004` |
| Previous P0-3 change | `docs/p0/p0-3-assessment-authorization-001/IMPLEMENTATION-REPORT.md` |

This change starts from the exact parent commit above and is a single descendant commit on `p0/p0-3-assessment-authorization-hardening-004`. The parent commit was not modified.

## Scope

The previous P0-3 work added service-boundary people-management guards and UI gates. Its offline tests mostly proved that Viewer / signed-out callers were rejected before a `DbContext` was created, and that HR / Admin passed the guard and then failed later on a dummy SQL Server connection (`HierarchyId`). Those checks did not persist assessment rows.

This task strengthens P0-3 with behavioral tests that call the real `AssessmentService` (and the nested `EmployeeService` self-assessment path) against real SQLite relational persistence, then verify rows in a fresh context. Service-boundary transaction and `ChangeTracker` gaps found by those tests were fixed. Unrelated P0-4 Leave, P0-6 Last Admin, and P0-7 filesystem work was not modified.

## Files changed

- `HR.Core/Services/Assessments/AssessmentService.cs`
- `HR.Tests/HR.Tests.csproj` (adds `Microsoft.EntityFrameworkCore.Sqlite` 10.0.15 for the test project only)
- `HR.Tests/SqlitePersonnelStore.cs` (new)
- `HR.Tests/AssessmentAuthorizationBehavioralTests.cs` (new)
- `HR.Tests/AssessmentAuthorizationTests.cs` (header only: classifies the existing helper / dummy-connection tests)
- `docs/p0/p0-3-assessment-authorization-hardening-004/IMPLEMENTATION-REPORT.md` (this report)

No production schema, migration, Recovery, `FeatureEnabled`, Leave, last-admin, or filesystem files were changed.

## Persistence architecture exercised

Behavioral tests use `SqlitePersonnelStore`:

- One open in-memory SQLite connection (`Data Source=:memory:`) with `PRAGMA foreign_keys = ON`.
- `OfflinePersonnelDbContext`, which stores SQL Server `HierarchyId` as text and clears the Geo computed-column SQL, matching the existing offline employee-read stand-in.
- EF Core `EnsureCreated()` against the current `PersonnelDbContext` model. This is a test-only SQLite schema create. It is not a production migration and does not change SQL Server schema.
- Real EF Core relational transactions (`BeginTransactionAsync` / `CommitAsync` / `RollbackAsync`).
- Fresh `OfflinePersonnelDbContext` instances for post-condition reads, so assertions are not taken from the same tracker that performed the write.

Service constructors exercised:

- Borrowed context: `new AssessmentService(db)` — the same constructor `EmployeeService.CreateAsync` / `UpdateAsync` use for `RecordSelfAssessmentAsync`.
- Factory context: `new AssessmentService(store.Factory())` — the constructor used by assessment UI pages.

Authorization is driven by `AuthSession` (`Viewer`, `HR`, `Admin`, or signed-out). Tests call the service methods directly, which is the UI-bypass path.

**SQLite is not SQL Server.** These tests prove EF Core relational behavior on SQLite: foreign keys, transactions, rollback, and fresh-context reads. They do **not** prove SQL Server locking, isolation, `hierarchyid`, identity, error numbers, or LocalDB/`Personnel` behavior.

## Service-boundary and transaction defects found and fixed

Authorization guards already present on the parent commit held:

- `SaveAttemptAsync`, `RecordSelfAssessmentAsync`, `AssignAsync`, and `CreateAsync` still require people management.
- `EmployeeService.CreateAsync` / `UpdateAsync` still require people management before they call `RecordSelfAssessmentAsync`.
- Viewer and signed-out writes did not insert attempt, answer, assignment, or self-assessment rows.

Two persistence defects were uncovered by the new SQLite tests and fixed in `AssessmentService`:

1. **Borrowed `ChangeTracker` poison after a failed attempt save.**  
   `SaveAttemptAsync` added the attempt and answers, then called `SaveChangesAsync`. If persistence failed, the method rolled back its own transaction (when it owned one) and rethrew, but left the failed `AssessmentAttempt` / `AssessmentAnswer` entities tracked as `Added`. A later `SaveChanges` on the same borrowed context could retry those poisoned inserts.  
   Fix: after rollback, `DiscardAttempt` detaches the failed attempt and its answers.

2. **`RecordSelfAssessmentAsync` multi-write atomicity.**  
   `RecordSelfAssessmentAsync` called `EnsureSelfAssessmentAsync`, which could insert the `self-sliders` catalog, and then called `SaveAttemptAsync`. Those were separate commits. A forced failure on the attempt save left the catalog rows in the database and left the failed attempt/answers tracked as `Added`.  
   Fix: `RecordSelfAssessmentAsync` now begins a transaction when none is current, so catalog seed/repair and the attempt save commit or roll back together. Nested `SaveAttemptAsync` still joins an existing transaction, including the `EmployeeService` create/update transaction. After failure, tracked assessment attempt/answer entities are detached; if this method owned the transaction, tracked catalog entities from the rolled-back seed are also detached.

`SaveAttemptAsync` still starts its own transaction only when `CurrentTransaction` is null, so borrowed employee-write transactions continue to own commit/rollback.

## Test classification

### A. Behavioral tests — real service + real SQLite relational persistence

File: `HR.Tests/AssessmentAuthorizationBehavioralTests.cs`  
Trait: `Category=BehavioralSqlite`  
Count: **19** executed, **19** passed, **0** failed, **0** skipped.

These tests call real service methods and read SQLite in a fresh context. They do not mock policy results.

#### Category 1 — Unauthorized write protection

| Test | What it proves |
|---|---|
| `SignedOut_SaveAttemptAsync_DoesNotWriteAttemptOrAnswerRows` | Signed-out `SaveAttemptAsync` on borrowed and factory constructors throws unauthorized; attempt/answer/employee counts stay unchanged. |
| `Viewer_SaveAttemptAsync_DoesNotWriteAttemptOrAnswerRows` | Viewer cannot save an attempt through either service constructor; persistence is unchanged. |
| `Viewer_RecordSelfAssessmentAsync_DoesNotWriteSelfAssessmentRows` | Viewer cannot submit a self-assessment; `self-sliders` catalog, attempts, and answers are not created. |
| `SignedOut_RecordSelfAssessmentAsync_DoesNotWriteSelfAssessmentRows` | Signed-out factory `RecordSelfAssessmentAsync` is rejected and writes nothing. |
| `Viewer_CreateAssignAndEmployeeWrites_DoNotCreatePartialAssessmentRows` | Viewer `CreateAsync`, `AssignAsync`, `EmployeeService.CreateAsync`, and `EmployeeService.UpdateAsync` throw unauthorized; no assessment definition, assignment, employee, or self-assessment row is added. |

#### Category 2 — Authorized workflows

| Test | What it proves |
|---|---|
| `HrAndAdmin_SaveAttemptAsync_PersistsOwnedAttemptAndAnswers` (HR, Admin) | Borrowed-context save persists one attempt and six answers; employee/assessment ownership matches; a forged client `TotalScore` of 999 is not stored. |
| `HrAndAdmin_FactorySaveAttemptAsync_PersistsThroughTheUiServiceConstructor` (HR, Admin) | The factory constructor used by UI pages persists the same owned attempt and answers. |
| `HrAndAdmin_RecordSelfAssessmentAsync_PersistsCatalogAttemptAndAnswers` (HR, Admin) | Permitted self-assessment seeds `self-sliders`, writes one attempt owned by the employee, and stores ten answers linked to those questions. |
| `Hr_EmployeeCreate_WithSelfAssessment_PersistsEmployeeAndLinkedAttempt` | HR `EmployeeService.CreateAsync` with self-assessment persists the employee, `EmployeeSelfAssessment`, and the nested assessment attempt/answers on the shared transaction. Authorization does not block this legitimate path. |

#### Category 3 — Failure and transaction behavior

| Test | What it proves |
|---|---|
| `SaveAttemptAsync_PersistenceFailure_LeavesNoPartialRows_AndRetrySucceeds` | A forced `SaveChanges` failure leaves zero attempt/answer rows in a fresh context; the borrowed tracker has no Added/Modified/Deleted attempt rows; retry on the same context succeeds cleanly. |
| `RecordSelfAssessmentAsync_FailureAfterCatalogWrite_RollsBackPartialRows_AndRetrySucceeds` | Failure on the second save (after catalog seed) rolls back catalog, questions, attempts, and answers; retry succeeds with one catalog, one attempt, and ten answers. |
| `BorrowedContext_JoinsOuterTransaction_AndFailureLeavesNoAssessmentRows` | Save joins an outer transaction; a persistence failure leaves the borrowed tracker free of dirty attempt rows; after outer rollback, retry on that context succeeds. |
| `BorrowedContext_OuterRollback_LeavesNoPersistedAssessmentRows` | A successful save inside an outer transaction is invisible to a fresh context after the outer rollback. |
| `FactorySaveAttemptAsync_PersistenceFailure_LeavesNoRows_AndRetryOnANewContextSucceeds` | Factory-path persistence failure leaves no rows; a later factory save succeeds. |

#### Category 4 — Regression coverage

| Test | What it proves |
|---|---|
| `Viewer_CanReadExistingHistoryPendingScoresAndRecentAttempts` | After HR writes history and a pending assignment, Viewer can still read `HistoryAsync`, `PendingAsync`, `ScoreAveragesAsync`, `RecentAsync`, and `ListAsync`. Existing manager-eval attempt/answer rows remain. |
| `AssessmentWriteEntryPoints_RequirePeopleManagementBeforePersistence` | Source confirmation that assessment write entry points and employee create/update still require people management, and that employee create/update still call `RecordSelfAssessmentAsync`. This is supplementary to the runtime SQLite tests. |

P0-4 Leave, P0-6 Last Admin, and P0-7 filesystem files were not edited. The offline suite still includes the existing Leave tests; the SQL Leave flow remains skipped because `HR_TEST_SQL` is unset.

### B. Mock-only / helper / dummy-connection tests

File: `HR.Tests/AssessmentAuthorizationTests.cs`  
Count: **18** executed, **18** passed, **0** failed, **0** skipped.

These are the original P0-3 tests. They sign in through `AuthSession` and call `AssessmentAccess` or `AssessmentService`, but they use a tracking factory or a dummy SQL Server connection. Successful HR/Admin cases stop at `HierarchyId` and do not persist rows. They remain useful as guard/lifetime checks. They are **not** the behavioral persistence proof for this task.

Other existing assessment tests (`AssessmentScoringIntegrityTests`, `AssessmentSeedTests`, `PersonalityAssessmentTests`, `SelfAssessmentLevelTests`) are scoring/catalog unit tests, not P0-3 persistence authorization tests.

### C. SQL Server tests present but NOT executed

`HR_TEST_SQL`, `HR_TEST_SQL_OPT_IN`, and `HR_DI_LIFETIME_SQL_OPT_IN` were unset. No SQL Server, LocalDB, `sqlcmd`, `HRSmoke`, or `Personnel` execution occurred.

The full offline suite skipped **35** SQL Server tests:

- `HR.Tests.AssignmentTests.AssignedTest_StaysPending_UntilItIsSubmitted`
- `HR.Tests.AssignmentTests.DeletedEmployee_DropsOutOfAssessmentLists`
- `HR.Tests.AssignmentTests.SecondPendingAssignment_OfTheSameTest_IsRejected`
- `HR.Tests.AuthFlowTests.InitialAdmin_Login_Lockout_AndViewerCannotMutate`
- `HR.Tests.DashboardFlowTests.DatabaseSnapshot_CountsARealHire_AndIsEmptyWithoutPeople`
- `HR.Tests.DashboardFlowTests.MaterializedSnapshot_StaysReadable_AfterTheOwningContextIsDisposed`
- `HR.Tests.DepartmentRulesTests.Edit_SavesRolesAndSecurity_AndDelete_BlocksChildrenAndEmployees`
- `HR.Tests.DiLifetimeSqlServerTests.AssessmentFailure_RollsBackTheEmployeeInsert_AndDisposesTheContext`
- `HR.Tests.DiLifetimeSqlServerTests.ConcurrentReads_DoNotShareTrackedEntities`
- `HR.Tests.DiLifetimeSqlServerTests.Create_SharesOneContextAndOneTransaction_WithDocumentLinkAndAssessmentServices`
- `HR.Tests.DiLifetimeSqlServerTests.CreateAsync_AssessmentFailure_RollsBackEmployeeAndDocumentRows`
- `HR.Tests.DiLifetimeSqlServerTests.CreateAsync_DocumentSelectAndWrite_RunInsideTheEmployeeTransaction`
- `HR.Tests.DiLifetimeSqlServerTests.CreateAsync_WhenTransactionStartFails_DocumentLinkHasNotRun`
- `HR.Tests.DiLifetimeSqlServerTests.HardDelete_PassesTheOperationContextToDocumentLinkService`
- `HR.Tests.DiLifetimeSqlServerTests.HardDeleteAsync_SaveChangesFailure_LeavesTheTransactionUncommitted`
- `HR.Tests.DiLifetimeSqlServerTests.HardDeleteAsync_UsesOneExplicitTransaction_CoveringReadsAndWrites`
- `HR.Tests.DiLifetimeSqlServerTests.HardDeleteAsync_WhenTransactionStartFails_DoesNotReadOrDelete`
- `HR.Tests.DiLifetimeSqlServerTests.IndependentCreates_RemainIsolated_WhenOneTransactionFails`
- `HR.Tests.DiLifetimeSqlServerTests.NestedSearch_ReusesContext_AndDoesNotStartATransaction`
- `HR.Tests.DiLifetimeSqlServerTests.SaveChangesFailure_OnSoftDelete_DisposesTheContext_AndLeavesTheRowUnchanged`
- `HR.Tests.DiLifetimeSqlServerTests.SuccessfulIndependentReads_UseAndDisposeSeparateContexts`
- `HR.Tests.DiLifetimeSqlServerTests.TransactionCommitFailure_RollsBack_AndDisposesTheContext`
- `HR.Tests.DiLifetimeSqlServerTests.TransactionStartFailure_DisposesTheContext_AndDoesNotPersist`
- `HR.Tests.DiLifetimeSqlServerTests.UpdateAsync_AssessmentFailure_RollsBackEmployeeAndDocumentRows`
- `HR.Tests.DiLifetimeSqlServerTests.UpdateAsync_DocumentAndAssessmentCommands_ShareTheEmployeeTransaction`
- `HR.Tests.DiLifetimeSqlServerTests.UpdateAsync_WhenTransactionStartFails_DocumentLinkHasNotRun`
- `HR.Tests.DirectManagerTests.DepartmentIsOptional_AndDirectManagerComesFromThatDepartment`
- `HR.Tests.EmployeeDeleteTests.SoftDelete_HidesFromRoster_AndHardDelete_ClearsRelatedRows`
- `HR.Tests.EmployeeDepartmentFlowTests.ListAddSaveEditDeleteRestoreHardDelete_AndDepartmentDelete`
- `HR.Tests.EmployeeFileFlowTests.Create_StoresResumeAndIdCard_ReplaceAndRemove_DoNotDuplicate`
- `HR.Tests.EmployeeFormFieldFlowTests.CreateAndEdit_RoundTripPostalCodeAndPosition`
- `HR.Tests.InterviewTests.SaveInterview_StoresTranscriptAndAudio_AndReadsThemBack`
- `HR.Tests.LeaveFlowTests.RegisterAndEndLeave_ChangesRosterStatus_AndViewerCannotRegister`
- `HR.Tests.LookupSeedTests.ClosedLookups_AreSeededWithStableIds`
- `HR.Tests.PhotoSelfAssessmentUpdateTests.Update_WithExistingSelfAssessment_AndANewPhoto_Saves`

No new SQL Server tests were added.

## Validation

Release build:

```text
dotnet build HR.slnx -c Release -p:EnableWindowsTargeting=true -p:TreatWarningsAsErrors=true
```

Result: succeeded, **0 warnings, 0 errors**.

Complete offline suite (`HR_TEST_SQL` unset; SQL Server / LocalDB not used):

```text
dotnet test HR.slnx -c Release --no-build
```

| Total | Passed | Failed | Skipped |
|---|---|---|---|
| 381 | 346 | 0 | 35 |

Focused behavioral assessment authorization tests:

```text
dotnet test HR.Tests/HR.Tests.csproj -c Release --no-build --filter FullyQualifiedName~AssessmentAuthorizationBehavioralTests
```

| Total | Passed | Failed | Skipped |
|---|---|---|---|
| 19 | 19 | 0 | 0 |

Existing helper / dummy-connection P0-3 tests:

```text
dotnet test HR.Tests/HR.Tests.csproj -c Release --no-build --filter FullyQualifiedName~AssessmentAuthorizationTests
```

| Total | Passed | Failed | Skipped |
|---|---|---|---|
| 18 | 18 | 0 | 0 |

## Restrictions confirmed

- Started from exact parent `03caf4df5db157660a6eaa87543f8d793ec3c564`. That commit was not modified.
- Work is on branch `p0/p0-3-assessment-authorization-hardening-004`.
- No pull request and no merge.
- No production database access.
- No SQL Server, LocalDB, `sqlcmd`, `HRSmoke`, or `Personnel` execution. `HR_TEST_SQL` was unset.
- No schema or migration changes. SQLite `EnsureCreated()` is test-only.
- No Recovery or `FeatureEnabled` changes.
- No broad UI redesign.
- P0-4 Leave, P0-6 Last Admin, and P0-7 filesystem work were not modified.

## Remaining limitations

- **SQLite is not SQL Server proof.** Passing SQLite relational tests does not prove SQL Server transaction, lock, `hierarchyid`, constraint, or error behavior.
- **SQL Server / LocalDB execution was NOT TESTED.** The 35 skipped tests above were not run.
- **WPF interactive runtime was NOT TESTED.** Pages were not hosted. UI bypass is covered by direct service calls; existing UI gate source checks remain in `AssessmentAuthorizationTests`.
- `ListAsync`, `GetByCodeAsync`, and related read paths can still seed assessment catalogs without people management. That is existing read-path catalog repair, not an attempt start/save API. Viewer writes of attempts, self-assessments, assignments, and new definitions remain blocked.
- The parameterless `new AssessmentService()` constructor still opens the production SQL Server connection string. Offline tests do not use it.
- After an outer caller rolls back a transaction that `SaveAttemptAsync` joined, the borrowed tracker can still hold now-uncommitted entities until that caller clears or disposes the context. Fresh-context reads confirm the rollback. `EmployeeService` disposes its operation context after create/update.
