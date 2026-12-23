# P0-4 Leave Lifecycle Hardening — Implementation Report

Task: `TASK-SAMI-P0-4-LEAVE-LIFECYCLE-HARDENING-003`  
Repository: `https://github.com/shadowbootloader/HR`  
Parent commit: `50c2f3d4ce8a4f1d0e1afee5d54537b9c90d3014`  
Branch: `p0/p0-4-leave-lifecycle-hardening-003`  
Scope: inspect and harden the leave lifecycle across `LeaveService` and `LeaveWindow` / host UI for invalid dates, a second leave while an open leave exists, `EndAsync` idempotency, cancelled versus active leave, refresh after register/end, dialog close on failure, service-boundary authorization revalidation, and double-click / repeated-submit protection.

This branch was created directly from `50c2f3d4ce8a4f1d0e1afee5d54537b9c90d3014`. No pull request was opened and nothing was merged.

## 1. Inspection findings

Inspection covered `LeaveRecord`, `LeaveService`, `LeaveWindow` XAML and code-behind, `EmployeeRowControl.LeaveBtn_Click`, host refresh on `ListRefreshRequested`, `AccessGuard` / `AuthSession`, and the existing leave tests from overlap and UI restoration.

### Persistence and lifecycle model

`LeaveRecord` still has no approval status. Lifecycle fields remain:

| Field | Role |
|---|---|
| `StartDate` / `EndDate` | Inclusive calendar range |
| `IsCancelled` | Boolean cancel flag; default `false` |
| `LeaveType` | One of `استحقاقی`, `استعلاجی`, `بدون حقوق`, `زایمان` |

`EndAsync` remains the only status transition:

- If `StartDate >= today`, `Close` sets `IsCancelled = true` and keeps the original end date.
- If the leave has already started, `Close` shortens `EndDate` to yesterday (or `StartDate` if that would go earlier) and keeps `IsCancelled = false`.

A leave is **open / active for today** when `LeaveService.Covers` is true: `!IsCancelled && StartDate <= today && EndDate >= today`. Cancelled leaves are excluded from `Covers`, `OpenAsync`, overlap blocking, dashboard on-leave counts, and roster status.

### Gaps found on the parent commit

1. **Dates.** Service rejected `EndDate < StartDate` and UI rejected missing `SelectedDate` values, but default/`MinValue`/`MaxValue` dates were accepted as a valid range, and unparseable DatePicker text was not distinguished from a missing date.
2. **Second leave while an open leave exists.** Overlap is checked first. A disjoint second leave is then rejected by the pre-existing open-leave rule when any non-cancelled leave covers **today**. That rule was already present; it was not fully documented or locked by tests for both overlapping and disjoint cases.
3. **`EndAsync`.** A missing leave threw `مرخصی یافت نشد.` A cancelled leave whose start was still `>= today` was cancelled again (harmless). A leave already shortened to yesterday, or a naturally finished past leave, could be rewritten: `Close` would set `EndDate` to yesterday relative to the **new** call day, which can extend a finished leave. Repeated end calls were therefore not safely idempotent.
4. **Cancelled versus active.** Cancelled leaves were already excluded from overlap and `Covers`. Re-registration after cancellation already worked. Tests did not cover the full display/query/edit/replace cycle together with shortened-but-not-cancelled leaves.
5. **Refresh.** Host refresh already ran only when `ShowDialog() == true`. On failure the window stayed open, but it did not reload current leave text after a failed write.
6. **Dialog close on failure.** `DialogResult = true` was already set only after a successful `await`. Validation failures returned without closing. This needed to stay true after adding busy-state handling.
7. **Authorization.** `RegisterAsync`, `UpdateAsync`, and `EndAsync` already called `AccessGuard.RequirePeopleManagement()` at entry. After the window opened, a later sign-out or downgrade was still rejected by that entry check. The write path did not re-check the session immediately before mutation, so a session change during the async storage work could still persist.
8. **Double-click.** Register and End had no in-flight guard. `LeaveBtn_Click` could open a second dialog if clicked again before `ShowDialog` returned.

Overlap predicates, inclusive date semantics, schema, and approval workflow were left unchanged.

## 2. Hardening by area

### 2.1 Invalid start/end date handling

Service boundary (`LeaveService.ValidateTypeAndRange`):

