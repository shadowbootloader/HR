# P0-4 Leave Overlap — Implementation Report

Task: `TASK-SAMI-P0-4-LEAVE-OVERLAP-IMPLEMENTATION-001`  
Repository: `https://github.com/shadowbootloader/HR`  
Parent commit: `e36eeb959af3db81482450ddf21d8c0f1d9a9c55`  
Branch: `p0/p0-4-leave-overlap-001`  
Scope: prevent overlapping leave date ranges for the same employee at the service/data boundary, keep date-range validation exact, surface Persian UI errors, and add offline behavioral tests.

This branch was created directly from `e36eeb959af3db81482450ddf21d8c0f1d9a9c55`. No pull request was opened and nothing was merged.

## 1. Leave lifecycle findings

Inspection covered `LeaveRecord`, `LeaveService`, `PersonnelDbContext` mapping, `LeaveWindow`, roster/dashboard display, and existing leave tests.

### Persistence model

`LeaveRecord` has no status enum. The stored fields that affect lifecycle are:

| Field | Role |
|---|---|
| `StartDate` / `EndDate` | Inclusive calendar range |
| `IsCancelled` | Boolean cancel flag; default `false` |
| `LeaveType` | One of `استحقاقی`, `استعلاجی`, `بدون حقوق`, `زایمان` |

There is **no** `Rejected`, `Pending`, `Approved`, or similar status value in the entity, DbContext mapping, or services.

### Create

The only production create entry point is `LeaveService.RegisterAsync`. Before this change it:

1. Required people-management access.
2. Rejected unknown leave types.
3. Rejected `end.Date < start.Date`.
4. Required a non-deleted employee.
5. Rejected registration when the employee already had a non-cancelled leave covering **today** (`FindOpenAsync` / `Covers`).
6. Inserted a new row with `StartDate`/`EndDate` stored as `.Date`.

That open-leave check did **not** prevent overlapping past leaves, overlapping future leaves, or any overlap that did not cover today. Direct `LeaveRecords.Add` from other services was not found. `EmployeeService` only includes or deletes leave rows with the employee.

### Edit

There was **no** public edit API and **no** WPF edit controls. `LeaveWindow` can register a new leave or end the currently open leave. To enforce overlap on edit at the service boundary, this change adds `LeaveService.UpdateAsync`. The WPF window was not given a new edit form, so layout stays the same.

### Approve / reject / reactivate

There is no approval workflow. Leaves become active on insert (`IsCancelled = false`). There is no reject or reactivate API.

`EndAsync` is the only status transition:

- If `StartDate >= today`, `Close` sets `IsCancelled = true` and leaves the original end date.
- If the leave has already started, `Close` shortens `EndDate` to yesterday (or `StartDate` if that would go earlier) and keeps `IsCancelled = false`.

A cancelled leave is excluded from `Covers`, dashboard on-leave counts, and yearly leave counts. A shortened leave remains active for its remaining inclusive dates.

### Display

- `LeaveWindow.LoadCurrentAsync` shows the leave that `OpenAsync` finds for today, or `مرخصی بازی ثبت نشده است.`
- Employee list status uses `LeaveService.Covers`.
- Dashboard on-leave queries use the same inclusive rule: `!IsCancelled && StartDate <= day && EndDate >= day`.

The roster `LeaveBtn` that opens `LeaveWindow` is currently commented out in `EmployeeRowControl.xaml`. That pre-existing UI wiring was left unchanged so this task would not alter layout.

### Defects found on the WPF submit path

- `Register_Click` already showed service exception text in `ErrorText`, so a service overlap/date error would reach the user.
- `Register_Click` did not check `end < start` locally; it relied on the service throw. Local validation was added with the same Persian message.
- `End_Click` did not clear a previous `ErrorText`. That was fixed.
- Overlap was not enforced in the service, so the UI could not show an overlap error for past/future collisions.

## 2. Date validation and interval boundary rules

All comparisons use calendar dates after `DateTime.Date` normalization. Time-of-day is discarded on validate, overlap, store, and update.

