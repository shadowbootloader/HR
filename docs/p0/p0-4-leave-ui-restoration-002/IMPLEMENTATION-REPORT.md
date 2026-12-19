# P0-4 Leave UI Restoration — Implementation Report

Task: `TASK-SAMI-P0-4-LEAVE-UI-RESTORATION-002`  
Repository: `https://github.com/shadowbootloader/HR`  
Parent commit: `9f95f561d4eb0a42b37030a2216e5740d260dea4`  
Branch: `p0/p0-4-leave-ui-restoration-002`  
Scope: restore the employee-row `LeaveBtn` entry point to `LeaveWindow`, pass the selected employee ID and factory context, keep Viewer / signed-out / non-HR write restrictions, and refresh host leave state after a successful register or end.

This branch was created directly from `9f95f561d4eb0a42b37030a2216e5740d260dea4`. No pull request was opened and nothing was merged.

## 1. Inspection findings

Inspection covered `EmployeeRowControl.xaml`, `EmployeeRowControl.xaml.cs`, host pages that construct or bind the row, `LeaveWindow` XAML and code-behind, `LeaveService`, and `AuthSession` / `AccessGuard`.

### `EmployeeRowControl.xaml`

The original leave button was present, then commented out in commit `875e543` (`- some Change`):

```xml
<!--<Button x:Name="LeaveBtn" Click="LeaveBtn_Click" ... Content="مرخصی" ToolTip="ثبت یا پایان مرخصی" ... Background="#1E3A5F" .../>-->
```

The surrounding roster chrome was otherwise intact: dark row surface, RTL host lists, view / edit / delete / restore / hard-delete actions, and `SelectionOnly` mode that hides the whole actions panel.

### `EmployeeRowControl.xaml.cs`

The click handler was still in the code-behind and already constructed `LeaveWindow` with the selected employee:

```csharp
new LeaveWindow(Employee.Id, Employee.FullName, RequireFactory())
```

`RequireFactory()` returns the row `DbContextFactory`. After `ShowDialog() == true`, the handler already raised `ListRefreshRequested`.

The visibility lines that hide `LeaveBtn` for users without `CanManagePeople`, and for deleted employees, were commented out in the same `875e543` change:

```csharp
//LeaveBtn.Visibility = Visibility.Collapsed;
//LeaveBtn.Visibility = deleted ? Visibility.Collapsed : Visibility.Visible;
```

Because the XAML control itself was commented out, those visibility updates could not compile if left uncommented. Restoring the button required restoring both the markup and the visibility rules.

`LeaveBtn_Click` did not itself re-check `CanManagePeople`. With the button restored, that check is required so a hidden or programmatic click cannot open the write window for Viewer, signed-out, or any other role that lacks people-management / leave-write permission.

### Host wiring

`LeaveWindow` is opened only from `EmployeeRowControl.LeaveBtn_Click`. Hosts do not construct the window themselves. They do supply the selected employee and the context factory, and they refresh after row actions:

| Host | How the row is created | Factory | Refresh after leave |
|---|---|---|---|
| `EmployeeListPage` | `ItemsControl` template binds `EmployeeRowControl` | `DbContextFactory="{Binding DbContextFactory, RelativeSource=...EmployeeListPage}"` | Subscribes to `ListRefreshRequested` on Loaded and reloads `LoadEmployeesAsync()` |
| `DepartmentDetailPage` | `new EmployeeRowControl { DbContextFactory = _dbContextFactory, DataContext = item }` | Page factory assigned in code | Subscribes to `ListRefreshRequested` and reloads staff plus department KPIs |
| `EmployeeAssessmentCenterPage` | `SelectionOnly = true` | Not used for leave | Actions panel, including `LeaveBtn`, stays collapsed |

`EmployeeListPage.MapToModel` sets `EmployeeModel.Id = e.EmployeeId` and `FullName`. Department staff rows use the same mapper. Roster status already uses `LeaveService.Covers`, so a host reload after register/end updates the on-leave badge.

### `LeaveWindow`

The window already:

- Accepts `(Guid employeeId, string fullName, IDbContextFactory<PersonnelDbContext> dbContextFactory)`
- Stores `_employeeId` and the factory
- Shows `fullName`
- Loads the leave that `OpenAsync(_employeeId, DateTime.Today)` finds
- Registers with `RegisterAsync(_employeeId, ...)`
- Ends the open leave with `EndAsync(_openId)`
- Sets `DialogResult = true` after a successful register or end, which closes the dialog

Gaps found on the parent commit:

