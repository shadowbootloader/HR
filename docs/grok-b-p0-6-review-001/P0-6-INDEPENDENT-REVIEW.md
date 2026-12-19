# P0-6 independent review — last-active-Admin invariant

| Field | Value |
| --- | --- |
| Task | `TASK-GROK-B-P0-6-INDEPENDENT-REVIEW-001` |
| Repository | `https://github.com/shadowbootloader/HR` |
| Review branch | `docs/grok-b-p0-6-review-001` |
| Review branch parent (official recovery baseline) | `51fa53915960ad35662b3e3fcabe7ed0da919d87` |
| Implementation commit under review | `eb42c4641a7a4ca4f36fddbb59dffb6153057599` |
| Implementation parent (verified) | `51fa53915960ad35662b3e3fcabe7ed0da919d87` |
| Implementation branch | `p0/p0-6-last-admin-invariant-001` |
| Review mode | Read-only static review. No source or test edits. No SQL Server, LocalDB, migration, or production database access. |
| SQL Server runtime | Not executed in this review. |

This review inspects `eb42c4641a7a4ca4f36fddbb59dffb6153057599` against baseline `51fa53915960ad35662b3e3fcabe7ed0da919d87`. Line numbers below refer to the implementation commit unless a baseline citation is marked explicitly.

---

## 1. Verdict

**APPROVE WITH CONDITIONS**

| Class | Count |
| --- | --- |
| Blocker | 0 |
| Important | 7 |
| Deferred | 8 |

**Integration statement.** Based on static review, the supported application paths that can remove the last active Admin are now guarded in `AuthService`, and the in-process serialization design is coherent. The implementation is **not** yet proven safe for production SQL Server integration. Isolated SQL Server runtime validation remains **mandatory** before this change is treated as closed or merged into a SQL Server deployment. That validation must cover `sp_getapplock`, `SERIALIZABLE` recount-and-write, lock timeout, rollback, and a two-process race against one database.

The original P0-6 acceptance required an Auth SQL Server test (`MASTER-PRIORITIZED-IMPLEMENTATION-ROADMAP.md` P0-6; `MASTER-P0-IMPLEMENTATION-PLAN.md` P0-6). This commit adds SQLite and source tests only.

---

## 2. Git verification performed for this review

- Fetched `origin`, including `p0/p0-6-last-admin-invariant-001`.
- `git rev-parse eb42c4641a7a4ca4f36fddbb59dffb6153057599^` = `51fa53915960ad35662b3e3fcabe7ed0da919d87`.
- `origin/p0/p0-6-last-admin-invariant-001` tip = `eb42c4641a7a4ca4f36fddbb59dffb6153057599`.
- Review branch created with `git checkout -B docs/grok-b-p0-6-review-001 51fa53915960ad35662b3e3fcabe7ed0da919d87`.
- Implementation files were read with `git show eb42c4641a7a4ca4f36fddbb59dffb6153057599:<path>` and `git diff 51fa53915960ad35662b3e3fcabe7ed0da919d87..eb42c4641a7a4ca4f36fddbb59dffb6153057599`.

Commit contents:

| Path | Change |
| --- | --- |
| `HR.Core/Services/Auth/AuthService.cs` | Last-admin checks, process gate, serializable transaction, SQL Server application lock |
| `HR/Pages/UsersPage.xaml.cs` | Role-before-name save order; reload persisted state after rejected mutation |
| `HR.Tests/LastAdminInvariantTests.cs` | Nine offline behavioral tests on SQLite |
| `HR.Tests/LastAdminInvariantSourceTests.cs` | Three source-order / string proofs |
| `HR.Tests/HR.Tests.csproj` | Adds `Microsoft.EntityFrameworkCore.Sqlite` 10.0.15 |
| `docs/p0/p0-6-last-admin-invariant-001/IMPLEMENTATION-REPORT.md` | Implementation report |

---

## 3. What the implementation changes

Baseline `AuthService.SetActiveAsync` wrote `IsActive` with no last-admin recount (baseline `HR.Core/Services/Auth/AuthService.cs` lines 67–78). Baseline `AssignRolesAsync` replaced `UserRole` rows with no last-admin check (baseline lines 121–136). Baseline `DeleteUserAsync` already refused deletion of the last active Admin, but the count and delete were not serialized (baseline lines 93–118). Baseline `UsersPage.SaveChanges_Click` wrote the display name before roles (baseline `HR/Pages/UsersPage.xaml.cs` lines 161–162).

The implementation defines an active Admin as `AppUser.IsActive == true` plus a `UserRole` whose `Role.Name` equals `AppRoles.Admin` (`HR.Core/Services/Auth/AppRoles.cs` lines 5–6; implementation `AuthService.IsAdmin` lines 288–289 and `CountOtherActiveAdminsAsync` lines 291–294).

