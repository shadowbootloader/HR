# DI-FINALIZATION-IMPLEMENTATION-001

## Identity

| Item | Value |
| --- | --- |
| Repository | `shadowbootloader/HR` |
| Branch | `di/finalization-implementation-001` |
| Exact parent / baseline | `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` |
| Implementation commit | `2f031841853162b4e13c39d3e7db4cbcbf66ee60` |
| Implementation parent | `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` |
| Report commit | the second commit on this branch, which adds this file |

No pull request was created. No merge was performed. No other branch was modified.

## Files changed

Implementation commit:

- `HR.Core/Services/Assessments/AssessmentService.cs`
- `HR.Core/Services/Data/DepartmentService.cs`
- `HR.Core/Services/Files/InterviewService.cs`
- `HR/Pages/EmployeOverview.xaml.cs`
- `HR/Pages/EmployeeAssessmentCenterPage.xaml.cs`
- `HR/Controls/AddEmployees/Supplementary.xaml.cs`
- `HR/Pages/MainWindow.xaml.cs`
- `HR/Pages/DashboardPage.xaml.cs`
- `HR/Controls/EmployeeRowControl.xaml.cs`
- `HR/Pages/AddEmployeePage.xaml.cs`
- `HR/Pages/EmployeeListPage.xaml.cs`
- `HR/Pages/DepartmentDetailPage.xaml.cs`
- `HR.Tests/DiFinalizationFactoryLifetimeTests.cs`

Report commit:

- `docs/di-finalization-implementation-001/DI-FINALIZATION-IMPLEMENTATION-REPORT.md`

Not modified: `EmployeeService` internals, `DocumentLinkService`, Recovery R1/R2/R2.1, W30/W31, database schema/migrations, SQL scripts, `FeatureEnabled`.

## Defects fixed

The product type for EmployeeOverview is `HR.Pages.EmployeOverview`.

1. `EmployeOverview`, `EmployeeAssessmentCenterPage`, and `Supplementary` constructed data services with parameterless constructors. Those constructors called `new PersonnelDbContext()`, so each UI operation opened a concrete context outside `IDbContextFactory<PersonnelDbContext>`.
2. Those three consumers had no factory constructor, so creation sites could not inject the composition-root factory already held by `MainWindow`, `DashboardPage`, `EmployeeRowControl`, and `AddEmployeePage`.
3. `AssessmentService`, `DepartmentService`, and `InterviewService` had no factory constructor. A factory-backed UI consumer therefore had no scoped way to use them.
4. `EmployeeAssessmentCenterPage.LoadPeopleAsync` called `EmployeeListPage.ApplyRosterMetricsAsync`, which still constructed `new AssessmentService()`. That helper is also used by `EmployeeListPage` and `DepartmentDetailPage`; its signature now requires the factory so the scoped assessment-center path no longer reaches a parameterless `AssessmentService`.

UI appearance, navigation titles, and existing load/save/error messages were left unchanged.

## Context ownership

### EmployeOverview

Before: the page held no `DbContext` field. `BindEmployeeAsync` created `EmployeeService()`, `AssessmentService()`, and `InterviewService()`. Each of those owned a `PersonnelDbContext` created with `new PersonnelDbContext()` until the service `using` ended.

After: the page holds only `IDbContextFactory<PersonnelDbContext>`. Each bind creates factory-backed services. Each public service operation creates one context through `Enter()` / `await using` and disposes it when that operation ends, including exception paths. The page still holds no `DbContext`.

### EmployeeAssessmentCenterPage

Before: the cached page created `new EmployeeService()` and `new AssessmentService()` per operation. Those services owned concrete contexts.

After: the page holds only the factory. `LoadPeopleAsync`, `ReloadAssessmentsAsync`, row lookup, attempt save, and assign each create a factory-backed service. Each public operation gets its own context and disposes it on success or failure. The page still holds no `DbContext`. `MainWindow` still caches the page; caching the factory is safe because no context lives on the page.

### Supplementary

Before: `DepartmentCombo_SelectionChanged` created `new DepartmentService()` and `new EmployeeService()`. Lookups already used `LookupCache.GetAsync()`.

After: the control holds only the factory. Department and manager queries use factory-backed services. Each public operation creates and disposes its own context. The control holds no `DbContext`.

### AssessmentService / DepartmentService / InterviewService

Factory constructor stores the factory and creates no context. Each public operation calls `Enter()`, which creates a context only when none is already active on that async flow. Nested public calls reuse the same operation context (`ListAsync` seeding, `CreateAsync`/`UpdateAsync` title checks, `RecordSelfAssessmentAsync` → `SaveAttemptAsync`). `OperationScope.DisposeAsync` clears the operation slot and disposes the context. Service `Dispose()` does not dispose the factory. Legacy parameterless / borrowed-context constructors keep their previous ownership rules.

