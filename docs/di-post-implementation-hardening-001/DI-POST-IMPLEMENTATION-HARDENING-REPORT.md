# DI post-implementation hardening report

Task: `TASK-DI-POST-IMPLEMENTATION-HARDENING-001`  
Agent: Morgan  
Repository: `shadowbootloader/HR`  
Branch: `di/post-implementation-hardening-001`

## Baseline

| Item | Value |
| --- | --- |
| Required DI implementation SHA | `2f031841853162b4e13c39d3e7db4cbcbf66ee60` |
| Verified parent of that SHA | `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` |
| Implementation commit | `efce1222099447df2d2efaa723c230e63fc041a8` |
| Implementation parent | `2f031841853162b4e13c39d3e7db4cbcbf66ee60` |
| Original implementation branch | `di/finalization-implementation-001` was not modified |

The required parent SHA was verified with `git log -1 --format='%H %P' 2f031841853162b4e13c39d3e7db4cbcbf66ee60`. The first commit on this hardening branch has that exact parent.

Windows/WPF runtime validation was not performed. This work ran on Linux. No SQL Server connection was opened. `HR_TEST_SQL` and `HR_TEST_SQL_RECOVERY` were unset.

## Phase A — DI architecture audit

Call paths were traced from `App.OnStartup` through `AppComposition.Build`, `LoginWindow`, `MainWindow`, and the page/control consumers.

### Composition and lifetimes

- `AppComposition.Build` registers `IDbContextFactory<PersonnelDbContext>` as a singleton and removes the scoped `PersonnelDbContext` registration that `AddDbContextFactory` also adds.
- `App.OnStartup` is the only production `GetRequiredService` call. It resolves the factory once and passes that instance to `LookupCache.UseFactory`, `LoginWindow`, and `MainWindow`.
- `App.Services` stores the provider. No UI page resolves services from it.
- Factory-created contexts start closed. Independent `CreateDbContext` calls return distinct instances.

### Service Locator

Production locator use is limited to startup factory resolution in `HR/App.xaml.cs`. `LookupCache` still holds a static factory/store. That is existing cache infrastructure, not a page-level locator. Changing it would be an architectural decision and was left unchanged.

### Direct DbContext construction

UI code does not call `new PersonnelDbContext()`. Remaining production constructions are:

- Legacy parameterless/optional constructors on Core services and `LookupService`.
- `AddEmployeePage` creating a factory context for `LookupResolver`.
- `OrgChartPage`, `DepartmentDetailPage.LoadChartAsync`, and `BasicInfo.LoadExemptionMapAsync` creating a factory context for a single read.

### Long-lived contexts

- Factory constructors of `EmployeeService`, `AssessmentService`, `DepartmentService`, and `InterviewService` do not create a context at construction.
- Each public operation enters an `AsyncLocal` `OperationScope`, creates one context, and disposes it in `DisposeAsync`.
- Nested public calls reuse the outer operation context. Sequential independent calls create a new context.
- `DashboardService` factory constructor creates one owned context for the service instance. `DashboardPage` creates and disposes a new service per load.
- `AuthService` factory constructor creates a context per `RunAsync` call.
- `GeoService` and `LeaveService` factory constructors create a context per operation.
- Parameterless constructors still own one context until service dispose. UI production paths no longer use those constructors after this hardening, except unused `LookupService`.

### AsyncLocal / nested reuse

`Enter()` reuses `_operation.Value` when a public method calls another public method on the same async flow:

- `EmployeeService.SearchAsync` → `GetAllAsync`
- `AssessmentService.ListAsync` / `GetByCodeAsync` / `AssignAsync` / `RecordSelfAssessmentAsync` → seed/save helpers
- `DepartmentService.CreateAsync` / `UpdateAsync` → `ExistsTitleAsync`

A probe of overlapped sibling calls on one `EmployeeService` instance created two contexts. Nested reuse remains covered by existing tests. No AsyncLocal leak was reproduced on this runtime.

### Transaction ownership

- `EmployeeService.CreateAsync` / `UpdateAsync` open a transaction on the operation context, then call `AssessmentService(Db)` with the borrowed context so self-assessment writes join that transaction.
- `AssessmentService.SaveAttemptAsync` starts a transaction only when `CurrentTransaction` is null.
- `DocumentLinkService` receives the caller context and does not open its own.

### Constructor ambiguity

Factory constructors take `IDbContextFactory<PersonnelDbContext>`. Borrowed constructors take `PersonnelDbContext`. Optional/`null` legacy constructors remain for tests. No production call site was found that could bind the wrong constructor.

### Hidden UI creation

Before this hardening, several pages already held the factory and still constructed services with parameterless constructors. Those sites are listed in Phase D.

### Dependency direction

