# P0-6 last-active-Admin invariant — implementation report

| Field | Value |
| --- | --- |
| Task | `TASK-MASTER-P0-6-LAST-ADMIN-INVARIANT-IMPLEMENTATION-001` |
| Architecture reference | Master full-system audit P0-6 — MFSA-008 |
| Repository | `https://github.com/shadowbootloader/HR` |
| Branch | `p0/p0-6-last-admin-invariant-001` |
| Exact parent | `51fa53915960ad35662b3e3fcabe7ed0da919d87` |
| Implementation commit | The single commit on this branch whose parent is `51fa53915960ad35662b3e3fcabe7ed0da919d87`. Resolve with `git rev-parse HEAD` after checkout. |
| SQL Server / LocalDB / `Personnel` | Not executed. Not connected. |
| Schema migration | None. |
| Pull request / merge | Not opened. Not merged. |

This report is part of the single implementation commit. `git rev-parse HEAD^` on that commit is exactly `51fa53915960ad35662b3e3fcabe7ed0da919d87`.

---

## 1. What changed

The last-active-Admin invariant is now enforced in `AuthService`, which is the only production service that mutates `AppUser` roles, `IsActive`, or user rows.

Supported operations that can leave zero active administrators, and the new service-layer result:

| Path | Before | After |
| --- | --- | --- |
| `AssignRolesAsync` | Replaced the role set with no last-admin check. | Rejects demotion of the last active Admin. |
| `SetActiveAsync(..., false)` | Blocked only self-deactivation. | Also rejects deactivation of the last active Admin. |
| `DeleteUserAsync` | Counted other active Admins, but the count and delete were not serialized. | Same domain rule, now inside the shared mutation lock and serializable transaction. |

An active Admin is an `AppUser` with `IsActive == true` and a `UserRole` whose `Role.Name` is `Admin`. Inactive Admins do not satisfy the invariant. Reactivation (`SetActiveAsync(..., true)`), display-name updates, password reset, login lockout, user creation, and unrelated role changes cannot reduce the active-Admin count and are not blocked by this rule.

Rejected operations throw `InvalidOperationException` with a stable Persian domain message:

- Demotion: `آخرین مدیر فعال را نمی‌توان از نقش مدیر خارج کرد.`
- Deactivation: `آخرین مدیر فعال را نمی‌توان غیرفعال کرد.`
- Deletion: `آخرین مدیر فعال را نمی‌توان حذف کرد.` (unchanged text)
- SQL Server application-lock failure: `قفل تغییر مدیران سامانه گرفته نشد. دوباره تلاش کنید.`

Self-deactivation and self-delete checks still run first and keep their existing messages.

### Files changed

- `HR.Core/Services/Auth/AuthService.cs`
- `HR/Pages/UsersPage.xaml.cs`
- `HR.Tests/HR.Tests.csproj` (adds `Microsoft.EntityFrameworkCore.Sqlite` 10.0.15 for the offline store only)
- `HR.Tests/LastAdminInvariantTests.cs` (new)
- `HR.Tests/LastAdminInvariantSourceTests.cs` (new)
- `docs/p0/p0-6-last-admin-invariant-001/IMPLEMENTATION-REPORT.md` (this report)

Not changed: schema scripts, migrations, `PersonnelDbContext` production mapping, login flow, `SqlServerFixture`, SQL opt-in variables.

---

## 2. Service-layer invariant design

`UsersPage` is not the enforcement point. Every production caller of role assignment, deactivation, and deletion goes through `AuthService`.

Inspection of mutation sites:

- `HR.Core/Services/Auth/AuthService.cs`: `AssignRolesAsync`, `SetActiveAsync`, `DeleteUserAsync`, `CreateUserAsync`, `CreateInitialAdminAsync`.
- `HR/Pages/UsersPage.xaml.cs`: the only UI that calls the three mutating methods.
- `HR/Pages/LoginWindow.xaml.cs`: creates the initial Admin only when the user table is empty.
- No other service writes `AppUsers` or `UserRoles`.

