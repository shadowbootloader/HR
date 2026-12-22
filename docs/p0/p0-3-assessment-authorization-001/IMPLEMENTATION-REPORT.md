# P0-3 Assessment Authorization — Implementation Report

Task: `TASK-SAMI-P0-3-ASSESSMENT-AUTHORIZATION-001`

## Parent and branch

| Item | Value |
|---|---|
| Exact parent SHA | `51fa53915960ad35662b3e3fcabe7ed0da919d87` |
| Branch | `p0/p0-3-assessment-authorization-001` |
| Architecture reference | Master P0-3 — MFSA-004, MFSA-039, MFSA-040 |

The repository at the parent commit contains no documents that mention `MFSA-004`, `MFSA-039`, `MFSA-040`, or `P0-3`. The implementation follows the task scope: Viewer users must not start or save assessment attempts, and authorization must hold at the service layer as well as in the UI.

Viewer remains a read-only role (`README.md`: بیننده / فقط مشاهده). Existing list, history, pending, and score reads stay available to Viewer. Mutations that start, save, create, or assign assessments require people-management (`Admin` or `HR`), matching `AccessGuard.RequirePeopleManagement()` already used by `AssignAsync` and `CreateAsync`.

## Files changed

- `HR.Core/Services/Assessments/AssessmentAccess.cs` (new)
- `HR.Core/Services/Assessments/AssessmentService.cs`
- `HR/Pages/EmployeeAssessmentCenterPage.xaml.cs`
- `HR/Pages/AssessmentEditorPage.xaml`
- `HR/Pages/AssessmentEditorPage.xaml.cs`
- `HR/Pages/AssessmentTestShellPage.xaml.cs`
- `HR.Tests/AssessmentAuthorizationTests.cs` (new)
- `HR.Tests/DiFinalizationFactoryLifetimeTests.cs`
- `docs/p0/p0-3-assessment-authorization-001/IMPLEMENTATION-REPORT.md` (this report)

## Service-layer authorization (MFSA-004)

`AssessmentService.SaveAttemptAsync` now calls `AccessGuard.RequirePeopleManagement()` as its first statement, before the empty-employee check and before `Enter()` creates a `DbContext`. A Viewer or signed-out caller cannot persist an attempt by invoking the service directly.

Other attempt-mutation entry points inspected:

| Method | Change |
|---|---|
| `SaveAttemptAsync` | Guard added at the top. This is the authoritative persist path. |
| `RecordSelfAssessmentAsync` | Guard added at the top, before `EnsureSelfAssessmentAsync` and before the nested `SaveAttemptAsync` call. Direct invocation cannot seed or write a self-assessment attempt. `EmployeeService.CreateAsync` / `UpdateAsync` already require people management before they call this method. |
| `AssignAsync` | Already guarded. Unchanged. |
| `CreateAsync` | Already guarded. Unchanged. |
| `ListAsync`, `GetByCodeAsync`, `HistoryAsync`, `PendingAsync`, `ScoreAveragesAsync`, `RecentAsync` | Left readable so Viewer can still view existing assessments and results. |

`EnsureManagerSeedAsync`, `EnsurePersonalityAsync`, and `EnsureSelfAssessmentAsync` remain unguarded because the existing read paths call them while listing definitions. They are catalog seed helpers, not attempt start/save APIs.

## UI-layer authorization (MFSA-039, MFSA-040)

Shared seam: `AssessmentAccess` reads `AuthSession.Current?.CanManagePeople`, the same convention used by employee, department, and leave pages.

### EmployeeAssessmentCenterPage (MFSA-039)

- Constructor still hides `BtnNewTest` and `AssignPanel` when the session cannot manage people.
- `CreateRow` attaches `RowClick` only when `AssessmentAccess.CanStartAttempt` is true. For Viewer, rows are not hit-testable, so the take-test action is disabled.
- `NewRow_RowClick` returns immediately for an unauthorized session and does not navigate to `AssessmentTestShellPage`.
- `BtnNewTest_Click` still refuses to open the editor without people management.