## Constructor and creation-site audit

XAML does not instantiate `EmployeOverview`, `EmployeeAssessmentCenterPage`, or `Supplementary`. Those types appear in XAML only as `x:Class` of their own files. `SupplementaryInfo` in `EmployeeMapper` is a model, not the control.

### EmployeOverview

| Site | Before | After |
| --- | --- | --- |
| `EmployeOverview.xaml.cs` constructors | `EmployeOverview()` and `EmployeOverview(EmployeeModel?)` | `EmployeOverview(factory)` and `EmployeOverview(factory, EmployeeModel?)` |
| `EmployeeRowControl.ViewBtn_Click` | `new EmployeOverview(Employee)` | `new EmployeOverview(RequireFactory(), Employee)` |
| `DashboardPage.OpenIssue` | `new EmployeOverview(new EmployeeModel { ... })` | `new EmployeOverview(_dbContextFactory, new EmployeeModel { ... })` |

`EmployeeRowControl` already receives the factory from `EmployeeListPage` XAML binding and from `DepartmentDetailPage.RenderStaff`.

### EmployeeAssessmentCenterPage

| Site | Before | After |
| --- | --- | --- |
| Constructor | parameterless | `EmployeeAssessmentCenterPage(factory)` |
| `MainWindow.SideMenu_Click` assessments branch | `new EmployeeAssessmentCenterPage()` | `new EmployeeAssessmentCenterPage(_dbContextFactory)` |

Picker rows remain `SelectionOnly`; they do not open `EmployeOverview`.

### Supplementary

| Site | Before | After |
| --- | --- | --- |
| Constructor | parameterless | `Supplementary(factory)` |
| `AddEmployeePage.GetOrCreate("Supplementary")` | `new Supplementary()` | `new Supplementary(_dbContextFactory)` |

### Modified service constructors

| Service | Added constructor | Remaining legacy constructors |
| --- | --- | --- |
| `AssessmentService` | `AssessmentService(IDbContextFactory<PersonnelDbContext>)` | `AssessmentService(PersonnelDbContext? db = null)` including the implicit parameterless path |
| `DepartmentService` | `DepartmentService(IDbContextFactory<PersonnelDbContext>)` | `DepartmentService()`, `DepartmentService(PersonnelDbContext, bool)` |
| `InterviewService` | `InterviewService(IDbContextFactory<PersonnelDbContext>, FileStorageService? = null)` | `InterviewService(PersonnelDbContext? = null, FileStorageService? = null)` |

`EmployeeService` already had a factory constructor. Its internals were not changed. Scoped consumers now call `new EmployeeService(_dbContextFactory)`.

`ApplyRosterMetricsAsync` callers after the signature change:

- `EmployeeListPage.LoadEmployeesAsync`
- `EmployeeAssessmentCenterPage.LoadPeopleAsync`
- `DepartmentDetailPage.LoadStaffAsync`

## Static search

Scoped consumers after the change:

- `EmployeOverview.xaml.cs`: no `App.Services`, `GetRequiredService`, `GetService`, `new PersonnelDbContext`, `new EmployeeService()`, `new AssessmentService()`, or `new InterviewService()`.
- `EmployeeAssessmentCenterPage.xaml.cs`: same negative result; services are constructed with `_dbContextFactory`.
- `Supplementary.xaml.cs`: same negative result; services are constructed with `_dbContextFactory`.

Solution-wide `App.Services` / `GetRequiredService` / `GetService` in UI: only `App.xaml.cs` resolves the factory at startup (`ResolveDbContextFactory`). That composition-root lookup was not changed.

Remaining `new PersonnelDbContext()` in production UI/Core, outside the scoped consumers:

- parameterless / optional constructors of `AssessmentService`, `DepartmentService`, `InterviewService`, `EmployeeService`, `GeoService`, `LeaveService`, `AuthService`, `DashboardService`, `LookupService`, `ProfileCompletenessReader`

Those remaining constructors are deferred except where a scoped consumer now uses the factory overload.

## Disposal and exception-path audit

Factory-mode public operations use `await using var operation = Enter()`. `DisposeAsync` runs on success, on thrown exceptions, and on `OperationCanceledException`, because it is an `await using` cleanup.

Evidence from `HR.Tests/DiFinalizationFactoryLifetimeTests` (19 passed):