Admin-reducing operations now enter `ExecuteAdminSensitiveMutationAsync` (`AuthService.cs` lines 300–314):

1. Wait on process-wide `SemaphoreSlim AdminMutationGate` (line 20).
2. `BeginTransactionAsync(IsolationLevel.Serializable)` (line 305).
3. On SQL Server, take transaction-owned exclusive `sp_getapplock` on `HR.Auth.LastActiveAdmin` (lines 316–339).
4. Recount, reject or write, `SaveChangesAsync`.
5. Commit. Transaction dispose rolls back if commit did not occur. The semaphore is released in `finally` (lines 310–313).

Rejected operations throw `InvalidOperationException` with stable Persian messages (lines 11–14).

---

## 4. Mandatory review area 1 — mutation-path coverage

### 4.1 Production writers of `AppUser`, `Role`, `UserRole`, `IsActive`

A full-tree search of `*.cs` on the baseline, plus `git show` of the implementation `AuthService`, found these production mutation sites:

| Site | Touches | Last-admin effect | Protected? |
| --- | --- | --- | --- |
| `AuthService.AssignRolesAsync` (impl. lines 139–162) | `UserRole` replace | Can demote last active Admin | Yes. Recount at lines 148–153 inside the mutation helper. |
| `AuthService.SetActiveAsync(..., false)` (impl. lines 78–103) | `AppUser.IsActive` | Can deactivate last active Admin | Yes. Recount at lines 96–98. Self-deactivation still throws first (lines 83–84). |
| `AuthService.DeleteUserAsync` (impl. lines 118–137) | `UserRole` + `AppUser` delete | Can delete last active Admin | Yes. Recount at lines 129–130. Self-delete still throws first (lines 123–124). Baseline already had the recount (baseline lines 105–113) without serialization. |
| `AuthService.SetActiveAsync(..., true)` (impl. lines 86–92) | `IsActive = true` | Increases or restores active users | Cannot reduce the active-Admin count. Intentionally outside the gate. |
| `AuthService.CreateUserAsync` / `CreateUserCoreAsync` (impl. lines 58–62, 232–264) | Inserts active user and roles | Can add an Admin | Cannot reduce the count. |
| `AuthService.CreateInitialAdminAsync` (impl. lines 48–56) | Inserts first Admin when `AppUsers` is empty | Creates the first Admin | Cannot reduce the count. Called from `HR/Pages/LoginWindow.xaml.cs` line 60. |
| `AuthService.EnsureRolesAsync` / `EnsureRolesCoreAsync` (impl. lines 46, 218–230) | Inserts missing `Role` rows named `Admin` / `HR` / `Viewer` | Adds role catalog rows | Does not rename or delete roles. |
| `AuthService.UpdateDisplayNameAsync` (impl. lines 106–115) | `DisplayName` | None | N/A |
| `AuthService.ResetPasswordAsync` (impl. lines 64–76) | Password / lockout fields | None | N/A |
| `AuthService.LoginAsync` (impl. lines 174–216) | Failed-attempt, lockout, `LastLoginAt`; also `EnsureRolesCoreAsync` | Does not change `IsActive` or roles | N/A for the invariant. Login still requires `IsActive` (`LoginPolicy.cs` lines 32–33). |
| `UsersPage` create / save / toggle / delete (`HR/Pages/UsersPage.xaml.cs` lines 109–110, 133, 155–156, 198) | Calls the `AuthService` methods above | UI only | Enforcement is in `AuthService`. |
| `EmployeeService.SoftDeleteAsync` / `HardDeleteAsync` (`HR.Core/Services/Data/EmployeeService.cs` lines 490–499, 502–596) | Employee rows | `FK_AppUser_Employee` is `ON DELETE SET NULL` (`HR/DB/DbScript.sql` lines 2808–2810; `PersonnelDbContext.cs` line 729) | User, roles, and `IsActive` remain. |
| Other services (`DepartmentService`, `LeaveService`, `LookupStore`, `AssessmentService`, `InterviewService`) | Non-auth tables | None | N/A |

No production API renames or deletes `Role` rows. `UserRole` → `Role` is `DeleteBehavior.NoAction` (`PersonnelDbContext.cs` line 737; `DbScript.sql` lines 3351–3352). `UserRole` → `AppUser` is cascade (`PersonnelDbContext.cs` line 736; `DbScript.sql` lines 3356–3358).

UI construction uses the factory: `UsersPage` (`UsersPage.xaml.cs` lines 20–22, 109, 132, 154, 174, 197) and `LoginWindow` (`LoginWindow.xaml.cs` line 16). `MainWindow` opens `UsersPage` only for `CurrentUser.IsAdmin` (`MainWindow.xaml.cs` lines 32, 206). `AccessGuard.RequireAdmin` uses session role `Admin` (`AppRoles.cs` lines 14–15, 67–70).

Startup (`HR/App.xaml.cs` lines 31–45) builds the factory and shows login. It does not seed or mutate users.

