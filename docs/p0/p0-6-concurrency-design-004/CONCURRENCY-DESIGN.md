# P0-6 shared user-concurrency design

| Field | Value |
| --- | --- |
| Task | `TASK-MASTER-P0-6-SHARED-USER-CONCURRENCY-DESIGN-004` |
| Repository | `https://github.com/shadowbootloader/HR` |
| Branch | `p0/p0-6-concurrency-design-004` |
| Exact baseline / parent | `92915033ad5bf699eaaa616f8bfa21f594017a5e` |
| Baseline parent (verified) | `3c44a1aba4414793f6623710e841646145e1232f` |
| Scope | Architecture investigation and implementation proposal only |
| Source / tests | **Not modified** |
| SQL Server / LocalDB / `Personnel` | **NOT RUN**. Not connected. |
| Schema migration | None proposed as required. |
| Pull request / merge | Not opened. Not merged. |

This document is the only file in the design commit. `git rev-parse HEAD^` on that commit is exactly `92915033ad5bf699eaaa616f8bfa21f594017a5e`. Every file and line citation below refers to that baseline.

The Last Active Admin invariant is unchanged: an active Admin is an `AppUser` with `IsActive == true` and a `UserRole` whose `Role.Name` is `Admin`. Supported operations that can leave zero active Admins remain `AssignRolesAsync`, `UpdateRolesAndDisplayNameAsync`, `SetActiveAsync(..., false)`, and `DeleteUserAsync`. This design adds coordination around those operations. It does not relax their recount, lock, or rejection rules.

---

## 1. Complete writer inventory

Production writes of `AppUser`, `UserRole`, and `Role` go through `AuthService`. `EmployeeService.HardDeleteAsync` is the only other production path that changes an `AppUser` column, and it does so only through `FK_AppUser_Employee` `ON DELETE SET NULL`. No production `ChangePasswordAsync` exists. Password changes for an existing user go through `ResetPasswordAsync`.

Catalog facts that every writer inherits:

| Fact | Citation |
| --- | --- |
| `AppUser` table and columns | `HR.Core/Data/Entities/AuthEntities.cs` 6–23; `HR/DB/DbScript.sql` 171–188 |
| `Role` table | `HR.Core/Data/Entities/AuthEntities.cs` 25–30; `HR/DB/DbScript.sql` 1383–1389 |
| `UserRole` table | `HR.Core/Data/Entities/AuthEntities.cs` 32–38; `HR/DB/DbScript.sql` 1567–1575 |
| Unique username | `HR.Core/Data/PersonnelDbContext.cs` 728; `HR/DB/DbScript.sql` 2299–2303 `UQ_AppUser_Username` |
| Unique role name | `HR.Core/Data/PersonnelDbContext.cs` 717; `HR/DB/DbScript.sql` 2644–2648 `UQ_Role_Name` |
| `UserRole` → `AppUser` cascade delete | `HR.Core/Data/PersonnelDbContext.cs` 736; `HR/DB/DbScript.sql` 3356–3358 |
| `AppUser.EmployeeId` set null on employee delete | `HR.Core/Data/PersonnelDbContext.cs` 729; `HR/DB/DbScript.sql` 2808–2810 |
| Snapshot isolation off | `HR/DB/DbScript.sql` 55 `ALLOW_SNAPSHOT_ISOLATION OFF` |
| Read-committed snapshot off | `HR/DB/DbScript.sql` 59 `READ_COMMITTED_SNAPSHOT OFF` |
| SQL Server configuration has no retry | `HR.Core/Data/PersonnelDbContext.cs` 17–25; `HR/Composition/AppComposition.cs` 28–31 |
| Script seed of one Admin and three roles | `HR/DB/DbScript.sql` 1595, 2197–2199, 2271 |

`HasUsersAsync` (`HR.Core/Services/Auth/AuthService.cs` 48) and `ListUsersAsync` (181–188) read `AppUser` and do not write.

`LoginPolicy.Evaluate` (`HR.Core/Services/Auth/LoginPolicy.cs` 18–45) decides lockout outcomes and does not touch the database.

### 1.1 DbContext lifetime used by every `AuthService` writer

| Construction | Citation | Lifetime |
| --- | --- | --- |
| Borrowed context | `AuthService` 30–41, 650–651 | Caller owns the context. `RunAsync` reuses it (627–648). |
| Owned fallback context | 32–35, 685–687 | Service creates `new PersonnelDbContext()` and disposes it. |
| Factory | 43–46, 627–647 | Fresh context per call, disposed after the call. |
| Production login UI | `HR/Pages/LoginWindow.xaml.cs` 13–16 | Factory. |
| Production user-admin UI | `HR/Pages/UsersPage.xaml.cs` 109, 132, 154, 175, 196, 240 | Factory per click. |
| Parameterless `AuthService()` | 30–35 | Owned SQL Server context through `OnConfiguring`. |

Borrowed-context writes park caller pending `Added` / `Modified` / `Deleted` entries before `SaveChangesAsync` and restore them afterwards (`ExecuteBorrowedContextWriteAsync` 374–397; `ExecuteAdminSensitiveMutationAsync` 338–368; `CallerPendingChanges` 517–542). Parking currently treats every pending entity the same, including the mutation target. Section 5 specifies the same-entity correction.

### 1.2 Writer table