`AssignRolesAsync` now:

1. Loads the target user with roles.
2. Resolves the requested role set.
3. If the user is currently an active Admin and the new set does not contain `Admin`, counts other active Admins.
4. Throws the demotion message when that count is zero.
5. Otherwise replaces the role rows and saves.

`SetActiveAsync(false)` recounts after the existing self-deactivation guard. `DeleteUserAsync` keeps the existing last-active-Admin deletion rule and now runs it under the same lock.

The recount always happens after the lock is held, so a concurrent winner is visible to the loser.

---

## 3. Transaction and locking strategy

Admin-reducing mutations run through `ExecuteAdminSensitiveMutationAsync`:

1. Wait on a process-wide `SemaphoreSlim(1, 1)` (`AdminMutationGate`).
2. Begin a database transaction at `IsolationLevel.Serializable`.
3. If the provider is SQL Server, take `sp_getapplock` with resource `HR.Auth.LastActiveAdmin`, `Exclusive`, `Transaction` owner, 15 second timeout.
4. Recount active Admins, reject or write, `SaveChangesAsync`.
5. Commit.
6. Release the semaphore in `finally`. The transaction dispose rolls back if commit did not happen.

### Why this is safe in-process / offline

The WPF host creates a new `AuthService` and a new `DbContext` per `UsersPage` click. Two overlapping clicks, or two `AuthService` instances in the same process, would otherwise both read “two active Admins” and both commit a demotion or deactivation.

The static semaphore serializes those mutations inside one process. The second caller cannot start its recount until the first caller has committed or rolled back. Offline tests exercise this path with two factory-created contexts against one SQLite file: concurrent demotion, concurrent deactivation, and mixed demotion+deactivation of the last two Admins each leave exactly one active Admin.

SQLite serializable transactions add a second in-process barrier for the offline store. The semaphore is the guarantee that does not depend on provider isolation behavior.

### Why this is safe on SQL Server

The process semaphore does not cross process boundaries. Two HR desktop processes can share one SQL Server database. On SQL Server the implementation therefore also:

- Runs the recount and the write in one `SERIALIZABLE` transaction. SQL Server serializable isolation takes range locks on the active-Admin query, so a second transaction cannot observe the same last-two-Admin snapshot and then write a conflicting demotion.
- Takes a transaction-owned exclusive `sp_getapplock` on a single resource name before the recount. That lock queues concurrent Admin-reducing mutations from every connection to that database, including a second application process. The lock is released automatically on commit or rollback.

`READ COMMITTED` without these locks would be unsafe: two transactions could both count two Admins and both commit.

The SQL Server branch is compiled and source-tested. It was not executed in this environment.

### What this strategy does not claim

- Direct SQL updates that bypass `AuthService` are outside supported role-management operations.
- A process crash after commit is durable; a crash before commit rolls back with the transaction.
- Application-lock timeout returns a domain error and does not apply the change.

---

## 4. UsersPage error handling

`UsersPage` has no separate view-model. The code-behind is the UI wiring.

Changes:

- `SaveChanges_Click` assigns roles before updating the display name, so a rejected last-Admin demotion does not persist a sibling display-name write from the same click.
- Failed save, activate/deactivate, and delete call `ShowMutationErrorAsync`.
- That helper reloads users from `ListUsersAsync`, restores the selected user form from persisted data, and writes the domain exception message to `StatusText`.
- The grid and role combo therefore return to the stored Admin role or active state. The UI does not keep the rejected combo selection, and it does not show the success text.

`ReloadAsync` on page load still catches list failures into `StatusText`. Mutation failures use `ReloadCoreAsync` so a reload error can be appended without swallowing the original domain message.

There is no WPF UI automation in this Linux environment. `LastAdminInvariantSourceTests.UsersPage_RejectedRoleActiveAndDeleteMutations_ReloadPersistedStateAndShowTheError` proves the catch paths, reload, form restore, and error assignment in source. The WPF project compiled in Release with warnings as errors.

---