### 4.2 Paths that remain outside the invariant

Direct SQL against `AppUser` / `UserRole` / `Role` can still remove the last active Admin. That is outside supported role-management operations. See Deferred D-1.

The last-admin tests themselves deactivate a seed user by writing `IsActive` on the context (`LastAdminInvariantTests.cs` lines 216–220). That bypass is test-only.

### 4.3 Area 1 conclusion

Every production path that can demote, deactivate, or delete a user goes through `AuthService`. Those three reducing operations now share the last-admin recount and the mutation helper. No other service writes `AppUsers` or `UserRoles`. Coverage of supported application paths is complete on static inspection.

---

## 5. Mandatory review area 2 — transaction lifetime and DbContext ownership

### 5.1 Factory versus shared context

`AuthService` has two constructors (`AuthService.cs` lines 26–42):

- Factory constructor: each `RunAsync` creates and disposes a context (`RunAsync` lines 341–362). Production UI uses this path.
- Shared / owned context constructor: `RunAsync` reuses `_db` (lines 350, 361, 364–365). Tests and `AuthFlowTests` use this path (`AuthFlowTests.cs` line 27).

`AppComposition.Configure` registers `AddDbContextFactory<PersonnelDbContext>` and removes the scoped shared context (`HR/Composition/AppComposition.cs` lines 15–19, 26–32). Production `UsersPage` therefore gets a fresh context per `AuthService` call.

### 5.2 Transaction ownership

`ExecuteAdminSensitiveMutationAsync` begins the transaction on the same `PersonnelDbContext` that later queries and calls `SaveChangesAsync` (lines 305–308). `await using` dispose rolls back when `CommitAsync` did not succeed. The `await using` declaration sits inside the `try`, so dispose runs before `finally` releases `AdminMutationGate` (lines 303–313). A waiter cannot start the next recount while the previous transaction is still rolling back.

`AcquireSqlServerAdminMutationLockAsync` runs after `BeginTransactionAsync` (lines 305–306), which is required for `@LockOwner = N'Transaction'`.

### 5.3 Nested transactions

No production caller begins an outer transaction on the `AuthService` context. `AssessmentService` nested-transaction handling (`AssessmentService.cs` lines 286–287) uses employee/assessment contexts, not `AuthService`. If a shared-context caller had already opened a transaction, `BeginTransactionAsync` would throw because the connection is already in a transaction. That failure is fail-closed.

### 5.4 Execution strategy / `SqlServerRetryingExecutionStrategy`

`PersonnelDbContext.OnConfiguring` calls `UseSqlServer` with `UseHierarchyId` only (`PersonnelDbContext.cs` lines 17–25). `AppComposition.Configure` does the same (`AppComposition.cs` lines 28–31). Neither enables `EnableRetryOnFailure`. User-initiated `BeginTransactionAsync` is therefore compatible with the current SQL Server configuration.

If retry-on-failure is added later, EF Core will reject user-initiated transactions unless the mutation runs inside `CreateExecutionStrategy().ExecuteAsync`. See Deferred D-4.

### 5.5 Rollback and disposal

- Domain rejection throws before `SaveChangesAsync` on all three reducing paths (demotion lines 149–153, deactivation lines 97–98, deletion lines 129–130). Tracked entities are still unchanged on that path.
- `SaveChangesAsync` runs inside the open transaction (lines 101, 134, 159). A failed save or failed commit relies on transaction dispose.
- Factory `RunAsync` disposes the context after success or exception (lines 345–346, 356–357).
- Shared-context `RunAsync` does not call `ChangeTracker.Clear()`. See Important I-5.

### 5.6 Area 2 conclusion

Production factory ownership and transaction lifetime are consistent on static inspection. Current SQL Server configuration does not enable a retrying execution strategy. Shared-context reuse after a failed write remains a tracker hazard.

---

## 6. Mandatory review area 3 — `sp_getapplock`

Implementation (`AuthService.cs` lines 316–339):

```text
DECLARE @lockResult int;
EXEC @lockResult = sp_getapplock
    @Resource = N'HR.Auth.LastActiveAdmin',
    @LockMode = N'Exclusive',
    @LockOwner = N'Transaction',
    @LockTimeout = 15000;
IF @lockResult < 0
    THROW 50001, N'قفل تغییر مدیران سامانه گرفته نشد. دوباره تلاش کنید.', 1;
```