- The roster entry point was commented out, so the window was unreachable from the UI.
- Register / type / date controls stayed enabled for any caller.
- `EndButton` became visible whenever an open leave existed, with no role check.
- Click handlers relied only on `LeaveService` throwing `UnauthorizedAccessException`.
- Empty `employeeId` was not rejected by the constructor.

The window already uses the existing dark RTL layout (`FlowDirection="RightToLeft"`, `Background="#0B1120"`, B Nazanin). No approval, rejection, pending, or similar controls exist, matching `LeaveRecord`, which stores only dates, type, and `IsCancelled`.

### Service boundary

`LeaveService.RegisterAsync`, `UpdateAsync`, and `EndAsync` already call `AccessGuard.RequirePeopleManagement()`. That guard allows `Admin` and `HR` only. Signed-out sessions, `Viewer`, empty roles, and unknown roles fail with:

`برای ایجاد، ویرایش یا حذف، نقش منابع انسانی یا مدیر لازم است.`

`OpenAsync` remains a read. Overlap logic, inclusive date semantics, and schema were left unchanged.

## 2. Changes made

### Restore `LeaveBtn`

`HR/Controls/EmployeeRowControl.xaml` restores the original button markup, including Persian label, tooltip, height, padding, and `#1E3A5F` / `#1D4ED8` colors. No other row layout, column widths, or neighboring buttons were redesigned.

`UpdateActionButtons` again:

- Collapses `LeaveBtn` when `AuthSession.Current?.CanManagePeople != true`, together with the existing edit/delete/restore/hard-delete Viewer restrictions.
- Shows `LeaveBtn` for Admin/HR only when the employee is not deleted.
- Leaves `SelectionOnly` behavior unchanged, so assessment picking still hides every action.

### Pass employee ID and context

`LeaveBtn_Click` still opens:

```csharp
new LeaveWindow(Employee.Id, Employee.FullName, RequireFactory())
```

Additional guards now return before opening the window when the session cannot manage people, the employee is missing, `Employee.Id` is empty, or the employee is deleted.

`LeaveWindow` rejects `Guid.Empty`, stores the factory, and exposes `EmployeeId` and `DbContextFactory` for the values it received. Load, register, and end continue to use that stored `_employeeId` and factory. Host pages were already passing the factory into the row; that wiring was verified and left in place.

### Authorization at UI and service boundary

UI affordances:

- Roster `LeaveBtn` is hidden for signed-out, Viewer, and any role without `CanManagePeople`.
- `LeaveWindow.ApplyWriteAccess()` hides and disables Register, type, start, and end pickers when the session cannot manage people.
- `LoadCurrentAsync` shows `EndButton` only when an open leave exists **and** the session can manage people.
- `Register_Click` and `End_Click` call `AccessGuard.RequirePeopleManagement()` before writing.

Service boundary:

- Existing `LeaveService` `RequirePeopleManagement()` checks remain the write authority for register, update, and end.
- Viewer can still read an open leave through `OpenAsync`; write calls still throw.

Existing Viewer restrictions on add/edit/delete were not relaxed.

### Refresh after register or end

Successful register or end still sets `DialogResult = true`. `LeaveBtn_Click` still raises `ListRefreshRequested` only in that success case. `EmployeeListPage` reloads the roster, which recomputes `LeaveService.Covers` status. `DepartmentDetailPage` reloads staff rows and header KPIs. Inside the dialog, `Loaded` still calls `LoadCurrentAsync` so the current-leave text is read from storage when the window opens.

No approval/rejection workflow was added.

## 3. Tests added

File: `HR.Tests/LeaveUiRestorationTests.cs`

`HR.Tests` targets `net10.0` and does not reference the WPF project, so navigation wiring is verified by reading the production XAML and code-behind from the repository. Authorization and refresh behavior that can run without WPF uses EF Core InMemory through the existing `OfflinePersonnelDbContext` / `OfflineLeaveFactory` helpers. Tests do not open SQL Server, LocalDB, or the `Personnel` database. `HR_TEST_SQL` was unset.

Covered cases:

- `LeaveBtn` markup is restored and wired to `LeaveBtn_Click`
- Click handler opens `LeaveWindow` with `Employee.Id`, `Employee.FullName`, and `RequireFactory()`
- `LeaveWindow` stores and uses the constructor employee ID and factory
- `EmployeeListPage` and `DepartmentDetailPage` pass the page factory into the row; `MapToModel` copies `EmployeeId`
- Successful dialog result raises `ListRefreshRequested`; both hosts reload leave-bearing roster/staff state
- RTL / dark `LeaveWindow` layout is preserved; no Pending/Approved/Rejected states were introduced
- Row visibility hides `LeaveBtn` for unauthorized sessions and deleted employees
- `LeaveWindow` hides write affordances and guards register/end with `AccessGuard`
- Signed-out, Viewer, and unknown roles cannot register, end, or update leave
- HR and Admin can register and end leave; `OpenAsync` / `Covers` refresh afterward
- Factory path used by `LeaveWindow` writes against the passed employee ID and refreshes open state
- Viewer can still read an open leave and cannot end it