| Rule | Implementation |
|---|---|
| Invalid range | `end.Date < start.Date` is rejected with `تاریخ پایان نمی‌تواند قبل از شروع باشد.` |
| Single-day leave | `start.Date == end.Date` is valid |
| Endpoint semantics | Ranges are **inclusive** on both start and end: `[StartDate, EndDate]` |
| Overlap predicate | Two inclusive ranges overlap when `startA <= endB && startB <= endA` after normalization |
| Shared endpoint | A leave ending on day D and another starting on day D **overlap** |
| Adjacent / back-to-back | A leave ending on day D and another starting on day D+1 **do not overlap** |
| Stored values | `RegisterAsync` and `UpdateAsync` persist `start.Date` and `end.Date` |

These inclusive rules match existing `LeaveService.Covers` and dashboard queries (`StartDate <= day && EndDate >= day`).

`RegisterAsync` and `UpdateAsync` still run type and date checks **before** a DbContext is created, matching the existing factory-lifetime tests.

## 3. Status inclusion / exclusion rules

Because the schema has only `IsCancelled`:

**Included in overlap blocking**

- Any leave for the same `EmployeeId` with `IsCancelled == false`, including past, current, and future ranges.
- A leave shortened by `EndAsync` remains included for its remaining inclusive dates.

**Excluded from overlap blocking**

- `IsCancelled == true`. Cancellation is the only stored inactive state. `EndAsync` sets this flag when the leave has not started yet.
- The leave being edited, identified by `LeaveId`, so an update does not conflict with itself.

**Rejected leaves**

- There is no rejected status in the codebase. Nothing is excluded under a rejected label. If a future status is added, it is not present now and was not invented here.

**Different employees**

- Overlap is evaluated per `EmployeeId`. The same dates on two employees are allowed.

**Pre-existing open-leave rule**

- `RegisterAsync` still rejects a new leave when the employee already has a non-cancelled leave covering today, with the original message `این کارمند هم‌اکنون مرخصی باز دارد.`
- Overlap is checked first. An overlapping current leave therefore fails with the overlap message.
- A non-overlapping future leave while the employee is currently on leave is still blocked by the pre-existing open-leave rule.
- `UpdateAsync` does **not** apply the open-leave rule, because that rule would make the currently open leave conflict with itself. Update uses overlap only, excluding the edited row.

## 4. Service / data boundary enforcement

Overlap is enforced in `LeaveService` against `PersonnelDbContext.LeaveRecords`, not only in WPF.

| Entry point | Overlap enforcement |
|---|---|
| `RegisterAsync` | Yes. Queries non-cancelled leaves for the employee whose inclusive range intersects the candidate range. |
| `UpdateAsync` | Yes. Same query, excluding the leave being edited. Cancelled leaves cannot be edited. |
| `EndAsync` | No new range is created. Cancel removes the leave from future blocking. Shorten keeps the remaining active range blocking. |
| `OpenAsync` | Read-only. |
| WPF `LeaveWindow.Register_Click` | Calls `RegisterAsync`. Service rejection is shown in the window. |

Query used at the data boundary:

```csharp
EmployeeId == employeeId
&& !IsCancelled
&& StartDate <= candidateEnd
&& EndDate >= candidateStart
&& LeaveId != excludeLeaveId   // updates only
```

No unique index or other schema object was added. Concurrent double-insert races are therefore still possible at the database level; both sequential service calls are blocked.

User-facing Persian messages:

| Condition | Message |
|---|---|
| End before start | `تاریخ پایان نمی‌تواند قبل از شروع باشد.` |
| Overlap | `بازه مرخصی با مرخصی دیگری برای این کارمند هم‌پوشانی دارد.` |
| Missing start/end in UI | `تاریخ شروع و پایان لازم است.` |
| Pre-existing open leave on register | `این کارمند هم‌اکنون مرخصی باز دارد.` |

`LeaveWindow` keeps the existing dark RTL layout. Register now checks the invalid range locally, then calls `RegisterAsync`. Any service `InvalidOperationException`, including overlap, is written to `ErrorText`.

## 5. Tests added

File: `HR.Tests/LeaveOverlapTests.cs`

