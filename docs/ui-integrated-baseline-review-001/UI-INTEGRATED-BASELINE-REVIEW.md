# UI-INTEGRATED-BASELINE-REVIEW-001 — Independent Static Audit

- **Audited commit:** `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` (merge: UI-007 `44f48dd` + UI-005 `49283b3`, base `b1f83b3`)
- **Branch:** `recovery-baseline/ui-integrated-b1f83b3` (remote head `b082118…` is docs-only above the audited commit; e36eeb9 is its ancestor)
- **Method:** read-only static inspection of `git archive e36eeb9`. **No Windows runtime validation was performed.** No dotnet, no SQL Server, no DB connection, no test execution (Linux VM without .NET SDK).
- **Merge check:** `git diff --stat 44f48dd e36eeb9` touches only UI-005 files (App.xaml.cs, LoginWindow.xaml.cs, MainWindow.xaml.cs); `git diff --stat 49283b3 e36eeb9` touches only `DepartmentDetailPage.xaml.cs`. No overlapping files, no semantic conflict found. UI-004/UI-006 are contained in the UI-007 ancestry.

## Overall recommendation: **APPROVE WITH CONDITIONS**

| Class | Count |
|---|---|
| Blocker | 0 |
| Important | 3 |
| Deferred | 7 |

Conditions: Chief Architect to rule on I-1..I-3, and the Windows runtime checklist (UI-validation kit) must still be executed on a real Windows machine; none of the lifecycle/race behaviour below is runtime-proven.

---

## Positive confirmations (static)

- **UI-004** `DepartmentDetailPage` (ctor l.36-44, `OnLoaded`/`OnUnloaded` l.48-60): both static `EmployeeRowControl` events use `-=` then `+=` on Loaded and `-=` on Unloaded; idempotent, no duplicate registration. `EmployeeListPage` (l.85-99) uses the identical pattern. Page instances are not retained by the statics once Unloaded fires.
- **UI-005** `LoginWindow`: null-guarded factory, owns its `AuthService`, disposed on `Closed`; no `App.Services` use. `App.OnStartup`/`ShowLogin`: factory resolved once (`GetRequiredService` at App.xaml.cs:58 is the only provider access in `HR/`), `MainWindow(factory)` null-guarded, logout loop via `main.Closed`. `Services` property remains but has no readers.
- **UI-006** `ReloadStaffAsync`: snapshot/restore and coalescing loop with `finally` reset are consistent; flags are only touched on the UI thread (continuations resume on the dispatcher), so no data race.
- **UI-007** `BindDepartmentAsync`/`BindDepartmentCoreAsync`: single-flight with pending + reset-tab flag; the only awaits in the core are before any control assignment (GetByIdAsync/ListMembersAsync), so a DB failure cannot leave KPIs half-written. `RefreshDepartmentKpisAsync` is wrapped in try/catch.
- UI-005 + UI-007 interplay: no shared state or shared methods; the factory passed by MainWindow reaches the page via constructor and `EmployeeRowControl.DbContextFactory`.

---

## IMPORTANT

