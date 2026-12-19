# DI Finalization Windows Validation Report — `TASK-MARTIN-DI-WINDOWS-VALIDATION-003`

## 1. Scope and Provenance

| Field | Value |
|---|---|
| Repository | `https://github.com/shadowbootloader/HR` |
| Validated implementation commit | `2f031841853162b4e13c39d3e7db4cbcbf66ee60` (`fix(di): scope overview, assessment center, and supplementary contexts`) |
| Exact parent of implementation commit | `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` (`integrate(ui): combine UI-007 ancestry with UI-005 on the DI baseline`) |
| Exact tree SHA of implementation commit | `522b8aa0680bd7be222786dff449c06f33f2c099` |
| Source remote branch | `origin/di/finalization-implementation-001` |
| Documentation branch | `docs/di-windows-validation-003` (based directly on `2f031841853162b4e13c39d3e7db4cbcbf66ee60`, docs-only) |
| Windows environment | Microsoft Windows 11 Enterprise, Version `10.0.26300`, Build `26300` (`DESKTOP-C119185`), Windows PowerShell `5.1.26100.10248` |
| .NET SDK & runtimes | SDK `11.0.101` (`8.0.428` also installed); `Microsoft.NETCore.App 10.0.16` and `Microsoft.WindowsDesktop.App 10.0.16` used for `net10.0` / `net10.0-windows` |
| SQL / Database / LocalDB / Migrations | **NONE (NOT EXECUTED)** |
| Source / Test modifications | **NONE** |
| Interactive WPF UI runtime validation | **NOT PERFORMED** (static audit + Release build + headless offline tests only) |
| Final status | **PASS (Windows Release Build, Offline Suite, and 19 Focused DI Lifetime Tests) — Interactive WPF UI Runtime & SQL Integration Remain NOT TESTED** |

---

## 2. Git Integrity and Clean Worktree Verification

Clean detached worktree created on Windows at `C:\Users\MasterDeveloper\AppData\Local\Temp\hr-di-val-003\worktree`.

| Check | Result | Preserved log |
|---|---|---|
| `git rev-parse HEAD` | `2f031841853162b4e13c39d3e7db4cbcbf66ee60` (exact match) | `04-git-verify.log` |
| `git rev-parse HEAD^` | `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` (exact match) | `04-git-verify.log` |
| `git rev-parse HEAD^{tree}` | `522b8aa0680bd7be222786dff449c06f33f2c099` | `04-git-verify.log` |
| `git fsck --full` | **PASS** (exit code `0`, empty stderr/stdout) | `03-git-fsck.log` |
| `git status --porcelain=v1` (before & after builds/tests) | **PASS** (clean / empty) | `04-git-verify.log`, `10-summary.log` |

---

## 3. Windows Release Restore and Build Results

| Step | Target | Exit code | Warnings | Errors | Duration | Status | Preserved log |
|---|---|---:|---:|---:|---:|---|---|
| Restore | `HR.Core\HR.Core.csproj` | `0` | `0` | `0` | — | **PASS** | `05-restore-HR_Core_HR_Core_csproj.log` |
| Restore | `HR\HR.csproj` | `0` | `0` | `0` | — | **PASS** | `05-restore-HR_HR_csproj.log` |
| Restore | `HR.Tests\HR.Tests.csproj` | `0` | `0` | `0` | — | **PASS** | `05-restore-HR_Tests_HR_Tests_csproj.log` |
| Release build (`-c Release --no-restore`) | `HR.Core\HR.Core.csproj` | `0` | `0` | `0` | `1.82s` | **PASS** | `06-build-release-HR_Core_HR_Core_csproj.log` |
| Release build (`-c Release --no-restore`) | `HR\HR.csproj` (`net10.0-windows`) | `0` | `0` | `0` | `7.72s` | **PASS** | `06-build-release-HR_HR_csproj.log` |
| Release build (`-c Release --no-restore`) | `HR.Tests\HR.Tests.csproj` | `0` | `0` | `0` | `0.63s` | **PASS** | `06-build-release-HR_Tests_HR_Tests_csproj.log` |
| Warnings-as-errors (`-c Release --no-restore --no-incremental -p:TreatWarningsAsErrors=true`) | `HR.slnx` | `0` | `0` | `0` | `4.21s` | **PASS** | `07-build-slnx-warnaserror.log` |

---

## 4. Offline Test Suite & 19 Focused DI Lifetime Test Results

Both `HR_TEST_SQL` and `HR_TEST_SQL_RECOVERY` were explicitly cleared (`""`) prior to test execution.