- Unknown type still fails with `نوع مرخصی معتبر نیست.`
- Unusable dates (`default`, `DateTime.MinValue`, `DateTime.MaxValue`) fail with `تاریخ شروع یا پایان معتبر نیست.`
- Reversed ranges (`EndDate < StartDate` after `.Date` normalization) still fail with `تاریخ پایان نمی‌تواند قبل از شروع باشد.`
- These checks still run **before** a DbContext is created.
- Failed validation does not insert or update a row.

UI boundary (`LeaveWindow.Register_Click` via `LeaveService.ValidateUiRange`):

| Input | Message |
|---|---|
| Missing start or end (`SelectedDate` null and empty text) | `تاریخ شروع و پایان لازم است.` |
| Typed text that did not become a usable date | `تاریخ شروع یا پایان معتبر نیست.` |
| Unusable selected date | `تاریخ شروع یا پایان معتبر نیست.` |
| End before start | `تاریخ پایان نمی‌تواند قبل از شروع باشد.` |

On any of these failures the window stays open, `DialogResult` is not set, picker values stay as the user left them, and `ErrorText` shows the message.

Single-day leave and time-of-day normalization are unchanged.

### 2.2 Second leave while an active leave exists

**No overlap redesign. Inclusive semantics unchanged.** Registration still uses this order:

1. Reject an overlapping non-cancelled range with `بازه مرخصی با مرخصی دیگری برای این کارمند هم‌پوشانی دارد.`
2. Reject any remaining new leave when a non-cancelled leave covers **today**, with `این کارمند هم‌اکنون مرخصی باز دارد.`
3. Otherwise insert the new row.

Exact current semantics, now covered by tests:

| Existing leave | Candidate | Result |
|---|---|---|
| Covers today | Overlapping range | `OverlapMessage` (overlap is evaluated first) |
| Covers today | Disjoint future range | `OpenLeaveMessage` |
| Covers today | Disjoint past range | `OpenLeaveMessage` |
| Future or past, does **not** cover today | Disjoint non-overlapping range | Allowed |
| Cancelled, even if dates include today | Replacement range | Allowed |
| Shortened by `EndAsync` but still covering remaining days | Overlapping remaining range | `OverlapMessage` |

“Active leave” for the open-leave rule means a non-cancelled leave that covers **today**, not merely any stored non-cancelled row. `UpdateAsync` still does not apply the open-leave rule, because that would make the currently open leave conflict with itself. Update continues to use overlap only, excluding the edited row.

`LeaveWindow` still lets the user submit Register while an open leave is displayed. The service rejection is shown in `ErrorText`, the dialog stays open, and storage is unchanged.

### 2.3 `EndAsync` idempotency and repeated clicks

`EndAsync` still requires people-management permission at entry.

After authorization:

- Missing leave: no-op. No exception. No insert.
- Already cancelled leave: no-op. Dates and `IsCancelled` stay as stored.
- Leave whose `EndDate` is already before the close day: no-op. A finished past leave is not extended to yesterday.
- Future leave that has not started: still cancelled through `Close`.
- Leave that currently covers the close day: still shortened through `Close`.

Repeated `EndAsync` calls, including a later calendar day, leave the first successful close result unchanged. `LeaveWindow.End_Click` still returns immediately when no open leave id is loaded. Combined with the submit guard, a second click while the first end is in flight is ignored.

`UpdateAsync` still throws `مرخصی یافت نشد.` for a missing id and `مرخصی لغو شده قابل ویرایش نیست.` for a cancelled leave.

### 2.4 Cancelled versus active leave behavior

| State | `Covers` / `OpenAsync` | Overlap blocking | Edit | Re-register same dates |
|---|---|---|---|---|
| Active, covers today | Visible / returned | Yes | Allowed if range stays valid | Rejected |
| Cancelled (`IsCancelled == true`) | Hidden / null | No | Rejected | Allowed |
| Shortened, `IsCancelled == false`, ended yesterday | Hidden for today; still covers remaining past days | Yes for remaining inclusive dates | Allowed | Overlap rejected for remaining dates |

Ending a leave that starts today or later cancels it. Ending a leave that has already started shortens it and does **not** set `IsCancelled`. After cancellation, `OpenAsync(employee, today)` returns null and a replacement leave for today can be registered.

### 2.5 Refresh after register/end

Success path, unchanged in host contract:

- Successful register or end sets `DialogResult = true`, which closes the dialog.
- `LeaveBtn_Click` raises `ListRefreshRequested` only when `ShowDialog() == true`.
- `EmployeeListPage` reloads the roster and recomputes `LeaveService.Covers`.
- `DepartmentDetailPage` reloads staff rows.

Failure path:

- `DialogResult` stays unset, so the host does **not** refresh and does **not** treat the attempt as success.
- `LeaveWindow` writes the exception or validation message to `ErrorText`.
- After a failed register or end, `LoadCurrentAsync` reloads open-leave text from storage so the dialog does not keep a stale current-leave line.
- User-entered type and dates are left intact.

`OpenAsync` after a successful register returns the new leave. After a successful end of a leave that covered today, `OpenAsync` returns null. After a failed second register, `OpenAsync` still returns the original open leave.

### 2.6 Dialog close behavior on failure

`Register_Click` and `End_Click` set `DialogResult = true` only after the service call completes successfully. Catch blocks write `ex.Message` to `ErrorText` and do not set `DialogResult`. Validation failures return before the service call. The dialog therefore stays open on failure, with the error visible and the entered values still present.

Host refresh remains gated on `ShowDialog() == true`.

### 2.7 Authorization revalidation at the service boundary

Every write still starts with `AccessGuard.RequirePeopleManagement()`, which allows `Admin` and `HR` only. Signed-out sessions, `Viewer`, empty roles, and unknown roles fail with:

`برای ایجاد، ویرایش یا حذف، نقش منابع انسانی یا مدیر لازم است.`

That entry check still runs before a factory context is created.

Each mutation now re-checks the **current** session immediately before persisting:

- `RegisterCoreAsync` revalidates after employee, overlap, and open-leave checks, and before `Add` / `SaveChanges`.
- `UpdateCoreAsync` revalidates after load, cancelled-state, and overlap checks, and before field mutation / `SaveChanges`.
- `EndCoreAsync` revalidates after confirming the leave still needs to be closed, and before changing `EndDate` / `IsCancelled`.

If the session signs out or downgrades to Viewer after the window opens, or after the first check and during storage work, the service rejects the write and stored leave rows stay unchanged. `LeaveWindow` still calls `AccessGuard.RequirePeopleManagement()` in the click handlers, and `ApplyWriteAccess` still hides write controls when the current session cannot manage people. `OpenAsync` remains a read.

### 2.8 Double-click and repeated-submit protection

`LeaveSubmitGuard` allows one in-flight register or end at a time.

`LeaveWindow`:

- `Register_Click` and `End_Click` return immediately if `TryEnter()` fails.
- While busy, Register, End, type, start, and end controls are disabled.
- On failure or validation return, `finally` exits the guard and re-enables controls according to the current session and open-leave state.
- On success the dialog closes, so controls are not re-enabled on a closing window.

`EmployeeRowControl.LeaveBtn_Click` ignores a second click while a leave dialog is already open, and clears that flag in `finally`.

Sequential duplicate register calls at the service boundary still fail overlap / open-leave checks and do not insert a second row.

## 3. Tests added

File: `HR.Tests/LeaveLifecycleHardeningTests.cs`

`HR.Tests` targets `net10.0` and does not reference the WPF project. Service, date, guard, authorization, cancelled/active, idempotent end, and refresh behavior run offline against EF Core InMemory through the existing `OfflinePersonnelDbContext` / `OfflineLeaveFactory` helpers. Dialog-close, busy-state, and host-refresh wiring are verified by reading production source. Tests do not open SQL Server, LocalDB, or the `Personnel` database. `HR_TEST_SQL` was unset.

Covered cases:

- Unusable / missing / unparseable / reversed dates at UI helper and service boundary, with no storage mutation
- Unusable dates rejected before a context is created
- Second leave while a today-covering leave exists: overlapping rejected with overlap message; disjoint future and past rejected with open-leave message
- Disjoint second leaves allowed when no stored leave covers today
- `EndAsync` no-op for missing, cancelled, already shortened, repeated, later-day, and naturally finished past leaves
- Cancelled leave hidden from `OpenAsync` / `Covers`, rejected by `UpdateAsync`, and replaceable by a new registration
- Shortened leave remains non-cancelled and still covers remaining days
- `OpenAsync` refresh after successful register and end; unchanged open state after a failed second register
- Session sign-out or Viewer downgrade after the first authorization check rejects register, update, and end without mutation
- Viewer downgrade after an HR write session cannot register, end, or update
- Sequential repeated register does not create a second open leave
- `LeaveSubmitGuard` rejects re-entrant and concurrent repeated submissions until `Exit`
- `LeaveWindow` source: UI date validation, submit guard, `finally` re-enable, no `DialogResult = true` in catch, reload after failure
- Host `LeaveBtn_Click` re-entry guard and refresh only on `ShowDialog() == true`

Existing overlap, UI restoration, and factory-lifetime leave tests were kept and still pass.