| Writer | File / method / lines | Transaction today | Isolation today | DbContext | Lock participation today | Reads | Writes |
| --- | --- | --- | --- | --- | --- | --- | --- |
| `LoginAsync` | `AuthService.cs` 191–233; writes 209–221; `SaveChangesAsync` 215 and 221 | Implicit `SaveChanges` transaction only. No `BeginTransactionAsync`. | Provider default (`READ COMMITTED` on shipped SQL Server). | Factory in production; borrowed in tests. | None. No process gate. No `sp_getapplock`. | `Role.Name`, `Role.RoleId` via `EnsureRolesCoreAsync` 194 / 235–247; `AppUser` by `Username` plus `UserRole`/`Role` 196–198; lockout inputs `IsActive`, `FailedAttemptCount`, `LockoutEndUtc`, password columns. | `AppUser.FailedAttemptCount`, `LockoutEndUtc`; on success also `LastLoginAt`. May insert missing `Role` rows. |
| `AssignRolesAsync` | 167–179 → `ApplyRoleAssignmentAsync` 289–302 | `ExecuteAdminSensitiveMutationAsync` 338–368. Service begins a transaction unless the caller already owns one (348–351). | `Serializable` when the service owns the transaction (350). Joined caller isolation otherwise. | Factory in production. | Process `AdminMutationGate` 24, 340; SQL Server `HR.Auth.LastActiveAdmin` Exclusive / Transaction / 15 s (399–416). | Target `AppUser` + `UserRole` + `Role` 321–324; requested `Role` rows 304–314; other active Admins 329–332. | Delete and insert `UserRole` for the target (299–301). |
| `SetActiveAsync(..., false)` | 85–113; deactivation branch 104–113 | Same admin-sensitive helper. | Same as `AssignRolesAsync`. | Factory in production. Self-deactivation check 90 runs before the helper. | Same last-admin gate and applock. | Target `AppUser` + roles 321–324; other active Admins 329–332. | `AppUser.IsActive = false` (110). |
| `SetActiveAsync(..., true)` | 93–102 | Borrowed-write helper only. Implicit `SaveChanges` transaction. | Default. | Factory in production. | None. Intentionally outside the last-admin gate because reactivation cannot reduce the active-Admin count. | Target `AppUser` 317–319. | `AppUser.IsActive = true` (98). |
| `DeleteUserAsync` | 146–165 | Admin-sensitive helper. | `Serializable` when service-owned. | Factory in production. Self-delete check 151 runs first. | Last-admin gate and applock. | Target `AppUser` + roles; other active Admins. | `UserRole` rows of the target (160); `AppUser` row (161). Database cascade would also remove `UserRole` (`DbScript.sql` 3356–3358). |
| `UpdateRolesAndDisplayNameAsync` | 131–144 → `ApplyRoleAssignmentAsync` 289–302; `ApplyDisplayName` 283–287 | Admin-sensitive helper. One unit of work. | `Serializable` when service-owned. | Factory in production (`UsersPage.SaveChanges_Click` 144–163). | Last-admin gate and applock. | Same as `AssignRolesAsync`. | `UserRole` replace and `AppUser.DisplayName`. |
| `CreateInitialAdminAsync` | 53–61 → `CreateUserCoreAsync` 249–281 | Borrowed-write helper. Implicit `SaveChanges` transactions: one possible `EnsureRolesCoreAsync` save (245–246), then user insert save (278). Empty-table check 56–57 is outside a serializing transaction. | Default. | Factory in production (`LoginWindow` 60). | None. | `AppUser` existence 56; `Role` catalog; username uniqueness 257; optional `Employee` 260. | Insert `AppUser` (274) and `UserRole` Admin (275–276). May insert `Role`. |
| `CreateUserAsync` | 63–69 → `CreateUserCoreAsync` 249–281 | Borrowed-write helper. Same two implicit saves as initial admin. Username check 257 is check-then-insert. | Default. | Factory in production (`UsersPage.Create_Click` 128–142). | None. `UQ_AppUser_Username` is the uniqueness barrier. | `Role`; `AppUser.Username`; optional `Employee`. | Insert `AppUser` and `UserRole`. May insert `Role`. |
| `ResetPasswordAsync` | 71–83 | Borrowed-write helper. Implicit `SaveChanges`. | Default. | Factory in production (`UsersPage.Reset_Click` 165–183). | None. | Target `AppUser` 317–319. | `PasswordHash`, `PasswordSalt`, `Iterations` (`ApplyPassword` 659–665); `FailedAttemptCount = 0`; `LockoutEndUtc = null` (78–80). |
| `UpdateDisplayNameAsync` | 116–125 | Borrowed-write helper. Implicit `SaveChanges`. | Default. | Factory possible; production save uses the combined method instead (`UsersPage` 155). | None. | Target `AppUser`. | `AppUser.DisplayName`. |
| `EnsureRolesAsync` | 50–51 → `EnsureRolesCoreAsync` 235–247 | Borrowed-write helper. Implicit save if the catalog changed (245–246). | Default. | Tests and seed helpers. Production login calls the core method from `LoginAsync` 194. | None. `nextId = max(RoleId)+1` (238) races. | `Role.Name`, `Role.RoleId`. | Insert missing `Role` rows. Does not write `AppUser`. |
| UI bootstrap / login | `LoginWindow.xaml.cs` `PrepareAsync` 22–44; `SubmitButton_Click` 46–84 | Calls `HasUsersAsync`, `CreateInitialAdminAsync`, `LoginAsync`. | As those methods. | Factory `AuthService` 16. | As those methods. | `AppUser` existence. | As those methods. |
| UI user administration | `UsersPage.xaml.cs` `DeleteRow_Click` 96–119; `Create_Click` 128–142; `SaveChanges_Click` 144–163; `Reset_Click` 165–183; `ToggleActive_Click` 186–205 | One factory `AuthService` per click. | As the called method. | Factory. | As the called method. | `ListUsersAsync` on reload 236–245. | As the called method. |
| Employee hard delete | `HR.Core/Services/Data/EmployeeService.cs` `HardDeleteAsync` 502–596; `SaveChangesAsync` 594; factory scope `Enter` 913–921 | Service-owned default transaction 507, commit 595. | Default. | Factory creates a context per operation (918). | None of the auth locks. | Employee graph. | SQL Server sets `AppUser.EmployeeId` null. Roles and `IsActive` stay intact. |
| Script seed | `HR/DB/DbScript.sql` 1595, 2197–2199, 2271 | Script batch. | N/A. | N/A. | None. | N/A. | Inserts roles, one Admin `AppUser`, one `UserRole`. |

### 1.3 Test-only writers (not production)

| Site | Citation | Write |
| --- | --- | --- |
| Direct `IsActive = false` after create | `HR.Tests/LastAdminInvariantTests.cs` 446–450; `HR.Tests/LastAdminTrackerIsolationTests.cs` 453–457 | `AppUser.IsActive` on the borrowed test context. |
| Pending `Added` / `Modified` / `Deleted` `AppUser` | `LastAdminTrackerIsolationTests.cs` 342–372 | Tracker-only until the test later saves. |
| SQL auth flow | `HR.Tests/AuthFlowTests.cs` 29–62 | Calls production `AuthService` methods. Skipped unless SQL opt-in is set. **NOT RUN** here. |

### 1.4 Current admin-mutation lock order

`ExecuteAdminSensitiveMutationAsync` (`AuthService.cs` 338–368) and `AcquireSqlServerAdminMutationLockAsync` (399–416):

1. Process-wide `SemaphoreSlim(1,1)` `AdminMutationGate` (24, 340).
2. Park caller pending changes (342–343).
3. Begin `SERIALIZABLE` unless `CurrentTransaction` is already set (348–351).
4. SQL Server `sp_getapplock` resource `HR.Auth.LastActiveAdmin`, `@LockMode = Exclusive`, `@LockOwner = Transaction`, `@LockTimeout = 15000` (406–415).
5. Recount and write.
6. Commit if the service owns the transaction (354–355).
7. Restore parked caller changes (356).
8. Release the semaphore (366).