| Topic | Assessment |
| --- | --- |
| Invocation | `ExecuteSqlRawAsync` of a constant batch. Correct, because `ExecuteSqlRawAsync` returns rows-affected, not the `sp_getapplock` return code. The code is captured in T-SQL. |
| Resource identity | Constant `HR.Auth.LastActiveAdmin`, well under the 255-character `nvarchar` limit. Application locks are database-scoped, which matches multi-process use of one `Personnel` database. |
| Lock mode / owner | `Exclusive` + `Transaction`. Released on commit or rollback. Matches the serializable transaction. |
| Timeout | `@LockTimeout = 15000` (15 seconds). Default EF command timeout is 30 seconds, so the application-lock timeout should surface first. |
| Parameter types | Resource, mode, and owner are Unicode string literals. Timeout is an integer literal. No user input is concatenated. |
| Return codes | Documented codes are `0` (granted), `1` (granted after wait), `-1` (timeout), `-2` (canceled), `-3` (deadlock victim), `-999` (parameter or other error). `@lockResult < 0` treats `0` and `1` as success and all documented failure codes as failure. |
| Non-SQL Server | `IsSqlServer()` returns before the batch (lines 318–319). SQLite tests skip the lock. |
| Exception path | `THROW 50001` becomes a provider exception. The catch at lines 335–337 wraps every exception except `InvalidOperationException` into `LastActiveAdminLockFailedMessage`. |

Static issues:

- The C# layer never inspects the numeric return code. Timeout, deadlock victim, cancel, and `-999` all become the same retry message. That is acceptable for the UI, weaker for diagnostics.
- The same catch also rewrites unrelated SQL failures from this batch (permissions, connectivity, batch compilation) as lock failure. See Important I-3.
- `THROW` inside this batch was not executed in this review. SQL Server requires the statement before `THROW` to be semicolon-terminated; the `EXEC` line is terminated (line 330). Runtime compilation of the batch remains part of mandatory SQL Server validation.

The source test `SqlServerLock_UsesTransactionOwnedExclusiveAppLock` (`LastAdminInvariantSourceTests.cs` lines 37–45) checks that the resource name, `Exclusive`, `Transaction`, `sp_getapplock`, and `IsSqlServer()` appear in the file. It does not check timeout, return-code handling, or `THROW`.

---

## 7. Mandatory review area 4 — cross-process concurrency and races

### 7.1 In-process

`AdminMutationGate` is `static` (`AuthService.cs` line 20). Two `UsersPage` clicks, or two factory-created `AuthService` instances in one process, cannot recount until the previous mutation commits or rolls back. The WPF handlers are `async void`, so overlapping clicks are realistic (`UsersPage.xaml.cs` lines 96, 144, 187).

### 7.2 Cross-process / multi-instance

The process semaphore does not cross process boundaries. Two HR desktop processes can share one SQL Server database (`PersonnelConnection.Fallback` uses `Database=Personnel`, `PersonnelConnection.cs` lines 11–12). Cross-process safety therefore depends on:

1. `SERIALIZABLE` isolation for the recount and write (line 305).
2. Transaction-owned exclusive `sp_getapplock` (lines 326–330).

`HR/DB/DbScript.sql` sets `READ_COMMITTED_SNAPSHOT OFF` (line 59) and `ALLOW_SNAPSHOT_ISOLATION OFF` (line 55). Default reads are locking `READ COMMITTED`. Baseline delete/demote races were possible because two sessions could both observe two active Admins and both commit. `READ COMMITTED` without the new locks would still be unsafe. `SERIALIZABLE` takes range locks on the active-Admin query; the application lock additionally queues Admin-reducing mutations from every connection.

`READ COMMITTED SNAPSHOT`, if enabled later on a live server, does not apply to `SERIALIZABLE`. The explicit isolation level remains the relevant setting.

### 7.3 Deadlocks and lock ordering

Admin-reducing mutations always acquire locks in this order: process gate → serializable transaction → application lock → `AppUser` / `UserRole` / `Role` reads and writes.

`LoginAsync` updates `AppUser` lockout fields without the application lock (`AuthService.cs` lines 192–205). Other services write employee tables on separate factory contexts. Under `SERIALIZABLE`, an Admin mutation can block or deadlock with a concurrent login update of the same `AppUser` row. SQL Server chooses a deadlock victim; the mutation then fails and rolls back. That is an availability risk, not a last-admin bypass, provided the victim path does not commit. See Important I-4.

No second application-lock resource is used, so application-lock cycles are not introduced.

### 7.4 Area 4 conclusion

The static design addresses the original two-session last-two-Admin race. Cross-process correctness on SQL Server is implemented and unexecuted. Runtime validation of two processes, timeout, and deadlock victim behavior remains mandatory.

---

## 8. Mandatory review area 5 — reactivation, creation, role catalog, case, concurrent role changes

### 8.1 Reactivation

`SetActiveAsync(..., true)` writes `IsActive = true` without the gate (lines 86–92). Reactivation cannot reduce the active-Admin count. Concurrent reactivation of a second Admin while the last active Admin is being deactivated can only increase the recount seen by a later mutation, or cause a conservative rejection if the deactivation counted first. Neither outcome leaves zero active Admins.

### 8.2 User creation