## 5. Offline validation

SQL opt-in variables were unset: `HR_TEST_SQL` empty, `HR_DI_LIFETIME_SQL_OPT_IN` empty. No SQL Server, LocalDB, or `Personnel` connection was opened.

### Release build, warnings as errors

```text
dotnet build HR.slnx -c Release -p:EnableWindowsTargeting=true -p:TreatWarningsAsErrors=true
```

Result: Build succeeded. 0 Warning(s). 0 Error(s). Projects built: `HR.Core`, `HR` (`net10.0-windows` with Windows targeting), `HR.Tests`.

### Full offline suite

```text
dotnet test HR.slnx -c Release --no-build
```

Result: Failed 0, Passed 292, Skipped 35, Total 327.

Baseline on parent `51fa53915960ad35662b3e3fcabe7ed0da919d87` before this change: Failed 0, Passed 280, Skipped 35, Total 315. The 12 added tests all passed. The 35 skipped tests remain the existing SQL-backed cases.

### Focused last-admin tests

```text
dotnet test HR.Tests/HR.Tests.csproj -c Release --no-build --filter FullyQualifiedName~LastAdminInvariant
```

Result: Failed 0, Passed 12, Skipped 0, Total 12.

Covered behaviors:

1. Sole Admin demotion rejected; Admin role remains.
2. Sole Admin deactivation rejected; user stays active.
3. Two active Admins: demoting one and deactivating one are allowed.
4. Unrelated role changes (Viewer → HR, Admin keeping Admin) succeed with one active Admin.
5. Concurrent demotion of the last two Admins, concurrent deactivation of the last two Admins, and concurrent demotion plus deactivation each leave exactly one active Admin.
6. Sole Admin deletion remains rejected.
7. Source proofs for the gate/transaction/app-lock order and UsersPage error reload.

Existing `AuthServiceFactoryLifetimeTests`: Passed 3, Failed 0. Self-deactivation still throws before any database work, so the closed-endpoint factory test still observes the original message.

### Offline store used by the behavioral tests

`PersonnelDbContext` maps SQL Server `HierarchyId`, so InMemory and SQLite cannot build the production model unchanged. The tests use `OfflineAuthDbContext`, a test-only subclass that ignores those SQL Server-only columns, and a temporary SQLite file. That store is not SQL Server and is not a production database.

---

## 6. Offline-verified concurrency versus unexecuted SQL Server behavior

Verified offline, in this process, against SQLite:

- The process semaphore plus serializable transaction prevent two concurrent `AuthService` operations from removing the last two active Admins.
- After those races, at least one active Admin remains; the observed remaining count was exactly one.
- Sequential sole-Admin rejection and multi-Admin allowance behave as specified.

Not executed here:

- SQL Server `SERIALIZABLE` range locks.
- `sp_getapplock` acquisition, timeout, and release on commit/rollback.
- Two OS processes mutating Admins against one SQL Server database.
- SQL Server deadlock or lock-timeout behavior under load.

Those SQL Server mechanisms are implemented and explained above. They remain unverified until a dedicated non-production SQL Server run is authorized. This task forbade that run.

---

## 7. Schema migration status

No schema migration. The invariant uses existing `AppUser`, `Role`, and `UserRole` tables. `sp_getapplock` is a SQL Server built-in and does not require a table, procedure, or migration. No concrete technical necessity for a schema change was found.

---

## 8. Deferred risks

- SQL Server lock behavior is implemented but unexecuted in this environment, as required.
- Direct database edits outside `AuthService` can still violate the invariant.
- `SaveChanges_Click` still performs two `AuthService` calls. Role assignment now runs first, so a last-Admin rejection does not write the display name. If role assignment succeeds and the later display-name write fails, the role change remains committed; the error handler reloads that persisted state.
- Application-lock timeout is 15 seconds. A stuck SQL Server lock holder surfaces the lock-failed domain error rather than applying a partial change.
- SQLite is a test-only provider. Production remains SQL Server through the existing `PersonnelDbContext` configuration.