### I-1 — `LoadStaffAsync` (tab-switch/first-load path) is not failure-atomic and unhandled
- **File/method:** `HR/Pages/DepartmentDetailPage.xaml.cs` — `LoadStaffAsync` (l.407-422), called from `DeptTabs_SelectionChanged` (l.374-387, `async void`).
- **Reasoning:** `_staff.Clear()` and the refill occur before `await EmployeeListPage.ApplyRosterMetricsAsync(_staff)`. There is no try/catch and no snapshot on this path (UI-006's snapshot/restore exists only in `ReloadStaffAsync`). If `ApplyRosterMetricsAsync` (or `GetAllAsync`) throws: the exception escapes an `async void` handler → `App.OnDispatcherUnhandledException` (generic MessageBox "خطای پیش‌بینی‌نشده", `Handled=true`); `_staff` is left filled with no metrics, `_staffLoaded` stays false, `RenderStaff()` is never called, so the tab shows a stale/empty list with no in-page explanation.
- **Impact:** First-open of the staff tab on a transient DB failure produces a generic crash dialog and a blank tab; the UI-006 failure guarantee does not cover the most common entry point. Retry works only by switching tabs again.
- **Minimal correction:** wrap in try/catch with the same snapshot/restore + `NotificationService.Warning` used in `ReloadStaffAsync` (or route both paths through one core method).
- **Windows runtime verification:** Yes (inject failure, e.g. stop SQL, open tab).

### I-2 — `EmployeeListPage` still drops refresh requests during an in-flight load (UI-007's coalescing not applied)
- **File/method:** `HR/Pages/EmployeeListPage.xaml.cs` — `OnListRefreshRequested` (l.101) → `LoadEmployeesAsync` (`if (_isLoading) return;`), `ApplyRosterMetricsAsync`.
- **Reasoning:** A second `ListRefreshRequested` (e.g. delete employee A, then B before the first reload finishes) returns immediately; the reload already running may have read data before B's commit, so the list shows B in its old state until another refresh. Also `_all.Clear()`+refill happens before `ApplyRosterMetricsAsync`; on exception the catch shows a MessageBox but `ApplyFilter` is not run, leaving `_all` (partial, no metrics) inconsistent with the displayed `_visible`.
- **Impact:** Stale or inconsistent employee list after rapid operations or a failure; behaviour now differs from the department page that UI-006/007 hardened. Code predates UI-004–007 but is the same event path UI-004 wired.
- **Minimal correction:** apply the same pending-flag coalescing loop and snapshot/restore to `LoadEmployeesAsync`.
- **Windows runtime verification:** Yes (two quick deletes; failure injection).

### I-3 — DI bypass in the UI-007 modified path (legacy parameterless services)
- **File/method:** `DepartmentDetailPage.BindDepartmentCoreAsync` l.175 (`new DepartmentService()`), `DeleteDepartment_Click` l.351 (`new DepartmentService()`); `EmployeeListPage.ApplyRosterMetricsAsync` (`new ProfileCompletenessReader()`, `new AssessmentService()`), used by the staff tab.
- **Reasoning:** `DepartmentService()` is `this(new PersonnelDbContext(), ownsContext:true)`; the context obtains its connection from `PersonnelConnection.Resolve()` (HR.Core/Data/PersonnelDbContext.cs:21), whereas the factory is built from the same resolver in `AppComposition` (l.28). Today both resolve identically, but KPIs (legacy contexts) and the staff list (factory) are two independent configuration paths in one page; `DepartmentService` has no factory constructor. UI-005 claims removal of Service Locator/legacy construction on startup paths, but pages modified by UI-007 still use the old pattern.
- **Impact:** Not a current functional defect; any future change to factory options (retry policy, test connection, per-session DB) will silently not apply to department KPIs, metrics and delete, producing KPI/list mismatch.
- **Minimal correction:** add a factory-based `DepartmentService` constructor (parity with `EmployeeService`) and use `_dbContextFactory` at the two sites; leave the remaining legacy pages for a tracked follow-up.
- **Windows runtime verification:** No for the finding itself (static); runtime test needed after the fix.

---

## DEFERRED

- **D-1 `DepartmentDetailPage` ctor `Loaded += async … BindDepartmentAsync()` (l.36-44):** runs on every Loaded, including Frame `GoBack` to a journaled instance; it resets to tab 0 and refreshes KPIs but `_staffLoaded` stays true, so after editing an employee (AddEmployeePage) and returning, the staff list can be stale (refresh events fire only for delete/restore/hard-delete/leave). Pre-existing behaviour. Runtime: yes.
- **D-2 KPI vs list semantics:** `KpiMembers` = active members only (`ListMembersAsync` filters `!IsDeleted`), the staff tab lists `includeDeleted: true`. Counts differ by design when deleted employees exist; label ("تعداد کارکنان") does not say so. Two independent reads, not one snapshot, so a transient mismatch between KPI and list is possible during refresh. Runtime: yes.
- **D-3 Transient render during reload:** `DeptTabs_SelectionChanged` calls `RenderStaff()` while `_staffReloading`; `_staff` may be freshly refilled without roster metrics (await in `ApplyRosterMetricsAsync`), giving a brief flicker with zero metrics. Runtime: yes.
- **D-4 Concurrent first loads:** switching tab 1→2→1 quickly during a first load starts two `LoadStaffAsync` calls (both see `_staffLoaded=false`); redundant work, last writer wins, no corruption found (continuations are UI-thread serial). Runtime: yes.
- **D-5 Early return in `OnStaffListRefreshRequested` (`!_staffLoaded && !_staffReloading`)** also skips the KPI refresh. Currently unreachable in practice because rows exist only on the staff tab after it loaded (`PeoplePreview` does not use `EmployeeRowControl`), but it is a latent trap if row controls are added elsewhere on the page. Runtime: no.
- **D-6 No cancellation / shutdown handling:** all `async void` handlers and awaits have no `CancellationToken`; `OnExit` disposes the provider while operations may be pending (`ObjectDisposedException` on a background continuation, process is exiting). After logout, a late `NotificationService.Warning` from an old page goes to the static host, which may already point to the new `MainWindow`. `Unloaded` firing on window close (needed to release static handlers of cached/journaled pages) is assumed, not proven. Runtime: yes.
- **D-7 Cleanup:** `App.Services` public property is unused; `MainWindow.GetPage` cache keeps pages for the window's lifetime (acceptable, released with the window). Runtime: no.

---

## Files inspected
`HR/App.xaml.cs`, `HR/Pages/LoginWindow.xaml.cs`, `HR/Pages/MainWindow.xaml.cs`, `HR/Pages/DepartmentDetailPage.xaml.cs` (+ `.xaml` grep), `HR/Pages/EmployeeListPage.xaml.cs` (lifecycle, `LoadEmployeesAsync`, `ApplyRosterMetricsAsync`), `HR/Controls/EmployeeRowControl.xaml.cs`, `HR/Composition/AppComposition.cs`, `HR.Core/Services/Data/DepartmentService.cs`, `HR.Core/Services/Data/LookupCache.cs`, `HR.Core/Services/Auth/AppRoles.cs` (AuthSession), `HR.Core/Data/PersonnelDbContext.cs`, `HR.Core/Data/PersonnelConnection.cs`; repo-wide greps for `App.Services`/`GetRequiredService`, `new *Service()`, `ListRefreshRequested`/`NavigationRequested`. Other pages with legacy `new XService()` (AddDepartmentPage, DepartmentsPage, EmployeOverview, Assessment pages, AddEmployees controls) were only enumerated, not audited.

## Relevant existing tests
`AppCompositionFactoryTests`, `AuthServiceFactoryLifetimeTests`, `LeaveServiceFactoryLifetimeTests`, `EmployeeServiceFactoryLifetimeTests`, `GeoServiceFactoryLifetimeTests`, `DashboardServiceFactoryLifetimeTests`, `LookupCacheLifetimeTests` (HR.Core services/composition only; the Auth/Leave ones are bound to `SqlServerFixture` via `[Collection("AuthSession")]` and were not run). `EmployeeDeleteTests`, `DepartmentRulesTests` cover service logic. **No test covers `DepartmentDetailPage`, `LoginWindow`, `MainWindow` or `EmployeeListPage` behaviour** (static event lifecycle, snapshot/restore, single-flight queues are unverified by automation).

## Could not be verified
All WPF runtime behaviour: Loaded/Unloaded timing with Frame journal and window close, dispatcher re-entrancy, single-flight/coalescing under real timing, failure injection, logout/login cycles, shutdown with pending operations, rendering. Build/test results of the integrated commit (no .NET SDK here); the reported offline test results were not re-run. Windows validation kit: `docs/ui-validation-003-hardening` (not executed).

Findings are for Chief Architect review; no fixes were implemented or authorized.