`CreateUserAsync` inserts an active user (lines 247–261). Creation is not serialized with the admin gate. Concurrent creation of a new Admin during a last-Admin demotion can cause a false rejection if the demotion counted before the insert committed. After the new Admin is committed, a later demotion can succeed. Creation cannot produce zero active Admins.

`CreateInitialAdminAsync` still uses a non-atomic empty-table check (lines 51–54). Two processes could both insert an initial Admin. That can create two Admins, not zero.

### 8.3 Role rename / delete

There is no production rename or delete API. `EnsureRolesCoreAsync` only inserts missing canonical names (lines 218–226). `UQ_Role_Name` exists (`DbScript.sql` lines 2644–2648). Seed rows are `Admin`, `HR`, `Viewer` (lines 2197–2199). A manual `UPDATE dbo.Role SET Name = ...` could desynchronize `IsAdmin` from stored privileges. See Deferred D-2.

### 8.4 Case sensitivity and role-name matching

| Check | Comparison | Location |
| --- | --- | --- |
| `IsAdmin` | C# `==` (ordinal, case-sensitive) | `AuthService.cs` lines 288–289 |
| `remainsAdmin` | C# `role.Name == AppRoles.Admin` | lines 148 |
| `CountOtherActiveAdminsAsync` | EF / SQL `link.Role.Name == AppRoles.Admin` | lines 291–294 |
| `ResolveRolesAsync` | `names.Contains(role.Name)` translated to SQL `IN` | lines 266–272 |
| `AccessGuard.CanManageUsers` | C# `role == Admin` | `AppRoles.cs` lines 14–15 |
| UI combo tags | `Admin` / `HR` / `Viewer` | `UsersPage.xaml` lines 312–314 |

SQL Server unique indexes on this catalog are typically case-insensitive; the script does not declare an explicit collation. Canonical seed data uses exact `Admin`, so C# and SQL agree on shipped data. If a `Role.Name` differed only by case, `IsAdmin` could return false while the SQL count still treated the row as Admin, and the last-admin guard would be skipped. `AccessGuard` would also refuse that session role. See Deferred D-3.

`ResolveRolesAsync` uses `Distinct(StringComparer.Ordinal)` (line 268). UI tags are canonical.

### 8.5 Concurrent role changes

All `AssignRolesAsync` calls, including Viewer → HR, take the admin mutation helper (lines 144–160). Concurrent demotion of the last two Admins is serialized. Concurrent assignment on the same user is also serialized. Unrelated role changes still take the lock, which is conservative.

Inactive Admins can be demoted or deleted because the guard requires `user.IsActive` (lines 129, 149). That does not reduce the active-Admin count.

A last active Admin can still attempt self-demotion; the new recount rejects it. Self-deactivation and self-delete continue to fail earlier with their original messages (lines 83–84, 123–124).

### 8.6 Area 5 conclusion

Reactivation and creation cannot violate the invariant. Concurrent reducing role changes are serialized on the supported path. Role rename/delete is not an application feature. Case mismatch is a residual data-quality risk on non-canonical `Role.Name` values.

---

## 9. Mandatory review area 6 — failed operations, ChangeTracker, persisted state

### 9.1 Rejection before write

On last-admin rejection, the three reducing methods throw before mutating tracked role or `IsActive` state. A subsequent query on a new context sees the original persisted rows. The behavioral tests open a fresh context for assertions (`LastAdminInvariantTests.cs` lines 229–246).

### 9.2 Failure after tracked mutation

If `SaveChangesAsync` or `CommitAsync` fails after `RemoveRange` / `IsActive = false` / role replace:

- The transaction dispose rolls back persisted state.
- Factory contexts are disposed, so the dirty tracker is discarded. Production UI uses this path.
- Shared-context callers keep the dirty tracker. A later `SaveChangesAsync` on the same context can rewrite the rolled-back mutation. `AuthService.RunAsync` does not clear the tracker (lines 341–362). See Important I-5.

### 9.3 Application-lock failure

Lock failure throws before `action()` (lines 306–307). No Admin row is written. The transaction rolls back and the semaphore is released.

### 9.4 UsersPage two-step save

`SaveChanges_Click` now calls `AssignRolesAsync` then `UpdateDisplayNameAsync` (`UsersPage.xaml.cs` lines 155–156). Each call uses a new factory context (`RunAsync` lines 345–346). They are separate commits. See area 7.

### 9.5 Area 6 conclusion

Rejected last-admin operations do not persist the rejected role or active-state change. Production factory disposal contains tracker dirtiness. Shared-context reuse after a failed write can leave tracker state inconsistent with the database.

---

## 10. Mandatory review area 7 — UsersPage error recovery

### 10.1 Baseline behavior

Baseline mutation catches only set `StatusText` (baseline `UsersPage.xaml.cs` lines 123, 168, 210). Baseline save wrote display name first (lines 161–162), so a later last-admin rejection could leave the new display name committed. Baseline reload cleared the grid and did not restore the selected form after a failed mutation (lines 28–43).