Offline storage uses EF Core InMemory. `PersonnelDbContext` maps SQL Server `HierarchyId`, which InMemory cannot map, so the test-only `OfflinePersonnelDbContext` ignores `HierarchyId` properties. Production `PersonnelDbContext` was not changed. Tests do not open SQL Server, LocalDB, or the `Personnel` database. `HR_TEST_SQL` was unset.

Covered cases:

- Fully overlapping ranges, enclosed and enclosing
- Partial overlap at start and at end
- Adjacent back-to-back ranges
- Duplicate / identical ranges
- Disjoint ranges for the same employee and for different employees
- Cancelled leaves do not block a replacement range, including a leave cancelled for today
- A shortened but still active leave continues to block overlap
- Update of an existing leave does not conflict with itself
- Update still conflicts with another overlapping leave
- End before start is rejected; a single-day leave is accepted
- Time-of-day is normalized to the calendar date
- Factory constructor path enforces the same overlap rule

`HR.Tests` gained a test-only package reference: `Microsoft.EntityFrameworkCore.InMemory` 10.0.15.

## 6. Validation commands and results

Host: Linux. .NET SDK 10.0.405. `HR_TEST_SQL` unset.

### Release build, warnings as errors

```bash
dotnet build HR.slnx -c Release -p:TreatWarningsAsErrors=true -p:EnableWindowsTargeting=true
```

`EnableWindowsTargeting=true` was required because the WPF project targets `net10.0-windows` and this agent host is Linux.

Result: **Build succeeded. 0 Warning(s), 0 Error(s).**

Also rebuilt independently:

```bash
dotnet build HR.Core/HR.Core.csproj -c Release -p:TreatWarningsAsErrors=true
dotnet build HR.Tests/HR.Tests.csproj -c Release -p:TreatWarningsAsErrors=true
```

Both succeeded with 0 warnings and 0 errors.

### Full offline test suite

```bash
dotnet test HR.Tests/HR.Tests.csproj -c Release
```

Result: **Total 178, Passed 162, Failed 0, Skipped 16.**  
Skipped tests are the existing SQL-backed `[SkippableFact]` cases, including `LeaveFlowTests.RegisterAndEndLeave_ChangesRosterStatus_AndViewerCannotRegister`, because `HR_TEST_SQL` was unset.

### Focused leave overlap tests

```bash
dotnet test HR.Tests/HR.Tests.csproj -c Release --filter "FullyQualifiedName~LeaveOverlap|FullyQualifiedName~LeaveInterval"
```

Result: **Total 16, Passed 16, Failed 0, Skipped 0.**

## 7. Schema / migrations

**No schema changes. No migrations.** Overlap is enforced in `LeaveService` queries against the existing `LeaveRecord` table and `IsCancelled` flag.

## 8. What remains NOT TESTED

- **SQL Server / LocalDB / Production `Personnel` database: NOT TESTED.** No SQL connection was opened. `HR_TEST_SQL` remained unset. SQL-backed leave flow tests stayed skipped.
- **WPF interactive runtime: NOT TESTED.** `LeaveWindow` was inspected and compiled, including the Release WPF build with Windows targeting enabled on Linux. The window was not opened, clicked, or exercised in a desktop session.

## 9. Files changed

- `HR.Core/Services/Data/LeaveService.cs` — date helpers, overlap query, `RegisterAsync` enforcement, `UpdateAsync`
- `HR/Pages/LeaveWindow.xaml.cs` — local invalid-range check, overlap/date errors shown in `ErrorText`
- `HR.Tests/LeaveOverlapTests.cs` — offline behavioral tests
- `HR.Tests/HR.Tests.csproj` — InMemory package for offline tests
- `docs/p0/p0-4-leave-overlap-001/IMPLEMENTATION-REPORT.md` — this report

Not changed: Recovery, DI wiring, P0-2, P0-6, database scripts, `PersonnelDbContext` model, and WPF layout/XAML.

## 10. Constraints confirmation

- No pull request and no merge
- No migrations or schema changes
- No SQL Server, LocalDB, or `Personnel` database use
- No Recovery / DI / P0-2 / P0-6 changes
- No broad UI redesign