| Run | Command | Total | Passed | Failed | Skipped (`NOT TESTED`) | Duration | Exit code | Preserved logs |
|---|---|---:|---:|---:|---:|---:|---:|---|
| Complete offline test suite | `dotnet test HR.Tests\HR.Tests.csproj -c Release --no-build --verbosity normal` | **181** | **165** | **0** | **16** | `13.65s` | `0` | `08-dotnet-test-all.log`, `08-all-tests.trx` |
| 19 focused DI lifetime tests | `dotnet test HR.Tests\HR.Tests.csproj -c Release --no-build --filter "FullyQualifiedName~DiFinalizationFactoryLifetimeTests" --verbosity normal` | **19** | **19** | **0** | **0** | `4.31s` | `0` | `09-dotnet-test-di.log`, `09-di-tests.trx` |

### 4.1 Per-Test Results for the 19 Focused DI Lifetime Tests

| # | Test (`HR.Tests.DiFinalizationFactoryLifetimeTests.*`) | Outcome | Duration |
|---:|---|---|---:|
| 1 | `AssessmentFactoryConstructor_DoesNotCreateAContext_AndDisposeDoesNotDisposeTheFactory` | **PASS** | `5 ms` |
| 2 | `AssessmentReads_CreateOneContext_AndDisposeItWhenTheQueryThrows` | **PASS** | `978 ms` |
| 3 | `AssessmentList_ReusesTheOperationContext_WhenItSeedsThenQueries` | **PASS** | `223 ms` |
| 4 | `AssessmentSaveAttempt_DisposesTheContext_WhenTheEmployeeCheckThrows` | **PASS** | `215 ms` |
| 5 | `AssessmentEmptyEmployee_DoesNotCreateAContext` | **PASS** | `< 1 ms` |
| 6 | `AssessmentParameterlessConstructor_OwnsItsContext_AndUseAfterDisposeThrows` | **PASS** | `2 ms` |
| 7 | `AssessmentBorrowedContext_StaysAlive_AfterServiceDispose` | **PASS** | `< 1 ms` |
| 8 | `DepartmentFactoryConstructor_DoesNotCreateAContext_AndDisposeDoesNotDisposeTheFactory` | **PASS** | `< 1 ms` |
| 9 | `DepartmentReads_CreateOneContext_AndDisposeItWhenTheQueryThrows` | **PASS** | `1 s` |
| 10 | `DepartmentCreate_ReusesTheOperationContext_WhenTitleCheckRunsInsideTheSameOperation` | **PASS** | `227 ms` |
| 11 | `DepartmentUnauthorizedCreate_DoesNotCreateAContext` | **PASS** | `< 1 ms` |
| 12 | `DepartmentParameterlessConstructor_OwnsItsContext_AndUseAfterDisposeThrows` | **PASS** | `< 1 ms` |
| 13 | `DepartmentBorrowedContext_StaysAlive_AfterServiceDispose` | **PASS** | `< 1 ms` |
| 14 | `InterviewFactoryConstructor_DoesNotCreateAContext_AndDisposeDoesNotDisposeTheFactory` | **PASS** | `< 1 ms` |
| 15 | `InterviewList_CreatesOneContext_AndDisposesItWhenTheQueryThrows` | **PASS** | `600 ms` |
| 16 | `InterviewReplace_DisposesTheContext_WhenTheQueryThrows` | **PASS** | `173 ms` |
| 17 | `InterviewUnauthorizedReplace_DoesNotCreateAContext` | **PASS** | `2 ms` |
| 18 | `InterviewParameterlessConstructor_OwnsItsContext_AndUseAfterDisposeThrows` | **PASS** | `< 1 ms` |
| 19 | `InterviewBorrowedContext_StaysAlive_AfterServiceDispose` | **PASS** | `< 1 ms` |

### 4.2 Skipped Tests Audit (16 `NOT TESTED` SQL Integration Tests)

All 16 skipped tests are `Xunit.SkippableFact` SQL Server integration tests skipped because `HR_TEST_SQL` is unset:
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

### 4.3 Comparison with Morgan's Report (`0df7541c77b94f3f531dbf67a0e5d6bde27ee1aa`)

| Metric | Morgan's Report (Linux `-p:EnableWindowsTargeting=true`) | Martin's Windows Validation (`DESKTOP-C119185`, `net10.0-windows`) | Match? |
|---|---|---|---|
| Release build | `0 Warning(s)`, `0 Error(s)` | `0 Warning(s)`, `0 Error(s)` (including `-p:TreatWarningsAsErrors=true`) | **Exact match** |
| Offline test suite | `181` total, `165` passed, `0` failed, `16` skipped | `181` total, `165` passed, `0` failed, `16` skipped | **Exact match** |
| Focused DI lifetime tests | `19` total, `19` passed, `0` failed, `0` skipped | `19` total, `19` passed, `0` failed, `0` skipped | **Exact match** |
| Interactive WPF UI runtime | Not performed | Not performed | **Exact match** |