### 10.2 Implementation behavior

- `SaveChanges_Click` assigns roles before the display-name write (`UsersPage.xaml.cs` lines 155–156). A rejected last-Admin demotion no longer persists the sibling display-name change from the same click.
- Failed save, toggle, and delete call `ShowMutationErrorAsync` (lines 117, 162, 204).
- `ShowMutationErrorAsync` reloads from `ListUsersAsync`, restores the selected row and form from persisted data, then writes the domain message (lines 212–235).
- `ReloadCoreAsync` clears collections, reloads, and resets the form to new-user mode before restore (lines 237–246).

This addresses the stale combo / stale active-state problem after a rejected mutation.

### 10.3 Remaining UI issues

- If `AssignRolesAsync` succeeds and `UpdateDisplayNameAsync` then fails, the role change stays committed. The error handler reloads that persisted state. See Important I-2.
- `ToggleActive_Click` writes the success status before `ReloadAsync` (lines 199–200). A later reload failure can leave the success text on screen. Deferred D-7.
- `Create_Click` still reports errors without reload (lines 138–141). Creation cannot remove the last Admin.
- `ReloadCoreAsync` clears `_all` / `_rows` before the list call. If `ListUsersAsync` throws, the grid is empty and `ShowMutationErrorAsync` appends both messages (lines 228–231).
- No WPF runtime pass was possible in this review environment. Source test `UsersPage_RejectedRoleActiveAndDeleteMutations_ReloadPersistedStateAndShowTheError` (`LastAdminInvariantSourceTests.cs` lines 48–71) checks strings and save-order only.

### 10.4 Display-name partial commit

The dangerous baseline partial commit (name saved, demotion rejected, UI still showing the attempted role) is closed by the order swap plus reload. The reverse partial commit (role saved, name failed) remains.

---

## 11. Mandatory review area 8 — the 12 new tests

`LastAdminInvariantTests` contains nine facts. `LastAdminInvariantSourceTests` contains three facts. Total: 12.

| Test | File / lines | Exercises real `AuthService`? | Assessment |
| --- | --- | --- | --- |
| `SoleAdmin_CannotBeDemoted` | `LastAdminInvariantTests.cs` 35–49 | Yes | Meaningful. Asserts domain message, remaining Admin role, count 1. |
| `SoleAdmin_CannotBeDeactivated` | 51–66 | Yes | Meaningful. Uses an inactive second Admin so the actor is not the deactivation target. |
| `SoleAdmin_CannotBeDeleted` | 68–82 | Yes | Meaningful. Session actor is an HR user signed in with Admin roles (`SignInAdminActor`, lines 250–257). |
| `TwoActiveAdmins_DemotingOne_IsAllowed` | 84–99 | Yes | Meaningful allowance path. |
| `TwoActiveAdmins_DeactivatingOne_IsAllowed` | 101–115 | Yes | Meaningful allowance path. |
| `UnrelatedRoleChange_DoesNotRequireASecondAdmin` | 117–134 | Yes | Meaningful. Viewer → HR and Admin keeping Admin. |
| `ConcurrentDemotions_OfTheLastTwoAdmins_LeaveAtLeastOneActiveAdmin` | 136–154 | Yes, two factory contexts | Meaningful in-process race. Requires one success and one demotion message, remaining count 1. |
| `ConcurrentDeactivations_OfTheLastTwoAdmins_LeaveAtLeastOneActiveAdmin` | 156–174 | Yes | Meaningful in-process race. |
| `ConcurrentDemotionAndDeactivation_OfTheLastTwoAdmins_LeaveAtLeastOneActiveAdmin` | 176–193 | Yes | Weaker: accepts any `InvalidOperationException` and only `count >= 1`. |
| `AssignRolesSetActiveAndDelete_UseTheAdminMutationGateAndSerializableTransaction` | `LastAdminInvariantSourceTests.cs` 9–34 | No. Source order only | Useful structure proof. Tautological as a runtime proof: it passes if the strings exist in that order. |
| `SqlServerLock_UsesTransactionOwnedExclusiveAppLock` | 36–45 | No | String presence only. Does not prove the batch runs. |
| `UsersPage_RejectedRoleActiveAndDeleteMutations_ReloadPersistedStateAndShowTheError` | 48–71 | No | String / order proof of UI handlers. |

The nine behavioral tests call the real service against a SQLite file and `OfflineAuthDbContext` (lines 8–12, 272–320). They are not tautological. They prove in-process service behavior on SQLite.

They do **not** prove:

- SQL Server `sp_getapplock` acquisition, timeout, or release.
- SQL Server `SERIALIZABLE` range locks.
- Two OS processes against one database.
- Application-lock failure mapping.
- Shared-context tracker state after failure.
- Reactivation concurrent with demotion.
- UsersPage runtime reload.