`@LockOwner = N'Transaction'` is valid only while a transaction is open. Login and the other non-gated writers currently have no explicit transaction, so they cannot take a transaction-owned applock without first beginning one.

---

## 2. Concrete recommended design

### 2.1 Goals

1. Keep the Last Active Admin invariant at least as strong as `92915033`.
2. Make Login and every administrative `AppUser` mutation coordinate across processes on one SQL Server database.
3. Stop lost updates on lockout, password, `IsActive`, `DisplayName`, and role rows.
4. Stop `CreateInitialAdminAsync` from inserting two first Admins.
5. Stop a later caller `SaveChangesAsync` from overwriting an admin mutation on the same tracked `AppUser`.
6. Avoid schema changes. `sp_getapplock` is a SQL Server built-in.
7. Keep production factory callers on service-owned transactions.

In-process `SemaphoreSlim` remains an optimization. It is not the cross-process guarantee.

### 2.2 Application-lock catalog

All auth applocks use:

- `@LockOwner = N'Transaction'`
- `@DbPrincipal = N'public'` (SQL Server default)
- Constant resource names, or `AppUserId` formatted as 32 hex digits (`N` format). Usernames never enter the resource string.
- Integer return code captured in T-SQL, same pattern as `AuthService.cs` 406–415.
- Success: `0` granted, `1` granted after wait.
- Failure: `-1` timeout, `-2` canceled, `-3` deadlock victim, `-999` parameter error. Any negative result throws a dedicated SQL error number, then maps to a stable domain message.

| Resource | Mode | Who takes it | Timeout | Purpose |
| --- | --- | --- | --- | --- |
| `HR.Auth.InitialAdmin` | Exclusive | `CreateInitialAdminAsync` only | 15000 ms | Serialize empty-table bootstrap across processes. |
| `HR.Auth.RoleCatalog` | Shared if the catalog is already complete; Exclusive if this transaction may insert `Role` | Login, create, initial admin, `EnsureRolesAsync`; Shared for admin mutations that read `Role` | 5000 ms login/ensure; 15000 ms admin | Serialize `RoleId = max+1` inserts without forcing every completed-catalog login through an exclusive catalog lock. |
| `HR.Auth.LastActiveAdmin` | Exclusive | `AssignRolesAsync`, `UpdateRolesAndDisplayNameAsync`, `SetActiveAsync(..., false)`, `DeleteUserAsync` | 15000 ms (unchanged) | Serialize recount-and-write of admin-reducing mutations. Keep the current resource name. |
| `HR.Auth.AppUserCreate` | Exclusive | `CreateUserAsync`, `CreateInitialAdminAsync` | 15000 ms | Serialize inserts so a `SERIALIZABLE` recount does not interleave with a new Admin insert, and so two creates queue instead of colliding only at commit. `UQ_AppUser_Username` remains the uniqueness barrier. |
| `HR.Auth.AppUser.{AppUserId:N}` | Exclusive | Every update or delete of an existing user, including `LoginAsync` | 5000 ms for login; 15000 ms for admin mutations | Serialize writers of one user row and its `UserRole` set. Two logins of different users proceed together. |

Shared mode is used only for `HR.Auth.RoleCatalog` reads. Every writer lock is Exclusive. A Shared login lock on the user row would still allow two lockout writers to lost-update `FailedAttemptCount`.

Do **not** put `LoginAsync` behind `HR.Auth.LastActiveAdmin`. Login cannot reduce the active-Admin count. Serializing every login behind admin maintenance would stall authentication for the 15-second admin wait.

### 2.3 Strict lock acquisition order

Acquire only the locks the operation needs, always in this numeric order. Never acquire a lower-numbered lock after a higher-numbered lock.

| Order | Resource | Notes |
| --- | --- | --- |
| 1 | `HR.Auth.InitialAdmin` | Initial admin only. |
| 2 | `HR.Auth.RoleCatalog` | Shared or Exclusive as in §2.2. Taken before last-admin and before any user-row lock. |
| 3 | `HR.Auth.LastActiveAdmin` | Admin-reducing mutations only. Login never takes this lock. |
| 4 | `HR.Auth.AppUserCreate` | Inserts only. |
| 5 | `HR.Auth.AppUser.{id}` | Updates and deletes of an existing user. Login takes this only after the username lookup returns an id. |
| 6 | Table and row locks from `SELECT` / `INSERT` / `UPDATE` / `DELETE` | Engine locks. Application code does not take these by name. |

Admin-reducing mutations that write a specific user take order 2 Shared, then 3, then 5, then DML.

Login takes order 2, then looks up the username, then order 5, then re-reads, then DML.

If a caller already holds a higher lock and then calls an auth mutation that needs a lower lock, the implementation must refuse the nested call with a domain error rather than invert the order. Production UI does not nest auth writes.

### 2.4 Transaction ownership and isolation

Every coordinated write begins an explicit transaction when the caller has none. Transaction-owned applocks require that.

| Caller state | Behavior |
| --- | --- |
| No active transaction | Service begins the isolation level in the table below, takes applocks, writes, commits. |
| Caller already owns a transaction | Service joins it. It does not begin, commit, roll back, or dispose the caller transaction. Applocks live until the caller completes the outer transaction. |

| Operation | Service-owned isolation | Why |
| --- | --- | --- |
| Admin-reducing mutations | `SERIALIZABLE` (keep current 350) | Defense in depth for the last-admin recount. Range locks still protect the active-Admin query if a future writer forgets an applock. SQLite offline tests continue to use serializable transactions. |
| `LoginAsync` | `READ COMMITTED` | After `HR.Auth.AppUser.{id}` Exclusive and a re-read, the user row has one writer. `SERIALIZABLE` on login would take range locks that collide with the last-admin recount and recreate the current deadlock class. |
| `ResetPasswordAsync`, `UpdateDisplayNameAsync`, `SetActiveAsync(..., true)` | `READ COMMITTED` | Same per-user Exclusive lock plus re-read. |
| `CreateUserAsync`, `CreateInitialAdminAsync`, `EnsureRolesAsync` | `READ COMMITTED` | Catalog / create / initial-admin applocks serialize the check-then-insert. Unique constraints remain. |
| Joined admin-reducing mutation | Caller's isolation | Document that a borrowed caller who opens a non-`SERIALIZABLE` transaction does not get the service-owned serializable recount. Production factory callers open no outer transaction. |