## 4. Validation commands and results

Host: Linux. .NET SDK 10.0.405. `HR_TEST_SQL` unset.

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

Result: **Total 215, Passed 199, Failed 0, Skipped 16.**  
Skipped tests are the existing SQL-backed `[SkippableFact]` cases, including `LeaveFlowTests.RegisterAndEndLeave_ChangesRosterStatus_AndViewerCannotRegister`, because `HR_TEST_SQL` was unset.

### Focused leave lifecycle / hardening tests

```bash
dotnet test HR.Tests/HR.Tests.csproj -c Release --no-build --filter "FullyQualifiedName~LeaveLifecycle|FullyQualifiedName~LeaveDateHardening|FullyQualifiedName~LeaveSubmitGuard"
```

Result: **Total 20, Passed 20, Failed 0, Skipped 0.**

### Broader focused leave suite

```bash
dotnet test HR.Tests/HR.Tests.csproj -c Release --no-build --filter "FullyQualifiedName~LeaveUi|FullyQualifiedName~LeaveServiceFactoryLifetime|FullyQualifiedName~LeaveOverlap|FullyQualifiedName~LeaveInterval|FullyQualifiedName~LeaveTests|FullyQualifiedName~LeaveLifecycle|FullyQualifiedName~LeaveDateHardening|FullyQualifiedName~LeaveSubmitGuard"
```

Result: **Total 60, Passed 60, Failed 0, Skipped 0.**

### Other focused leave filters

```bash
dotnet test HR.Tests/HR.Tests.csproj -c Release --no-build --filter "FullyQualifiedName~LeaveUi"
```

Result: **Total 17, Passed 17, Failed 0, Skipped 0.**

```bash
dotnet test HR.Tests/HR.Tests.csproj -c Release --no-build --filter "FullyQualifiedName~LeaveUiWiring"
```

Result: **Total 6, Passed 6, Failed 0, Skipped 0.**

```bash
dotnet test HR.Tests/HR.Tests.csproj -c Release --no-build --filter "FullyQualifiedName~LeaveOverlap|FullyQualifiedName~LeaveInterval"
```

Result: **Total 16, Passed 16, Failed 0, Skipped 0.**

## 5. Schema / migrations / service rules

**No schema changes. No migrations.**  
**Overlap logic was not redesigned.**  
**Inclusive date semantics were not changed.**  
**No approval/rejection states were introduced.**

## 6. What remains NOT TESTED

- **SQL Server / LocalDB / Production `Personnel` database: NOT TESTED.** No SQL connection was opened. `HR_TEST_SQL` remained unset. SQL-backed leave flow tests stayed skipped.
- **WPF interactive runtime: NOT TESTED.** `LeaveWindow`, `LeaveBtn`, busy-state disabling, dialog close, and host refresh were inspected, compiled, and covered by offline source/service tests. The window was not opened, clicked, or exercised in a desktop session.

## 7. Files changed

- `HR.Core/Services/Data/LeaveService.cs` — usable-date checks, UI date helper, already-closed detection, idempotent `EndAsync`, authorization revalidation immediately before each mutation
- `HR.Core/Services/Data/LeaveSubmitGuard.cs` — in-flight submit guard
- `HR/Pages/LeaveWindow.xaml.cs` — UI date validation, busy/disable guard, keep dialog open on failure, reload current leave after failure, re-enable in `finally`
- `HR/Controls/EmployeeRowControl.xaml.cs` — ignore re-entrant leave-button clicks; still refresh the host only after `ShowDialog() == true`
- `HR.Tests/LeaveLifecycleHardeningTests.cs` — offline behavioral and source tests for the eight hardening areas
- `docs/p0/p0-4-leave-lifecycle-hardening-003/IMPLEMENTATION-REPORT.md` — this report

Not changed: overlap predicates, inclusive date helpers, Recovery, DI wiring, P0-6, database scripts, `PersonnelDbContext`, and `LeaveWindow` layout/XAML.

## 8. Constraints confirmation

- Started from exact parent `50c2f3d4ce8a4f1d0e1afee5d54537b9c90d3014`
- Worked on `p0/p0-4-leave-lifecycle-hardening-003`
- No pull request and no merge
- No migrations or schema changes
- No SQL Server, LocalDB, or `Personnel` database use
- `HR_TEST_SQL` unset
- No Recovery / DI / P0-6 changes
- No broad UI redesign
- No invented approval/rejection workflow
- Overlap logic not redesigned
- Inclusive date semantics unchanged