`IsSqlServer()` is false on the SQLite provider (`AuthService.cs` lines 318–319), so the concurrent tests exercise `AdminMutationGate` plus SQLite transactions, not the SQL Server lock.

`dotnet` is not installed in this review environment, so the 12 tests were not re-executed here. The implementation report claims they passed offline. This review treats that claim as unverified.

Existing `AuthFlowTests.InitialAdmin_Login_Lockout_AndViewerCannotMutate` (`AuthFlowTests.cs` lines 16–64) still has no last-admin demotion, deactivation, or concurrent SQL case. P0-6 asked for an Auth SQL test.

---

## 12. Mandatory review area 9 — missing SQL Server tests and overlooked paths

### 12.1 Missing SQL Server integration tests

Required before integration, on an isolated non-production catalog, never `Personnel`:

1. Sole Admin demotion, deactivation, and deletion each throw and leave one active Admin.
2. Two active Admins: demote / deactivate / delete one succeeds.
3. Two connections, two processes: concurrent demotion of the last two Admins leaves one active Admin.
4. Mixed demotion + deactivation across two processes.
5. `sp_getapplock` is granted inside the transaction and released on commit and on rollback.
6. Lock timeout (`@LockTimeout = 15000`) returns `LastActiveAdminLockFailedMessage` and writes nothing.
7. The T-SQL batch compiles and `THROW 50001` surfaces as the domain error.
8. Failed mutation leaves persisted `AppUser` / `UserRole` unchanged.
9. Login during an Admin mutation does not leave zero active Admins; record deadlock/timeout behavior.
10. `UsersPage` rejected save restores the persisted Admin role (Windows UI).

### 12.2 Overlooked or residual mutation paths

| Path | Status |
| --- | --- |
| Direct SQL `UPDATE`/`DELETE` on `AppUser`, `UserRole`, `Role` | Can still violate the invariant. Unsupported. |
| Test helper direct `IsActive` write | Test-only (`LastAdminInvariantTests.cs` lines 216–220). |
| Employee hard delete | Sets `AppUser.EmployeeId` null; user remains. |
| Role rename/delete API | None in production. |
| `CreateUserAsync` / reactivation | Cannot reduce the count. |
| `LoginAsync` | Cannot reduce the count. |
| Multi-role UI display | `UserRow.From` uses the first role name (`UsersPage.xaml.cs` line 282). Pre-existing. A later save writes a single combo role. Last-Admin demotion is now rejected by the service. See Deferred D-5. |

No overlooked production service write of `AppUsers` / `UserRoles` was found.

---

## 13. Findings

### 13.1 Blocker (0)

No static defect was found that lets a supported `AuthService` or `UsersPage` path persist zero active Admins, or that makes the current SQL Server configuration unable to begin the new user transaction.

### 13.2 Important (7)

**I-1. SQL Server runtime validation and SQL integration tests are missing.**  
P0-6 required an Auth SQL Server test. The new tests use SQLite (`LastAdminInvariantTests.cs` lines 8–12, 272–275) and skip `AcquireSqlServerAdminMutationLockAsync` because `IsSqlServer()` is false (`AuthService.cs` lines 318–319). `AuthFlowTests.cs` lines 16–64 still contain no last-admin SQL case. Cross-process safety depends on unexecuted SQL Server behavior. This is the integration condition.

**I-2. UsersPage save still uses two commits; role-then-name leaves a reverse partial commit.**  
`SaveChanges_Click` calls `AssignRolesAsync` and then `UpdateDisplayNameAsync` on separate factory contexts (`UsersPage.xaml.cs` lines 154–156; `AuthService.RunAsync` lines 345–346). A rejected demotion no longer writes the display name. If the role write succeeds and the display-name write fails, the role change remains committed. The error handler reloads that state (`UsersPage.xaml.cs` lines 160–162, 212–235).

**I-3. Application-lock failures and unrelated SQL errors share one domain message.**  
`AcquireSqlServerAdminMutationLockAsync` wraps every exception other than `InvalidOperationException` as `LastActiveAdminLockFailedMessage` (`AuthService.cs` lines 335–337). Timeout, deadlock victim, permission errors, and batch failures become the same retry text. The operation fails closed, which protects the invariant, and operators lose the underlying SQL cause.

**I-4. Serializable Admin mutations can block or deadlock with login and other `AppUser` writers.**  
Admin-reducing work now runs at `IsolationLevel.Serializable` (`AuthService.cs` line 305). `LoginAsync` updates the same `AppUser` rows without the application lock (lines 192–205). The shipped database uses locking reads (`DbScript.sql` lines 55, 59). A deadlock victim or lock wait can fail a legitimate Admin change or a login. The invariant stays intact if the failed transaction rolls back. This interaction is untested.