Shipped `Personnel` has `READ_COMMITTED_SNAPSHOT OFF` and `ALLOW_SNAPSHOT_ISOLATION OFF` (`DbScript.sql` 55, 59). Default reads take shared locks. This design does **not** require enabling RCSI or snapshot. Those settings would reduce reader/writer blocking, but they are database options outside this task, and `SERIALIZABLE` still takes range locks when RCSI is on. Do not switch last-admin mutations to snapshot isolation: snapshot does not take the range locks the recount currently uses as defense in depth, and write conflicts would surface as update conflicts rather than waits.

`LoginAsync` does **not** need `SERIALIZABLE`. It needs:

1. An explicit `READ COMMITTED` transaction.
2. Role-catalog coordination.
3. Username lookup.
4. Exclusive `HR.Auth.AppUser.{id}`.
5. Re-read of that row and its roles.
6. `LoginPolicy.Evaluate` on the re-read values.
7. Targeted update of `FailedAttemptCount`, `LockoutEndUtc`, and, on success, `LastLoginAt`.

Targeted update means the tracked entity marks only those three properties modified, or `ExecuteUpdateAsync` writes only those columns and then refreshes any tracked instance. A full-row overwrite of a stale login read must not clobber a concurrent `DisplayName`, `IsActive`, or password change. EF Core `SaveChanges` already updates modified properties only; the re-read under the per-user lock is what makes those modified values current.

`ExecuteUpdateAsync` is optional. If used on a borrowed context, the implementation must reload or refresh the tracked `AppUser` so the tracker does not keep pre-login lockout values.

### 2.5 Per-operation sequences

**LoginAsync**

1. Detect same-entity conflicts if the borrowed tracker already holds pending writes on the looked-up user (section 5). Username lookup may run first so the conflict check knows the id.
2. Begin `READ COMMITTED` if needed.
3. Coordinate `RoleCatalog`; insert missing roles only under Exclusive catalog lock after re-read.
4. Look up `AppUser` by trimmed username, including roles.
5. If no row, return invalid credentials. No user lock.
6. Take `HR.Auth.AppUser.{id}` Exclusive, 5000 ms.
7. Re-read the row and roles. If the row disappeared, return invalid credentials.
8. Evaluate `LoginPolicy` on the re-read values. Keep `LoginPolicy` unchanged.
9. Write only lockout / last-login columns when the current policy says to write (`AuthService.cs` 209–221).
10. Commit if the service owns the transaction.

**Admin-reducing mutation**

1. Same-entity conflict check (section 5). Fail before the process gate if the target has a conflicting pending change.
2. Keep `AdminMutationGate`.
3. Park unrelated pending changes; park same-entity non-conflicting changes.
4. Begin `SERIALIZABLE` if needed.
5. `RoleCatalog` Shared, then `LastActiveAdmin` Exclusive, then `AppUser.{id}` Exclusive.
6. Re-read the target under those locks. Recount other active Admins. Reject or write. Keep the current domain messages (13–15).
7. Commit if owned. Rebase-restore parked changes (section 5). Release the gate.

**SetActiveAsync(..., true), ResetPasswordAsync, UpdateDisplayNameAsync**

1. Conflict check, park, begin `READ COMMITTED` if needed.
2. `RoleCatalog` Shared only if the method reads roles; otherwise skip catalog.
3. `AppUser.{id}` Exclusive, re-read, write, commit, rebase-restore.

**CreateUserAsync**

1. Begin `READ COMMITTED` if needed.
2. `RoleCatalog` as required, then `AppUserCreate` Exclusive.
3. Re-check username. Insert user and roles. Unique constraint maps to the existing duplicate-username message.
4. Commit.

**CreateInitialAdminAsync** — section 6.

**EnsureRolesAsync**

1. Begin `READ COMMITTED` if needed.
2. Read catalog. If complete, return.
3. If incomplete, `RoleCatalog` Exclusive, re-read, insert missing, commit.
4. Map `UQ_Role_Name` or primary-key collisions to a retryable catalog error, then fail closed.

**Employee hard delete** stays unchanged in this proposal. Section 8 records the leftover `EmployeeId` writer.

### 2.6 Why this does not weaken Last Active Admin

- Admin-reducing mutations still recount after `AdminMutationGate` and after `HR.Auth.LastActiveAdmin`.
- They additionally re-read the target user under `HR.Auth.AppUser.{id}` so a concurrent login or password reset cannot change `IsActive` under the recount.
- Login, reset, rename, create, and reactivation still cannot clear the last Admin role or deactivate the last Admin through those APIs.
- Reactivation stays outside `LastActiveAdmin`. A recount that misses a concurrent reactivation can reject conservatively. It cannot observe two Admins and then commit a second demotion, because demotion still holds `LastActiveAdmin`.
- Direct SQL remains out of scope, as in earlier P0-6 reports.

### 2.7 Cross-process safety

`AdminMutationGate` is process-local (`AuthService.cs` 20–24). Two desktop processes share one database through `PersonnelConnection`. `sp_getapplock` is database-scoped: the same resource name on two connections to one database serializes those sessions. Transaction ownership releases the lock on commit, rollback, and deadlock-victim rollback. Session-owned locks are forbidden because pooled connections can leak them.

SQLite offline tests cannot prove this. Live two-process SQL Server execution remains **NOT RUN**.

A future second process or web host must use the applock catalog. It must not rely on `AdminMutationGate` alone.

---

## 3. Lock order and transaction diagrams

### 3.1 Global acquisition order

```text
1 InitialAdmin
    -> 2 RoleCatalog (Shared or Exclusive)
        -> 3 LastActiveAdmin
            -> 4 AppUserCreate
                -> 5 AppUser.{id}
                    -> 6 row/table DML locks
```

### 3.2 Login versus last-admin deactivation of the same user

```mermaid
sequenceDiagram
    participant L as LoginAsync
    participant A as SetActiveAsync(false)
    participant DB as SQL Server

    L->>DB: BEGIN READ COMMITTED
    L->>DB: RoleCatalog Shared
    L->>DB: SELECT AppUser by Username
    L->>DB: applock AppUser.{id} Exclusive
    A->>DB: BEGIN SERIALIZABLE
    A->>DB: RoleCatalog Shared
    A->>DB: applock LastActiveAdmin Exclusive
    A->>DB: wait AppUser.{id}
    L->>DB: re-read AppUser
    L->>DB: UPDATE lockout / LastLoginAt
    L->>DB: COMMIT (releases AppUser.{id})
    A->>DB: AppUser.{id} granted
    A->>DB: re-read, recount, UPDATE IsActive
    A->>DB: COMMIT
```