**Minor discrepancy noted in Morgan's report**: Morgan's report described `OrgChartPage` as `new DepartmentService(db) with a page-owned context`. Static inspection of `HR/Pages/OrgChartPage.xaml.cs:30–31` shows `await using var db = _dbContextFactory.CreateDbContext(); await new DepartmentService(db).EnsureHeadquartersAsync();`, which is actually an operation-scoped factory-created context rather than a page-owned context.

---

## 5. Static Audit Findings

### 5.1 All 9 Changed WPF Creation Sites

All 9 modified WPF files in `2f031841853162b4e13c39d3e7db4cbcbf66ee60` were inspected:

| File | Verified Change |
|---|---|
| `HR/Controls/AddEmployees/Supplementary.xaml.cs` | Replaced parameterless ctor with `Supplementary(IDbContextFactory<PersonnelDbContext>)` (null-checked before `InitializeComponent()`, L31–33). `DepartmentCombo_SelectionChanged` constructs `new DepartmentService(_dbContextFactory)` (L83) and `new EmployeeService(_dbContextFactory)` (L91) in method-local `using` blocks. |
| `HR/Controls/EmployeeRowControl.xaml.cs` | `ViewBtn_Click` (L109) calls `new EmployeOverview(RequireFactory(), Employee)`. |
| `HR/Pages/AddEmployeePage.xaml.cs` | `GetOrCreate` `"Supplementary"` branch (L161) calls `new Supplementary(_dbContextFactory)`. |
| `HR/Pages/DashboardPage.xaml.cs` | `OpenIssue` (L192) calls `new EmployeOverview(_dbContextFactory, new EmployeeModel { ... })`. |
| `HR/Pages/DepartmentDetailPage.xaml.cs` | `LoadStaffAsync` (L419) calls `await EmployeeListPage.ApplyRosterMetricsAsync(_staff, _dbContextFactory)`. |
| `HR/Pages/EmployeOverview.xaml.cs` | Replaced parameterless and `(EmployeeModel?)` ctors with `EmployeOverview(IDbContextFactory<PersonnelDbContext>)` and `(IDbContextFactory<PersonnelDbContext>, EmployeeModel?)` (null-checked before `InitializeComponent()`, L20–27). `BindEmployeeAsync` constructs `EmployeeService`, `AssessmentService`, and `InterviewService` with `_dbContextFactory` in method-local `using` blocks (L52–53, L119, L130). |
| `HR/Pages/EmployeeAssessmentCenterPage.xaml.cs` | Replaced parameterless ctor with `EmployeeAssessmentCenterPage(IDbContextFactory<PersonnelDbContext>)` (null-checked before `InitializeComponent()`, L41–44). `LoadPeopleAsync`, `ReloadAssessmentsAsync`, row lookup, `shell.Submitted`, and `Assign_Click` all pass `_dbContextFactory` (L63, L68, L206, L360, L380, L572). |
| `HR/Pages/EmployeeListPage.xaml.cs` | `LoadEmployeesAsync` (L126) passes `_dbContextFactory` to `ApplyRosterMetricsAsync(IList<EmployeeModel>, IDbContextFactory<PersonnelDbContext>)` (L141–157), which null-checks the factory and constructs `new AssessmentService(dbContextFactory)` (L157). |
| `HR/Pages/MainWindow.xaml.cs` | `SideMenu_Click` (`AssessmentsBtn`, L184) calls `GetPage(() => new EmployeeAssessmentCenterPage(_dbContextFactory), "assessment")`. |

### 5.2 Remaining Un-migrated / Deferred Creation Sites (Out of Scope for This Commit)

Grep across `HR/` at `2f031841853162b4e13c39d3e7db4cbcbf66ee60` identified these remaining direct parameterless service / context instantiations:
- `HR/Pages/AddDepartmentPage.xaml.cs`: L52, L104, L172 (`new DepartmentService()`, even though `_dbContextFactory` is already held).
- `HR/Pages/DepartmentDetailPage.xaml.cs`: L175, L351 (`new DepartmentService()`, even though `_dbContextFactory` is already held).
- `HR/Pages/DepartmentsPage.xaml.cs`: L42 (`new DepartmentService()`).
- `HR/Pages/AssessmentEditorPage.xaml.cs`: L93 (`new AssessmentService()`).
- `HR/Controls/AddEmployees/InterviewInfo.xaml.cs`: L32 (`new InterviewService()`).
- `HR/Pages/EmployeeListPage.xaml.cs`: L146 (`new ProfileCompletenessReader()` inside `ApplyRosterMetricsAsync`, which still opens `new PersonnelDbContext()` at `HR.Core/Services/Data/ProfileCompleteness.cs:116`).
- `HR/Services/Data/LookupService.cs`: L24 (`public LookupService() : this(new PersonnelDbContext())`).