## 4. Validation commands and results

Host: Linux. .NET SDK 10.0.116. `HR_TEST_SQL` unset.

### Release build, warnings as errors

```bash
dotnet build HR.slnx -c Release -p:TreatWarningsAsErrors=true -p:EnableWindowsTargeting=true
```

`EnableWindowsTargeting=true` was required because the WPF project targets `net10.0-windows` and this agent host is Linux.

Result: **Build succeeded. 0 Warning(s), 0 Error(s).**

### Full offline test suite

```bash
dotnet test HR.Tests/HR.Tests.csproj -c Release --no-build
```

Result: **Total 195, Passed 179, Failed 0, Skipped 16.**  
Skipped tests are the existing SQL-backed `[SkippableFact]` cases, including `LeaveFlowTests.RegisterAndEndLeave_ChangesRosterStatus_AndViewerCannotRegister`, because `HR_TEST_SQL` was unset.

### Focused leave UI / navigation tests

```bash
dotnet test HR.Tests/HR.Tests.csproj -c Release --no-build --filter "FullyQualifiedName~LeaveUi"
```

Result: **Total 17, Passed 17, Failed 0, Skipped 0.**

```bash
dotnet test HR.Tests/HR.Tests.csproj -c Release --no-build --filter "FullyQualifiedName~LeaveUiWiring"
```

Result: **Total 6, Passed 6, Failed 0, Skipped 0.**

### Focused leave authorization tests

```bash
dotnet test HR.Tests/HR.Tests.csproj -c Release --no-build --filter "FullyQualifiedName~LeaveUiAuthorization|FullyQualifiedName~LeaveUiAffordance|FullyQualifiedName~LeaveServiceFactoryLifetimeTests.L2"
```

Result: **Total 12, Passed 12, Failed 0, Skipped 0.**

### Broader focused leave suite

```bash
dotnet test HR.Tests/HR.Tests.csproj -c Release --no-build --filter "FullyQualifiedName~LeaveUi|FullyQualifiedName~LeaveServiceFactoryLifetime|FullyQualifiedName~LeaveOverlap|FullyQualifiedName~LeaveInterval|FullyQualifiedName~LeaveTests"
```

Result: **Total 40, Passed 40, Failed 0, Skipped 0.**

## 5. Schema / migrations / service rules

**No schema changes. No migrations.**  
**`LeaveService` overlap logic was not rewritten.**  
**Inclusive date semantics were not changed.**

## 6. What remains NOT TESTED

- **SQL Server / LocalDB / Production `Personnel` database: NOT TESTED.** No SQL connection was opened. `HR_TEST_SQL` remained unset. SQL-backed leave flow tests stayed skipped.
- **WPF interactive runtime: NOT TESTED.** The restored button, `LeaveWindow`, and host refresh path were inspected, compiled, and covered by offline source/service tests. The window was not opened, clicked, or exercised in a desktop session.

## 7. Files changed

- `HR/Controls/EmployeeRowControl.xaml` — restored `LeaveBtn`
- `HR/Controls/EmployeeRowControl.xaml.cs` — restored visibility rules; leave click checks write permission, employee ID, and deleted state; still passes ID, name, and factory; still refreshes the host on success
- `HR/Pages/LeaveWindow.xaml` — named `RegisterButton` so write affordances can be hidden; layout otherwise unchanged
- `HR/Pages/LeaveWindow.xaml.cs` — reject empty employee ID; hide/disable write controls without leave-write permission; guard register/end at the window boundary
- `HR.Tests/LeaveUiRestorationTests.cs` — offline wiring, context, authorization, and refresh tests
- `docs/p0/p0-4-leave-ui-restoration-002/IMPLEMENTATION-REPORT.md` — this report

Not changed: `LeaveService` overlap/date logic, Recovery, DI wiring, P0-6, database scripts, and `PersonnelDbContext`.

## 8. Constraints confirmation

- Started from exact parent `9f95f561d4eb0a42b37030a2216e5740d260dea4`
- Worked on `p0/p0-4-leave-ui-restoration-002`
- No pull request and no merge
- No migrations or schema changes
- No SQL Server, LocalDB, or `Personnel` database use
- `HR_TEST_SQL` unset
- No Recovery / DI / P0-6 changes
- No broad UI redesign
- No invented approval/rejection workflow
- `LeaveService` overlap logic not rewritten
- Inclusive date semantics unchanged