Login never waits on `LastActiveAdmin`. The admin mutation waits on the per-user lock. There is no cycle.

### 3.3 Two last-Admin demotions in two processes

```mermaid
sequenceDiagram
    participant P1 as Process 1 AssignRoles
    participant P2 as Process 2 SetActive false
    participant DB as SQL Server

    P1->>DB: LastActiveAdmin Exclusive
    P2->>DB: wait LastActiveAdmin
    P1->>DB: AppUser.{id1} Exclusive
    P1->>DB: recount, demote, COMMIT
    P2->>DB: LastActiveAdmin granted
    P2->>DB: AppUser.{id2} Exclusive
    P2->>DB: recount sees one Admin left, reject
    P2->>DB: ROLLBACK
```

`AdminMutationGate` does not participate across processes. `HR.Auth.LastActiveAdmin` does.

### 3.4 Transaction ownership

```text
Factory / no ambient transaction
  AuthService
    BEGIN isolation
      applocks (transaction-owned)
      write
    COMMIT or ROLLBACK
    locks released

Borrowed context, caller already began a transaction
  Caller BEGIN
    AuthService joins
      applocks (still transaction-owned)
      write
    AuthService returns; does not COMMIT
  Caller COMMIT or ROLLBACK
  locks released
```

---

## 4. Deadlock and blocking analysis

These interleavings are reasoned from the baseline code and SQL Server lock rules. They were **not** executed on SQL Server in this environment.

Notation: `X` exclusive applock, `S` shared applock, `R` row/range lock.

### 4.1 Current baseline hazards (still present at `92915033`)

**B1. Login updates the same row an admin mutation is writing.**  
Admin deactivation loads the target under `SERIALIZABLE` (`AuthService.cs` 106, 321–324) and holds update / range locks until commit. Concurrent `LoginAsync` reads that username (196–198) and updates lockout columns (209–221) with no applock. Login waits, or SQL Server chooses deadlock victim `1205`. The victim rolls back. Last-admin state stays intact if the victim does not commit. Availability suffers.

**B2. Login updates a different Admin that the recount scans.**  
`CountOtherActiveAdminsAsync` (329–332) scans active Admin rows under `SERIALIZABLE`. A concurrent login that writes `LastLoginAt` on another Admin can block or deadlock with that scan.

**B3. Reset password races login lockout.**  
`ResetPasswordAsync` 71–83 clears `FailedAttemptCount` and `LockoutEndUtc` with no gate. Concurrent login can write a stale failure count after the reset, or the reset can clear a lockout that login just stored. Last writer wins.

**B4. Reactivation races deactivation of the same user.**  
`SetActiveAsync(..., true)` 93–102 and `SetActiveAsync(..., false)` 104–113 can lost-update `IsActive`. Concurrent reactivation of a *different* Admin can make a last-admin recount conservative or, if reactivation commits first, allow a deactivation that still leaves one Admin.

**B5. Display-name or password write races delete of the same user.**  
`DeleteUserAsync` deletes `UserRole` then `AppUser` (160–161). A concurrent `UpdateDisplayNameAsync` or `ResetPasswordAsync` takes an `AppUser` row lock. If one session holds `UserRole` and waits `AppUser` while the other holds `AppUser` and waits `UserRole`, SQL Server can deadlock.

**B6. User creation races a serializable recount.**  
`CreateUserCoreAsync` inserts `AppUser` (274–278). Insert locks can block a recount scan. Two creates of the same username collide on `UQ_AppUser_Username`.

**B7. Role seed races itself.**  
Two `EnsureRolesCoreAsync` callers can both compute the same `nextId` (238) and insert. `UQ_Role_Name` or `PK_Role` fails one of them. Login currently surfaces that as a raw failure.

**B8. Two HR processes.**  
`AdminMutationGate` does not cross processes. Last-admin mutations already take `SERIALIZABLE` plus `HR.Auth.LastActiveAdmin`. Login and the non-gated writers take neither, so B1–B7 apply across processes.

**B9. Caller-owned non-serializable transaction.**  
A borrowed caller that joins a default transaction makes the admin mutation use that isolation (348–351). Production factory callers do not open an outer transaction.

### 4.2 After the recommended design

**D1. Login and deactivation of the same user.**  
Login holds `AppUser.{id}` X. Admin holds `LastActiveAdmin` X and waits on `AppUser.{id}`. Login does not request `LastActiveAdmin`. Admin proceeds after login commits. Blocking, no cycle.

```text
Login:  AppUser.{id} X  ----------------------+--> COMMIT
Admin:  LastActiveAdmin X --> wait AppUser.{id} +
```

**D2. Login of Admin B while Admin A is demoted.**  
Admin holds `LastActiveAdmin` X, `AppUser.{A}` X, and `SERIALIZABLE` range locks on the active-Admin scan. Login of B holds `AppUser.{B}` X and writes `LastLoginAt`. Login `READ COMMITTED` waits on the range/row lock. Login does not hold `LastActiveAdmin`. Admin does not need `AppUser.{B}` unless it writes B. No applock cycle. Residual engine blocking remains possible until the admin transaction commits. That wait is bounded by the admin transaction length, not by a 15-second login applock, unless the login write is waiting on a row the admin already updated.

**D3. Role catalog.**  
Login that finds a complete catalog takes `RoleCatalog` Shared and later `AppUser.{id}`. Admin takes `RoleCatalog` Shared, then `LastActiveAdmin`, then `AppUser.{id}`. Shared catalog locks are compatible. A seeder that needs Exclusive catalog waits for those Shared holders. No upgrade from Shared to Exclusive occurs inside one transaction.

**D4. Two creates of the same username.**  
Both take `AppUserCreate` X. The loser re-checks and throws the existing duplicate-username message. If a caller bypassed the applock, `UQ_AppUser_Username` still fails the second insert.

**D5. Create Admin concurrent with last-admin deactivation.**  
Create takes `AppUserCreate` X and inserts. Deactivation takes `LastActiveAdmin` X, then recounts. Order 3 before order 4 means deactivation does not take `AppUserCreate`. Create does not take `LastActiveAdmin`.  
If create commits first, recount sees the new Admin and may allow a deactivation that still leaves one Admin.  
If deactivation recounts first and sees one other Admin, it may proceed; create then inserts another Admin. At least one Admin remains.  
If deactivation is of the sole Admin, recount rejects regardless of a concurrent create that has not committed. Conservative rejection is allowed. Zero Admins is not allowed.