Viewer can still open the assessment center, pick an employee, and see existing scores and history.

### AssessmentEditorPage (MFSA-040)

- Load-time `ApplyEditorGate()` runs in the constructor.
- Unauthorized sessions collapse `EditorForm`, show `UnauthorizedText` (`ساخت آزمون فقط برای مدیر و منابع انسانی است.`), and disable add/save.
- `AddQuestion_Click` and `Save_Click` call `EnsureEditorAccess()` so a programmatic open cannot add questions or submit.

HR and Admin still see the existing editor layout and save path.

### AssessmentTestShellPage

If the shell is opened without people management, the constructor applies `ApplyUnauthorizedGate()`: it does not mark the session in progress, hides previous/next, and `BtnNext_Click` / `BtnPrev_Click` return without submitting.

## Regression tests

`HR.Tests/AssessmentAuthorizationTests.cs` signs in Viewer, HR, and Admin at runtime against `AuthSession`.

Runtime checks:

- `AssessmentAccess.CanManageAssessments` / `CanStartAttempt` / `CanOpenEditor` are false for Viewer and a signed-out session, and true for HR and Admin.
- Viewer `SaveAttemptAsync` throws `UnauthorizedAccessException` with the people-management message and creates **zero** contexts (`TrackingFactory.CreateCalls == 0`).
- Signed-out `SaveAttemptAsync` does the same.
- HR and Admin `SaveAttemptAsync` pass the guard: empty employee id reaches the existing validation message without creating a context; a non-empty payload opens one tracking context and fails later on the dummy SQL connection (`HierarchyId`), which proves authorization did not reject them.
- Viewer `RecordSelfAssessmentAsync` throws unauthorized before a context is created.
- HR and Admin `RecordSelfAssessmentAsync` pass the guard and open a context.
- Viewer `CreateAsync` and `AssignAsync` remain unauthorized with zero contexts.
- HR and Admin `CreateAsync` pass the guard and open a context.
- Viewer `HistoryAsync` still opens a context, confirming read access was preserved.

Static / supplementary:

- `AssessmentUiPages_CallTheSharedAccessSeam` confirms the three pages call `AssessmentAccess` and the editor/shell gate methods. This is not the only proof; the service and access-seam tests execute at runtime.

Existing lifetime tests `AssessmentSaveAttempt_DisposesTheContext_WhenTheEmployeeCheckThrows` and `AssessmentEmptyEmployee_DoesNotCreateAContext` now sign in as HR, because `SaveAttemptAsync` rejects an unsigned session before those later checks.

WPF page instances are not hosted in the `net10.0` offline suite. UI gating is covered by the runtime `AssessmentAccess` seam that the pages call, plus the source confirmation that those pages use the seam.

## Validation

Release build:

```text
dotnet build HR.slnx -c Release -p:EnableWindowsTargeting=true -p:TreatWarningsAsErrors=true
```

Result: succeeded, 0 warnings, 0 errors.

Complete offline suite (`HR_TEST_SQL` unset; SQL Server / LocalDB not used):

```text
dotnet test HR.slnx -c Release --no-build
```

| Total | Passed | Failed | Skipped |
|---|---|---|---|
| 333 | 298 | 0 | 35 |

Focused P0-3 tests:

```text
dotnet test HR.Tests/HR.Tests.csproj -c Release --no-build --filter FullyQualifiedName~AssessmentAuthorizationTests
```

| Total | Passed | Failed | Skipped |
|---|---|---|---|
| 18 | 18 | 0 | 0 |

## Restrictions confirmed

- No database migrations or schema changes.
- No SQL Server / LocalDB execution. `HR_TEST_SQL` and related SQL opt-in variables were not set. The `Personnel` database was not touched.
- Recovery and SQL fixture infrastructure were not modified.
- No broad UI redesign. HR and Admin keep the existing assessment center, editor, and take-test layout.
- No pull request and no merge.