### 5.3 Constructor Injection & Factory Ownership

- `HR/Composition/AppComposition.cs` (L12–21) registers `IDbContextFactory<PersonnelDbContext>` as a singleton and removes the default scoped `PersonnelDbContext` registration. `HR/App.xaml.cs` resolves the factory once at startup and disposes `_services` on exit.
- `AssessmentService`, `DepartmentService`, and `InterviewService` each expose a factory constructor (`IDbContextFactory<PersonnelDbContext>`) that null-checks the factory, creates **no** `PersonnelDbContext` at construction, sets `_ownsContext`/`_owns` to `false`, and never disposes the injected factory in `Dispose()`.
- Legacy constructors (`PersonnelDbContext? db = null` / parameterless) remain for deferred callers; borrowed contexts (`_ownsContext == false`) are not disposed on service `Dispose()`.

### 5.4 `DbContext` Disposal on Normal, Exception, and Cancellation Paths

- **Mechanism**: All three services use `AsyncLocal<PersonnelDbContext?> _operation` and `OperationScope Enter()`, wrapped in `await using var operation = Enter();` across every public async method (13 in `AssessmentService`, 10 in `DepartmentService`, 2 in `InterviewService`). Nested operations reuse `_operation.Value` (`OperationScope.None`), and the outermost `OperationScope.DisposeAsync()` clears `_operation.Value` and calls `await _db.DisposeAsync()`.
- **Normal & Exception paths**: `await using` guarantees disposal on both normal completion and exceptions. None of the 3 updated WPF consumers retain a `DbContext` field across UI lifetime.
- **Cancellation & Async-Creation Gaps**:
  1. None of the public methods on `AssessmentService`, `DepartmentService`, or `InterviewService` accept a `CancellationToken`, so explicit cancellation paths are not supported or tested.
  2. `Enter()` calls synchronous `_factory.CreateDbContext()` rather than `CreateDbContextAsync(ct)`.
  3. **Test-coverage gap in the 19 focused tests**: `TrackingContext` configures `UseSqlServer(...)` without `UseHierarchyId()`, causing every EF query in the 19 tests to throw `InvalidOperationException` during model building before touching SQL. As a result, the 19 tests verify constructor non-creation, unauthorized/empty early returns, borrowed-context preservation, and exception-path disposal, **not** normal non-throwing query/write completion or cancellation paths.

### 5.5 UI Initialization, Navigation Paths & Runtime Limitations

- **Static checks**: All 3 updated views assign and null-check `_dbContextFactory` before `InitializeComponent()`. Grep across all 83 `.xaml` files confirms none of `Supplementary`, `EmployeOverview`, or `EmployeeAssessmentCenterPage` are instantiated in XAML. Caching `EmployeeAssessmentCenterPage` in `MainWindow` is safe with respect to `DbContext` lifetime because it retains only the singleton factory. Pre-existing `async void` `shell.Submitted` handler in `EmployeeAssessmentCenterPage.xaml.cs:377–399` has no `try/catch` (exceptions do not leak `DbContext`, but propagate to `App.OnDispatcherUnhandledException`).
- **UI Runtime Limitations**: Interactive WPF UI runtime (application launch, login, page navigation, `DepartmentCombo_SelectionChanged`, assessment submission, and visual rendering) was **NOT performed** and remains **NOT TESTED**.

---

## 6. Preserved Windows Logs

All raw logs and `.trx` files are preserved on `DESKTOP-C119185` under `C:\Users\MasterDeveloper\AppData\Local\Temp\hr-di-val-003\logs\`:
- `00-env.log` — Windows OS, PowerShell, .NET SDKs, and runtimes
- `01-git-fetch.log`, `02-git-worktree-add.log`, `03-git-fsck.log`, `04-git-verify.log` — Git integrity and exact SHA/parent/tree checks
- `05-restore-*.log` — Release restore logs (`HR.Core`, `HR`, `HR.Tests`)
- `06-build-release-*.log` — Release build logs (`HR.Core`, `HR`, `HR.Tests`)
- `07-build-slnx-warnaserror.log` — Solution Release build with `-p:TreatWarningsAsErrors=true`
- `08-dotnet-test-all.log`, `08-all-tests.trx` — Full offline test suite (`181` total, `165` passed, `0` failed, `16` skipped)
- `09-dotnet-test-di.log`, `09-di-tests.trx` — 19 focused DI lifetime tests (`19/19` PASS)
- `10-summary.log` — Final exit codes and post-run clean working-tree status