- factory constructors create zero contexts and `Dispose` does not dispose the factory
- reads that throw dispose the created context (`DisposeAsyncCalls == 1`)
- `AssessmentService.ListAsync` creates one context even though it calls seed methods
- `DepartmentService.CreateAsync` creates one context even though it calls `ExistsTitleAsync`
- unauthorized / empty-id checks that run before `Enter()` create zero contexts
- borrowed contexts stay alive after service `Dispose`
- parameterless constructors still own their context; use after `Dispose` throws `ObjectDisposedException`

UI operations wrap factory-backed services in `using`. If a public operation throws, the service operation scope has already disposed the context; the UI `using` then disposes the service. `EmployeOverview.BindEmployeeAsync`, assessment-center load/reload/assign, and supplementary department change all catch exceptions after those `using` scopes.

Cancellation: current public service methods do not take a `CancellationToken`. If an awaited EF call throws `OperationCanceledException`, `await using` still disposes the operation context. No separate cancellation token was added.

## Validation

Environment: Linux. `HR_TEST_SQL` and `HR_TEST_SQL_RECOVERY` were unset. No SQL was executed. No production database was accessed.

### Release build

```
dotnet build HR.slnx -c Release -p:EnableWindowsTargeting=true
```

Result: Build succeeded. `0 Warning(s)`, `0 Error(s)`.

### Offline tests

```
dotnet test HR.slnx -c Release -p:EnableWindowsTargeting=true
```

Result: Failed: 0, Passed: 165, Skipped: 16, Total: 181.

The 16 skipped tests are SQL-backed (`SkippableFact` / `SqlServerFixture`) and were skipped because `HR_TEST_SQL` was unset:

- `PhotoSelfAssessmentUpdateTests.Update_WithExistingSelfAssessment_AndANewPhoto_Saves`
- `LookupSeedTests.ClosedLookups_AreSeededWithStableIds`
- `LeaveFlowTests.RegisterAndEndLeave_ChangesRosterStatus_AndViewerCannotRegister`
- `InterviewTests.SaveInterview_StoresTranscriptAndAudio_AndReadsThemBack`
- `EmployeeFormFieldFlowTests.CreateAndEdit_RoundTripPostalCodeAndPosition`
- `EmployeeFileFlowTests.Create_StoresResumeAndIdCard_ReplaceAndRemove_DoNotDuplicate`
- `EmployeeDepartmentFlowTests.ListAddSaveEditDeleteRestoreHardDelete_AndDepartmentDelete`
- `EmployeeDeleteTests.SoftDelete_HidesFromRoster_AndHardDelete_ClearsRelatedRows`
- `DirectManagerTests.DepartmentIsOptional_AndDirectManagerComesFromThatDepartment`
- `DepartmentRulesTests.Edit_SavesRolesAndSecurity_AndDelete_BlocksChildrenAndEmployees`
- `DashboardFlowTests.MaterializedSnapshot_StaysReadable_AfterTheOwningContextIsDisposed`
- `DashboardFlowTests.DatabaseSnapshot_CountsARealHire_AndIsEmptyWithoutPeople`
- `AuthFlowTests.InitialAdmin_Login_Lockout_AndViewerCannotMutate`
- `AssignmentTests.AssignedTest_StaysPending_UntilItIsSubmitted`
- `AssignmentTests.SecondPendingAssignment_OfTheSameTest_IsRejected`
- `AssignmentTests.DeletedEmployee_DropsOutOfAssessmentLists`

Focused filter `FullyQualifiedName~DiFinalizationFactoryLifetimeTests`: Failed: 0, Passed: 19, Skipped: 0, Total: 19.

Windows runtime / UI validation was not performed.

## Remaining deferred issues

Parameterless or optional concrete-context constructors still exist and were left in place for non-scoped callers and existing tests:

- `AssessmentService(PersonnelDbContext? db = null)`
- `DepartmentService()`
- `InterviewService(PersonnelDbContext? db = null, FileStorageService? storage = null)`
- `EmployeeService()` (internals excluded from this task)
- `ProfileCompletenessReader()`, still used by `ApplyRosterMetricsAsync`

Non-scoped consumers still using parameterless service constructors:

- `AssessmentEditorPage`: `new AssessmentService()`
- `InterviewInfo.PersistAsync`: `new InterviewService()`
- `DepartmentsPage`, `AddDepartmentPage`, `DepartmentDetailPage`: `new DepartmentService()`
- `OrgChartPage`: `new DepartmentService(db)` with a page-owned context

`EmployeeAssessmentCenterPage` still constructs picker `EmployeeRowControl` instances without setting `DbContextFactory`. Those rows are `SelectionOnly`, so they do not open `EmployeOverview` or run row delete/edit actions.

No Recovery, schema, SQL, or FeatureEnabled work was done.