**D6. Reset password versus login of the same user.**  
Both take `AppUser.{id}` X. The second re-reads. Reset then login uses the new password hash. Login then reset clears lockout after the failed attempt. No lost update.

**D7. Delete versus display-name update.**  
Both take `AppUser.{id}` X before DML. Delete then removes `UserRole` and `AppUser`. The waiter re-reads, finds no row, and throws the existing "user not found" message. No `UserRole`/`AppUser` lock-order inversion between these two auth writers.

**D8. Deadlock victim after the design.**  
Engine deadlocks can still occur if a non-auth writer, or `HardDeleteAsync`, takes row locks in another order. Auth code retries a bounded number of times on `1205` and applock `-3`, then fails closed. Last-admin domain rejections are not retried.

### 4.3 Blocking versus deadlock

The design converts most login/admin collisions from deadlock cycles into waits on a single Exclusive applock or on a row lock held by the applock owner. Waits fail closed at the applock timeout. Login timeout is 5 seconds so a stuck admin transaction cannot freeze authentication for the full 15-second admin wait. Admin timeout stays 15 seconds.

---

## 5. Same-`AppUser` pending-change resolution

### 5.1 Defect at `92915033`

Tracker isolation parks **every** pending `Added`, `Modified`, and `Deleted` entry (`CallerPendingChanges.Park` 523–533; `TrackedEntrySnapshot.Park` 589–602). That includes the mutation target.

Reported sequence on a borrowed context:

1. Caller loads `AppUser` U and modifies one or more properties, or marks U `Deleted`, or stages `UserRole` changes for U.
2. Caller invokes an admin mutation for U.
3. Park reverts U to original values and `Unchanged`, so the mutation can load and write U.
4. Mutation `SaveChangesAsync` persists the admin write.
5. Restore puts the parked current values, original values, state, and modified flags back (`Restore` 604–623).
6. A later caller `SaveChangesAsync` writes the restored pending values.

If the caller modified a column the mutation wrote, step 6 overwrites the mutation. If the caller marked U `Deleted`, step 6 deletes the user after a successful rename, role change, or deactivation. Isolation tests at this baseline cover **unrelated** pending entities (`LastAdminTrackerIsolationTests.cs` 36–104), not this same-entity case. The tracker-isolation report already recorded the hole (`docs/p0/p0-6-tracker-isolation-003/IMPLEMENTATION-REPORT.md` remaining risks).

Parking a pending delete as `Unchanged` also makes the last-admin recount see the still-persisted row. That matches database state, because the delete is unsaved. The later caller save can still remove that Admin.

### 5.2 Mutation write sets

| Mutation | `AppUser` columns written | `UserRole` written | Row deleted |
| --- | --- | --- | --- |
| `LoginAsync` | `FailedAttemptCount`, `LockoutEndUtc`, `LastLoginAt` | No | No |
| `ResetPasswordAsync` | `PasswordHash`, `PasswordSalt`, `Iterations`, `FailedAttemptCount`, `LockoutEndUtc` | No | No |
| `SetActiveAsync` | `IsActive` | No | No |
| `UpdateDisplayNameAsync` | `DisplayName` | No | No |
| `AssignRolesAsync` | None | Replace target set | No |
| `UpdateRolesAndDisplayNameAsync` | `DisplayName` | Replace target set | No |
| `DeleteUserAsync` | Entire row | Target set | Yes |
| `CreateUserAsync` / `CreateInitialAdminAsync` | Insert new row | Insert | No |
| `EnsureRolesAsync` | None | None | No (`Role` only) |

### 5.3 Proposed rule: conflict-fail-closed, rebase the rest

Do not silently discard caller pending work. Do not restore a pending write that would undo the mutation.

**Conflict — reject before any mutation write, leave caller pending state untouched:**

1. Pending `Deleted` on the target `AppUser` or any of its `UserRole` rows, for every mutation of that user, including `DeleteUserAsync`.
2. Pending `Modified` on any `AppUser` column in that mutation's write set.
3. Pending `Added`, `Modified`, or `Deleted` `UserRole` for the target user when the mutation writes `UserRole` or deletes the user.
4. Pending `Added` `AppUser` whose `Username` equals the username `CreateUserAsync` / `CreateInitialAdminAsync` is inserting.
5. `DeleteUserAsync` plus **any** pending change on that user or its roles. Restoring `Modified` onto a deleted row is incoherent.

Throw a stable domain error, for example: `این کاربر روی همین زمینه تغییرات ذخیره‌نشده دارد. ابتدا ذخیره یا لغو کنید.`  
The borrowed tracker still holds the caller's pending values. The database is unchanged. If the caller owns a transaction, it stays open.

**Non-conflict — preserve:**

1. Unrelated pending entities: keep the current park / restore behavior.
2. Same target `AppUser`, pending `Modified` only on columns the mutation does **not** write.

**Rebase restore after a successful non-conflicting mutation:**

1. After mutation `SaveChangesAsync`, capture the target's post-mutation values. Those values match the database for service-owned commits; for a joined transaction they match the uncommitted mutation writes.
2. Restore unrelated parked entries as today.
3. For the target entity, set original values to the post-mutation values.
4. Re-apply only the caller's non-conflicting modified properties from the parked snapshot and mark only those properties modified.
5. Leave mutation-written properties at post-mutation values and unmodified.

A later caller `SaveChangesAsync` then writes the preserved caller columns and cannot revert `IsActive`, roles, password, or lockout fields the mutation wrote.

**Failure path:** keep the current pre-call `ChangeTrackerSnapshot` restore (`AuthService.cs` 481–511, 358–361). Caller pending work, including same-entity work, returns to the pre-call state. The mutation does not persist.

**Transaction ownership:** conflict detection runs before `BeginTransactionAsync`. A service-owned transaction is not started. A caller-owned transaction is not committed or rolled back by the conflict error.

**Factory contexts:** production `UsersPage` and `LoginWindow` create a fresh context per call, so they have no caller pending target. The rule protects the public borrowed-context constructor and tests.

### 5.4 Why the alternatives were rejected

| Alternative | Why it is not the proposal |
| --- | --- |
| Restore parked same-entity values unchanged | Later `SaveChangesAsync` overwrites the mutation. Current defect. |
| Drop same-entity pending work after the mutation | Silently discards caller changes. |
| Mutation loses; caller pending wins | Silently discards the admin mutation. |
| Mutation wins and silently drops overlapping caller properties | Silently discards pending changes. |
| Always reject any pending change on the target, even non-overlapping columns | Safe, but stricter than required. The rebase path preserves non-conflicting caller work. |