UI depends on Core services and the factory. Core services do not depend on WPF pages. `DocumentLinkService` is constructed inside employee/department writes and uses the caller context. That helper was not redesigned.

## Phase B — Employee and UI consumer audit

| Consumer | Factory injection | Context lifetime | Disposal | Notes |
| --- | --- | --- | --- | --- |
| `EmployeOverview` | Yes | Per service operation | `using` on success and failure | Sequential `GetByIdAsync` calls use independent contexts. Interview and pending assessment use separate services. |
| `EmployeeAssessmentCenterPage` | Yes | Per service operation | `using` | Load, reload, lookup, save, and assign each create a service. Editor navigation now passes the factory. |
| `Supplementary` | Yes | Per service operation | `using` | Department lookup and manager options are independent operations. |
| `EmployeeRowControl` | `DbContextFactory` DP | Per delete/restore/hard-delete | `using` | View/edit/leave require the factory. List rows bind it from `EmployeeListPage`. Detail staff rows set it in code. Assessment picker rows are selection-only. |
| `DashboardPage` | Yes | One owned context per `DashboardService` | `using` | Stale loads are ignored with a generation counter. Issue navigation passes the factory into overview/detail. |
| `AddEmployeePage` | Yes | Employee operations use the factory. Lookup uses a factory context owned by `LookupResolver`. | Success and load-failure paths dispose | Interview section now receives the factory. |
| `MainWindow` | Yes | Pages receive the same factory instance | Pages own per-operation services | Cached pages recreate services on each load. |

Cancellation tokens are not used on these UI paths. Failures surface through existing message/notification handlers. Independent operations do not share a context after the factory conversion.

Existing UI behavior was preserved: same methods, same user-visible success/failure handling, no visual redesign.

## Phase C — Service lifetime classification

| Service | Constructors | Factory lifetime | Legacy lifetime | UI production path |
| --- | --- | --- | --- | --- |
| `EmployeeService` | borrowed `(db)`, owned `()`, factory | Per-operation `AsyncLocal` scope | Owns context until `Dispose` | Factory |
| `AssessmentService` | optional `(db = null)`, factory | Per-operation `AsyncLocal` scope | Owns context when `db` is null | Factory |
| `DepartmentService` | borrowed `(db)`, owned `()`, factory | Per-operation `AsyncLocal` scope | Owns context until `Dispose` | Factory, including department pages after this hardening |
| `InterviewService` | optional `(db = null, storage)`, factory | Per-operation `AsyncLocal` scope | Owns context when `db` is null | Factory, including `InterviewInfo` after this hardening |
| `AuthService` | optional `(db = null)`, factory | Per-operation context in `RunAsync` | Owns context when `db` is null | Factory |
| `LookupService` | `(db)`, `()` | None | Parameterless owns `PersonnelDbContext` and never disposes it | No production caller found |
| `DocumentLinkService` | optional storage | No context of its own | Uses caller `PersonnelDbContext` | Called from employee/department writes |
| `DashboardService` | optional `(db = null)`, factory | One owned context per service instance | Owns context when `db` is null | Factory, disposed by `DashboardPage` |
| `GeoService` | borrowed `(db)`, owned `()`, factory | Per-operation context | Owns context until `Dispose` | Factory from geo form controls |
| `LeaveService` | optional `(db = null)`, factory | Per-operation context | Owns context when `db` is null | Factory from `LeaveWindow` |
| `ProfileCompletenessReader` | optional `(db = null)` | Call site now supplies a factory context | Parameterless owns context | Borrowed factory context from `EmployeeListPage.ApplyRosterMetricsAsync` |

Legacy constructors were not removed. Callers in tests still use borrowed/owned constructors. Compatibility impact of removal was not justified.

## Phase D — Defects fixed

### 1. Department pages ignored the injected factory

**Defect:** `DepartmentsPage`, `AddDepartmentPage`, and `DepartmentDetailPage` already received `IDbContextFactory<PersonnelDbContext>` but constructed `DepartmentService` with the parameterless constructor. That constructor calls `new PersonnelDbContext()`, owns one context for the service instance, and shares that context across `GetAllAsync` then `CountMembersAsync` on the departments list.

**Affected methods:**

- `DepartmentsPage.LoadDepartmentsAsync`
- `AddDepartmentPage.InitAsync`
- `AddDepartmentPage.LoadForEditAsync`
- `AddDepartmentPage.SaveDepartmentBtn_Click`
- `DepartmentDetailPage.BindDepartmentAsync`
- `DepartmentDetailPage.DeleteDepartment_Click`

**Correction:** construct `new DepartmentService(_dbContextFactory)` so each public operation creates and disposes its own context.

**Regression tests:**