**I-5. Shared `DbContext` callers can keep a dirty ChangeTracker after a failed write.**  
The shared-context constructor remains public (`AuthService.cs` lines 26–37). After `SaveChangesAsync` mutates tracked entities, a failed save or commit rolls back the database while the tracker still holds deleted or modified entities. `RunAsync` does not clear the tracker (lines 350, 361). Production `UsersPage` uses the factory and disposes the context (lines 345–346). Tests and any future shared-context caller can persist a rolled-back mutation on the next `SaveChangesAsync`.

**I-6. Test gaps leave real hazards unexercised.**  
The mixed concurrency test accepts any `InvalidOperationException` (`LastAdminInvariantTests.cs` lines 188–192). Source tests prove strings, not runtime (`LastAdminInvariantSourceTests.cs` lines 9–71). There is no test for lock failure, reactivation, shared-context tracker state, self-demotion of the last Admin, or UsersPage runtime recovery. Concurrent SQLite tests do not execute `sp_getapplock`.

**I-7. UsersPage recovery is proven only in source, and create/reset errors still skip reload.**  
`ShowMutationErrorAsync` is the right recovery shape (`UsersPage.xaml.cs` lines 212–235). This Linux review could not run WPF. `Create_Click` and `Reset_Click` still only set `StatusText` (lines 138–141, 181–183). Reset cannot change Admin state. Create cannot remove the last Admin. The remaining gap is unverified UI behavior for the three reducing operations.

### 13.3 Deferred (8)

**D-1. Direct database edits can still remove the last active Admin.**  
No trigger or constraint encodes the invariant (`DbScript.sql` `AppUser` / `Role` / `UserRole` tables, lines 171–188, 1383–1390, 1567–1575). Supported operations go through `AuthService`.

**D-2. Manual role rename or delete is outside the application and can desynchronize Admin detection.**  
`EnsureRolesCoreAsync` inserts missing canonical names only (`AuthService.cs` lines 218–226). `FK_UserRole_Role` has no cascade (`DbScript.sql` lines 3351–3352).

**D-3. C# ordinal Admin matching and SQL collation matching can diverge on non-canonical `Role.Name` values.**  
`IsAdmin` uses C# `==` (`AuthService.cs` lines 288–289). `CountOtherActiveAdminsAsync` uses SQL equality (lines 291–294). Seed data is exact `Admin` (`DbScript.sql` line 2197; `AppRoles.cs` line 5).

**D-4. Enabling `EnableRetryOnFailure` later would break the new user-initiated transactions unless they are wrapped in the execution strategy.**  
Current configuration does not enable retry (`PersonnelDbContext.cs` lines 17–25; `AppComposition.cs` lines 28–31).

**D-5. UsersPage displays only the first role on a multi-role user.**  
`UserRow.From` (`UsersPage.xaml.cs` line 282). Pre-existing. The service now refuses a last-Admin demotion if a later save writes a non-Admin combo value.

**D-6. `CreateInitialAdminAsync` can race on an empty user table and create two initial Admins.**  
`AuthService.cs` lines 51–54. This cannot produce zero Admins.

**D-7. Session roles are not refreshed after a successful self-demotion when another Admin remains; toggle success text is written before reload.**  
`AuthSession` is process memory (`AppRoles.cs` lines 40–46). `ToggleActive_Click` sets success text before `ReloadAsync` (`UsersPage.xaml.cs` lines 199–200).

**D-8. Process gate wait has no timeout; application-lock timeout is a fixed 15 seconds.**  
`AdminMutationGate.WaitAsync()` (`AuthService.cs` line 302) waits until the holder finishes. `@LockTimeout = 15000` (line 330) is a product choice. A stuck holder delays other Admin mutations.

---

## 14. Conditions for integration

1. Run the isolated SQL Server cases in section 12.1. Do not use production `Personnel`.
2. Confirm the `sp_getapplock` batch compiles, grants on `0`/`1`, and fails closed on `-1`/`-2`/`-3`/`-999`.
3. Confirm two processes cannot remove the last two active Admins.
4. Confirm rollback after a rejected or failed mutation leaves `AppUser` / `UserRole` unchanged.
5. Treat Important findings I-2 through I-7 as open follow-up unless a later change closes them. They do not, on static evidence, reopen the last-admin hole on supported paths.
6. Do not merge this review branch as a substitute for that SQL Server run. This review commit contains documentation only.

---

## 15. Conclusion

`eb42c4641a7a4ca4f36fddbb59dffb6153057599` closes the baseline holes that allowed last-Admin demotion (`AssignRolesAsync`) and last-Admin deactivation (`SetActiveAsync`), and it serializes the existing last-Admin delete check. Supported production mutation paths were inspected across `AuthService`, `UsersPage`, `LoginWindow`, startup, employee delete, and schema constraints.

Static review supports **APPROVE WITH CONDITIONS**. The implementation is a credible service-layer fix for in-process and, by design, cross-process use. It is **not** safe to treat as SQL Server-validated. SQL Server runtime validation remains mandatory.