### 5.5 Behavioral test scenarios

Offline SQLite borrowed-context tests, same style as `LastAdminTrackerIsolationTests`. No SQL Server required for these tracker cases.

| Id | Setup | Action | Expected |
| --- | --- | --- | --- |
| P1 | Caller modifies target `DisplayName`. | `AssignRolesAsync` on that user | Roles persist. Tracker still has caller `DisplayName` modified. Later caller save writes the name and does **not** revert roles. |
| P2 | Caller modifies target `DisplayName`. | `UpdateDisplayNameAsync` on that user | Conflict error. Database name unchanged. Tracker still has caller name. |
| P3 | Caller modifies target `IsActive` to true. | `SetActiveAsync(..., false)` | Conflict error. User stays at persisted active state. Caller pending `IsActive` remains. |
| P4 | Caller modifies target `FailedAttemptCount`. | `ResetPasswordAsync` | Conflict error. Password hash unchanged. |
| P5 | Caller modifies target `LastLoginAt`. | `LoginAsync` success | Conflict error. `LastLoginAt` in database unchanged. |
| P6 | Caller modifies target `DisplayName` only. | `LoginAsync` success | Login persists lockout/last-login. Later caller save writes `DisplayName` and does not revert `LastLoginAt`. |
| P7 | Caller marks target `Deleted`. | `UpdateDisplayNameAsync` | Conflict error. User still exists. Tracker still `Deleted`. |
| P8 | Caller marks target `Deleted`. | `DeleteUserAsync` | Conflict error. User still exists until the caller saves or discards. Last-admin recount is not asked to treat an unsaved delete as committed. |
| P9 | Caller stages `UserRole` delete for the target. | `AssignRolesAsync` | Conflict error. Persisted roles unchanged. |
| P10 | Caller pending `Modified` on a **different** user. | Any admin mutation | Existing unrelated-isolation tests still pass. |
| P11 | Same-entity non-conflict, mutation `SaveChanges` fails. | `AssignRolesAsync` | Pre-call snapshot restored. Caller `DisplayName` still pending. Roles unchanged in database. |
| P12 | Same-entity conflict, caller owns a transaction. | `SetActiveAsync(..., false)` | Error. Caller transaction still open. No mutation write. |
| P13 | Same-entity non-conflict, caller owns a transaction. | `AssignRolesAsync` | Mutation visible in the open transaction. Caller `DisplayName` still pending. Service does not commit. |
| P14 | Caller pending `Added` user with the same username. | `CreateUserAsync` | Conflict error. No second insert from the mutation. Caller `Added` remains. |
| P15 | After P1, caller discards the pending name. | `SaveChangesAsync` after discard | Database keeps mutation roles and original display name. |

Each success case asserts database state from a second context and tracker state on the borrowed context.

---

## 6. Initial-admin race resolution

### 6.1 Defect

`CreateInitialAdminAsync` (`AuthService.cs` 53–61) checks `AppUsers.AnyAsync()` and then inserts. Two in-process callers, or two processes, can both observe an empty table and both insert. Different usernames succeed twice because `UQ_AppUser_Username` does not enforce "at most one bootstrap." The same username fails one insert and leaves one Admin. The empty-table check is also outside an explicit transaction.

This race can create two Admins. It cannot remove the last Admin. `LoginWindow.PrepareAsync` (`LoginWindow.xaml.cs` 26) uses a separate `HasUsersAsync` read to choose bootstrap UI; that read is advisory. The write path must re-check under the lock.

In-process `AdminMutationGate` does not cover this method today, and a process semaphore would still fail across processes.

### 6.2 Proposed invariant

**At most one successful `CreateInitialAdminAsync` can insert into an empty `AppUser` table. A second caller observes a non-empty table and throws the existing message** (`AuthService.cs` 57): `کاربری از قبل وجود دارد. مدیر اولیه فقط وقتی ساخته می‌شود که جدول کاربران خالی باشد.`

No schema change is required. A filtered unique index or a bootstrap singleton table would also work and is avoidable.

### 6.3 Sequence

1. Begin `READ COMMITTED` if the caller has no transaction.
2. `HR.Auth.InitialAdmin` Exclusive, 15000 ms.
3. `RoleCatalog` Exclusive if roles may be inserted; otherwise Shared or skip if complete, following §2.5.
4. `HR.Auth.AppUserCreate` Exclusive.
5. Re-read `AppUsers.AnyAsync()`. If any row exists, throw the existing message and roll back the service-owned transaction.
6. Insert the Admin `AppUser` and Admin `UserRole` through `CreateUserCoreAsync`.
7. Commit if the service owns the transaction. Applocks release.

The empty-table re-check **must** run after `InitialAdmin` is held. The first check in `LoginWindow` is not sufficient.

SQLite offline tests take no SQL applock (`IsSqlServer()` guard, 401–402). For those tests, keep a process-wide bootstrap gate analogous to `AdminMutationGate`, and still run the empty-table check inside the explicit transaction. Cross-process SQLite is not a production topology.

### 6.4 Failure behavior

| Failure | Result |
| --- | --- |
| Applock timeout / cancel / deadlock victim | Domain lock error. No insert. |
| Table no longer empty | Existing "users already exist" error. No insert. |
| Duplicate username | Existing duplicate-username error. |
| `SaveChanges` or commit failure | Rollback. Tracker restore on borrowed context. |
| Two processes, empty table | One winner inserts. Loser waits on `InitialAdmin`, re-reads, throws. |

### 6.5 Behavioral tests

| Id | Case | Expected |
| --- | --- | --- |
| A1 | Two concurrent `CreateInitialAdminAsync` calls, different usernames, empty SQLite file, two contexts | Exactly one success. One "users already exist" failure. One `AppUser`. One Admin. |
| A2 | Same as A1, same username | Exactly one success. One failure (exists or duplicate). One Admin. |
| A3 | `CreateInitialAdminAsync` after a user already exists | Existing error. Count unchanged. |
| A4 | Isolated SQL Server, two processes, empty disposable catalog, **NOT RUN** until authorized | Same as A1. |
| A5 | Applock timeout while another session holds `InitialAdmin`, SQL Server **NOT RUN** | Lock domain error. Table still empty or unchanged. |

---

## 7. Retry, failure behavior, and `EnableRetryOnFailure`

Current SQL Server configuration does not call `EnableRetryOnFailure` (`PersonnelDbContext.cs` 17–25; `AppComposition.cs` 28–31). User-initiated transactions therefore remain legal.