- `UiCreationSiteAuditTests.UiCode_DoesNotConstructServicesWithParameterlessOrOwnedContexts`
- `UiCreationSiteAuditTests.DepartmentInterviewAssessmentAndCompletenessCallSites_UseTheInjectedFactory`
- `DiFinalizationFactoryLifetimeTests.DepartmentSequentialReads_DoNotShareAContextAcrossIndependentOperations`

### 2. Interview persistence bypassed the factory

**Defect:** `AddEmployeePage` created `InterviewInfo` with a parameterless constructor. `InterviewInfo.PersistAsync` then constructed `new InterviewService()`, which owns a `PersonnelDbContext` for both `ListAsync` and `ReplaceAsync`.

**Affected methods:**

- `AddEmployeePage.GetOrCreate`
- `InterviewInfo.PersistAsync`

**Correction:** require the factory in `InterviewInfo` and construct `InterviewService` from it. Sequential list and replace now use independent contexts.

**Regression tests:**

- `UiCreationSiteAuditTests.DepartmentInterviewAssessmentAndCompletenessCallSites_UseTheInjectedFactory`
- `DiFinalizationFactoryLifetimeTests.InterviewListThenReplace_UseIndependentContexts`

### 3. Assessment editor bypassed the factory

**Defect:** `EmployeeAssessmentCenterPage.BtnNewTest_Click` navigated to `new AssessmentEditorPage()`. `AssessmentEditorPage.Save_Click` constructed `new AssessmentService()`, which owns a `PersonnelDbContext`.

**Affected methods:**

- `EmployeeAssessmentCenterPage.BtnNewTest_Click`
- `AssessmentEditorPage.Save_Click`
- `AssessmentService.CreateAsync`

**Correction:** pass the page factory into `AssessmentEditorPage` and construct `AssessmentService` from it.

**Regression tests:**

- `UiCreationSiteAuditTests.DepartmentInterviewAssessmentAndCompletenessCallSites_UseTheInjectedFactory`
- `DiFinalizationFactoryLifetimeTests.AssessmentCreate_CreatesOneContext_AndDisposesItWhenTheQueryThrows`

### 4. Roster completeness constructed its own DbContext

**Defect:** `EmployeeListPage.ApplyRosterMetricsAsync` already received the factory and used it for `AssessmentService`, but constructed `new ProfileCompletenessReader()`. That reader called `new PersonnelDbContext()`. The method is also used by `EmployeeAssessmentCenterPage` and `DepartmentDetailPage`.

**Affected method:** `EmployeeListPage.ApplyRosterMetricsAsync`

**Correction:** create a factory context, pass it as a borrowed context to `ProfileCompletenessReader`, and dispose the context with `await using`.

**Regression tests:**

- `UiCreationSiteAuditTests.UiCode_DoesNotConstructPersonnelDbContextDirectly`
- `UiCreationSiteAuditTests.ProfileCompletenessBorrowedContext_StaysAlive_AfterReaderDispose`
- `UiCreationSiteAuditTests.ProfileCompletenessOwnedContext_IsDisposedWithTheReader`

## Phase E — Build, tests, and scans

Environment: Linux. `HR_TEST_SQL` unset. `HR_TEST_SQL_RECOVERY` unset. Windows runtime was not executed.

### Release build

```
dotnet build HR.slnx -c Release -p:EnableWindowsTargeting=true
```

Result: succeeded, 0 warnings, 0 errors.

### Warnings-as-errors build

```
dotnet build HR.slnx -c Release -p:EnableWindowsTargeting=true -p:TreatWarningsAsErrors=true
```

Result: succeeded, 0 warnings, 0 errors.

### Complete offline test suite

```
dotnet test HR.slnx -c Release -p:EnableWindowsTargeting=true
```

Result: Failed 0, Passed 174, Skipped 16, Total 190.

The 16 skipped tests are the SQL Server fixture tests. They skipped because `HR_TEST_SQL` was unset. No SQL connection was opened.

### Focused DI lifetime tests

Filter: `FullyQualifiedName~FactoryLifetimeTests|FullyQualifiedName~AppCompositionFactoryTests|FullyQualifiedName~LookupCacheLifetimeTests|FullyQualifiedName~DiFinalizationFactoryLifetimeTests`

Result: Passed 74 / Total 74.

Creation-site audit tests: Passed 6 / Total 6.

### Static Service Locator scan

```
rg -n "GetRequiredService|GetService<|IServiceProvider" --glob '*.cs' --glob '!**/HR.Tests/**'
```

Hits:

- `HR/App.xaml.cs` stores `IServiceProvider` and resolves `IDbContextFactory<PersonnelDbContext>` once at startup.

No other production locator calls.

### Direct DbContext construction scan

```
rg -n "new PersonnelDbContext\(" --glob '*.cs'
```

Production hits remain only in legacy service constructors:

- `EmployeeService()`, `DepartmentService()`, `GeoService()`
- `AssessmentService`, `InterviewService`, `AuthService`, `DashboardService`, `LeaveService`, `ProfileCompletenessReader` when `db` is null
- `LookupService()`

UI production code has no `new PersonnelDbContext()`. Test fixtures still construct contexts with explicit options for skipped SQL tests.

### Creation-site audit

UI service construction now uses the factory or a borrowed factory context. Remaining UI `CreateDbContext` sites are the known short-lived factory reads in `AddEmployeePage`, `EmployeeListPage.ApplyRosterMetricsAsync`, `OrgChartPage`, `DepartmentDetailPage.LoadChartAsync`, and `BasicInfo`.

## Phase F — Findings not fixed

### SQL Server dependent concerns

- Offline factory tests use a closed SQL Server options context. Query methods fail on HierarchyId mapping or connection, which is enough to assert create/dispose counts. They do not prove successful SQL reads or writes.
- The 16 skipped fixture tests still need `HR_TEST_SQL` and a disposable SQL Server. They were not run.
- `PersonnelConnection.Resolve` fallback is `Server=.` with trusted connection. Linux runtime behavior of that fallback was not validated.

### Windows/WPF runtime concerns

- WPF pages were compiled with `EnableWindowsTargeting=true` and were not launched.
- `Loaded` re-entry, dialog modality, `EmployeeRowControl` static events, and visual layout were not exercised in a Windows process.
- Cancellation during navigation was not runtime-tested.

### Deferred legacy constructors

These remain because test callers still use them and removal was not required to fix the creation-site defects:

- `EmployeeService()`, `EmployeeService(db, ownsContext)`
- `DepartmentService()`, `DepartmentService(db, ownsContext)`
- `AssessmentService(db = null)`
- `InterviewService(db = null, storage)`
- `AuthService(db = null)`
- `DashboardService(db = null)`
- `GeoService()`, `GeoService(db, ownsContext)`
- `LeaveService(db = null)`
- `LookupService()`, `LookupService(db)`
- `ProfileCompletenessReader(db = null)`

`LookupService` has no production caller. Its parameterless constructor still creates an undisposed-by-default context if a future caller forgets to dispose. Removing or factory-converting it needs a dedicated change with callers identified.

### Tests that require integration infrastructure

- SQL fixture flows listed in the 16 skipped tests.
- End-to-end WPF save/load of employee interviews and assessment editor persistence.
- LookupCache load against a real database after `UseFactory`.

### Changes that would require architectural approval

- Removing static `LookupCache.UseFactory` / store injection.
- Registering application services in `AppComposition` instead of constructing them in UI code.
- Redesigning `EmployeeService` or `DocumentLinkService`.
- Moving `DocumentLinkService` file promotion inside the employee create/update transaction.
- Adding `CancellationToken` through UI and service APIs.
- Deleting legacy parameterless constructors.

### Other unresolved observations

- `EmployeeService.CreateAsync` / `UpdateAsync` call `AccessGuard` after `Enter()`, so an unauthorized factory call still creates and disposes a context. Department and interview writes check authorization first. This is existing EmployeeService behavior and was not redesigned.
- `EmployeeService.CreateAsync` / `UpdateAsync` call `DocumentLinkService` before `BeginTransactionAsync`. File promotion is therefore outside the SQL transaction. Changing that boundary needs approval and was not done.
- `HardDeleteAsync` has no explicit transaction. Existing behavior, not introduced here.
- Assessment center `async void` selection can overlap reloads. Each reload creates its own service, so contexts are not shared. Stale UI overwrite remains a pre-existing UI race.
- `LookupCache` static state is process-wide. Tests reset it. Production sets the factory once at startup.

## Files changed in the implementation commit

- `HR/Pages/DepartmentsPage.xaml.cs`
- `HR/Pages/AddDepartmentPage.xaml.cs`
- `HR/Pages/DepartmentDetailPage.xaml.cs`
- `HR/Pages/AddEmployeePage.xaml.cs`
- `HR/Pages/AssessmentEditorPage.xaml.cs`
- `HR/Pages/EmployeeAssessmentCenterPage.xaml.cs`
- `HR/Pages/EmployeeListPage.xaml.cs`
- `HR/Controls/AddEmployees/InterviewInfo.xaml.cs`
- `HR.Tests/DiFinalizationFactoryLifetimeTests.cs`
- `HR.Tests/UiCreationSiteAuditTests.cs`

## Restrictions observed

- Recovery was not modified. No Recovery files exist in this repository snapshot, and none were added.
- No SQL connection, migration, or schema change.
- No `FeatureEnabled` change.
- No UI visual redesign.
- No pull request was created.
- No merge was performed.
- Branch `di/finalization-implementation-001` was not touched.