Recommended mapping, extending the current I-3 split (`AuthService.cs` 16–17, 433–447):

| Condition | Domain result | Retry? |
| --- | --- | --- |
| Applock timeout `-1` or SQL `50001` / future per-resource lock error numbers | Stable lock-failed message for that operation class. Last-admin text stays `LastActiveAdminLockFailedMessage`. Login gets its own retry text so UI does not claim an admin-lock failure. | Bounded retry, then fail closed. |
| Applock `-3` or SQL `1205` deadlock victim | Same retryable lock/transient message. Preserve inner exception. | Bounded retry with jitter. |
| Applock `-2` or `OperationCanceledException` | Rethrow cancel, matching 418–420. | No. |
| Last-admin domain rejection | Existing demotion / deactivation / deletion messages. | No. |
| Same-entity conflict | New conflict message. | No. |
| Initial-admin table not empty | Existing message 57. | No. |
| Unrelated SQL failure | Existing `AdminMutationSqlFailedMessage` for admin mutations; equivalent generic failure for login. Hide SQL text from the UI. | No, unless the execution strategy classifies it as transient **and** retry is enabled later. |
| Success then commit | Durable. | Never retry after successful commit. |

If `EnableRetryOnFailure` is enabled later, every `BeginTransactionAsync` path, including login after this design, must run inside `Database.CreateExecutionStrategy().ExecuteAsync`. Otherwise EF Core rejects the user transaction. Do not enable retry in the same change that first adds login transactions unless that wrapping is included.

`AdminMutationGate.WaitAsync` currently has no timeout (`AuthService.cs` 340). Keep that for the first implementation, or add a wait timeout that fails closed with the lock message. Document the choice in the implementation report. Applock timeouts remain the cross-process bound.

---

## 8. Implementation steps and behavioral test plan

Implementation is a later task. This design commit changes no source.

### 8.1 Implementation steps

1. Add a single applock helper that accepts resource, mode, and timeout, captures `@lockResult`, and throws a classified failure. Keep the current last-admin batch behavior for `HR.Auth.LastActiveAdmin`.
2. Add explicit transactions to every `AppUser` / `Role` writer listed in §1.2 that currently relies on implicit `SaveChanges`.
3. Apply the lock order in §2.3 to each writer sequence in §2.5.
4. Change `LoginAsync` to re-read after the per-user lock and to write only lockout / last-login columns.
5. Implement same-entity conflict detection and rebase restore (§5) on both `ExecuteBorrowedContextWriteAsync` and `ExecuteAdminSensitiveMutationAsync`.
6. Implement `CreateInitialAdminAsync` locking and re-check (§6). Add an in-process bootstrap gate for SQLite tests.
7. Extend error mapping (§7). Keep last-admin messages unchanged.
8. Do not enable `EnableRetryOnFailure` until execution-strategy wrapping exists.
9. Do not change schema, Recovery, P0-2, or employee hard-delete in the first auth-locking implementation. Record `HardDeleteAsync` as a follow-up if `EmployeeId` writers must join the per-user lock.
10. Update source-order tests so they assert the new lock order without treating source strings as a substitute for behavioral tests.

### 8.2 Offline behavioral tests (SQLite)

Keep using `OfflineAuthDbContext`. These tests prove process gates, tracker rules, and last-admin recount. They do not prove `sp_getapplock`.

- Existing last-admin, lock-mapping, and unrelated tracker-isolation tests stay green.
- Same-entity scenarios P1–P15.
- Initial-admin scenarios A1–A3.
- Concurrent login is not fully provable on SQLite across processes; still add two-context login versus reset of the same user and assert the final password and lockout fields match one serial order.
- Reactivation concurrent with last-admin deactivation still never leaves zero active Admins.

### 8.3 Isolated SQL Server tests — **NOT RUN** in this task

Use a disposable catalog, never `Personnel`. Required before treating the implementation as production-ready:

1. Two processes demote or deactivate the last two Admins. Exactly one succeeds. One active Admin remains.
2. Login concurrent with deactivation of the same user. Final `IsActive` and lockout fields match a serial order. No lost last-admin.
3. Login concurrent with last-admin recount of a different Admin. Record wait versus deadlock. Invariant holds.
4. Reset password concurrent with login lockout. No lost update.
5. Applock timeout on `LastActiveAdmin` and on `AppUser.{id}`.
6. Deadlock victim retry, then fail closed.
7. Two processes call `CreateInitialAdminAsync` on an empty table.
8. Rollback leaves lockout fields and roles unchanged.
9. Live `sp_getapplock` grant, wait, timeout, and release on commit and rollback.

SQL opt-in remains off until that environment is authorized.

### 8.4 What this design commit did not run

- SQL Server, LocalDB, `Personnel`
- Live applocks
- Two OS processes
- WPF `LoginWindow` / `UsersPage`
- `dotnet test` (docs-only change; no source or test edits)

---

## 9. Explicitly unresolved risks

1. **SQL Server runtime is unproven.** Cross-process applocks, login-versus-admin waits, and initial-admin races remain **NOT RUN**.
2. **This document is unimplemented.** Baseline `92915033` still has the writer gaps in §1 and §4.1.
3. **`EmployeeService.HardDeleteAsync`** (`EmployeeService.cs` 502–596) still sets `AppUser.EmployeeId` null through the FK without auth applocks. It cannot change roles or `IsActive`. It can still block or deadlock with an auth writer of that row.
4. **Direct SQL** can still remove the last active Admin or insert extra users.
5. **Caller-owned non-`SERIALIZABLE` transactions** still weaken the service-owned serializable recount when a borrowed admin mutation joins them.
6. **`EnableRetryOnFailure` remains off.** Enabling it later without an execution strategy would break user-initiated transactions.
7. **C# ordinal `Admin` matching versus SQL collation** can still diverge on non-canonical `Role.Name` values (deferred D-3 in earlier reviews).
8. **`AdminMutationGate` wait has no timeout** at baseline.
9. **Session roles are not refreshed** after a successful self-demotion when another Admin remains (deferred D-7).
10. **`LastPersonnel.sql`** is named by `LoginWindow.xaml.cs` 30 and `README.md`, but this repository tree contains `HR/DB/DbScript.sql`. Catalog settings cited here come from `DbScript.sql`.
11. **WPF interactive runtime** was not executed.
12. **Manual `Role` rename or delete** remains outside the application.

None of these unresolved items is a reason to weaken the Last Active Admin recount, the last-admin applock, or the fail-closed rejection messages.
