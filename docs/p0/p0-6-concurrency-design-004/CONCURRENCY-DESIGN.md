# P0-6 shared user-concurrency deep design

| Field | Value |
| --- | --- |
| Task | `TASK-MASTER-P0-6-SHARED-USER-CONCURRENCY-DESIGN-004` plus deep-design sprint |
| Repository | `https://github.com/shadowbootloader/HR` |
| Branch | `p0/p0-6-concurrency-design-004` |
| Exact baseline | `92915033ad5bf699eaaa616f8bfa21f594017a5e` |
| Baseline parent (verified) | `3c44a1aba4414793f6623710e841646145e1232f` |
| Prior design commit | `1dab08cf7903896947a8060af6e2c5193e2ae3f0` |
| Scope | Architecture investigation and implementation-ready proposal only |
| Source / tests | **Not modified** |
| SQL Server / LocalDB / `Personnel` | **NOT RUN**. Not connected. |
| Schema migration | None required by the recommended design. |
| Pull request / merge | Not opened. Not merged. |

Every file and line citation below refers to baseline `92915033ad5bf699eaaa616f8bfa21f594017a5e`.

The Last Active Admin invariant is unchanged: an active Admin is an `AppUser` with `IsActive == true` and a `UserRole` whose `Role.Name` is `Admin` (`HR.Core/Services/Auth/AuthService.cs` 326–332; `HR.Core/Services/Auth/AppRoles.cs` 5–6). Supported operations that can leave zero active Admins remain `AssignRolesAsync`, `UpdateRolesAndDisplayNameAsync`, `SetActiveAsync(..., false)`, and `DeleteUserAsync`. This design adds coordination around those operations. It does not relax their recount, lock, or rejection rules.

---

## 0. Recommended architectural decision

**Adopt a hierarchical, transaction-owned SQL Server `sp_getapplock` catalog, plus scoped explicit transactions, plus a per-user exclusive lock for every existing-row `AppUser` writer, including `LoginAsync`.**

Keep the current last-admin exclusive resource `HR.Auth.LastActiveAdmin` and keep `SERIALIZABLE` on admin-reducing mutations. Add narrower locks for bootstrap, role-catalog seed, user insert, and per-user row writes. Login takes the per-user lock and **does not** take `HR.Auth.LastActiveAdmin`. Same-entity borrowed-context pending changes fail closed on overlap and rebase non-conflicting caller properties. `CreateInitialAdminAsync` takes `HR.Auth.InitialAdmin` and re-checks emptiness under that lock.

This decision is the only option among the compared alternatives that simultaneously:

1. Serializes last-admin recount-and-write across processes.
2. Serializes login lockout writes with admin mutations of the same user.
3. Avoids forcing every login through a global auth lock.
4. Avoids a schema change.
5. Keeps the Last Active Admin invariant at least as strong as the baseline.

Section 8 compares the rejected alternatives and their tradeoffs.

---

## 1. Full writer inventory

Production writes of `AppUser`, `UserRole`, and `Role` go through `AuthService`. `EmployeeService.HardDeleteAsync` is the only other production path that changes an `AppUser` column, and it does so only through `FK_AppUser_Employee` `ON DELETE SET NULL`. No production `ChangePasswordAsync` exists. Password changes for an existing user go through `ResetPasswordAsync`.

### 1.1 Catalog facts every writer inherits

| Fact | Citation |
| --- | --- |
| `AppUser` columns | `HR.Core/Data/Entities/AuthEntities.cs` 6–23; `HR/DB/DbScript.sql` 171–188 |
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
| No `rowversion` / concurrency token on `AppUser` | `AuthEntities.cs` 6–23; `PersonnelDbContext.cs` 720–730 |

`HasUsersAsync` (`AuthService.cs` 48) and `ListUsersAsync` (181–188) read `AppUser` and do not write.

`LoginPolicy.Evaluate` (`HR.Core/Services/Auth/LoginPolicy.cs` 18–45) decides lockout outcomes and does not touch the database.

### 1.2 DbContext lifetime

| Construction | Citation | Lifetime |
| --- | --- | --- |
| Borrowed context | `AuthService` 30–41, 650–651 | Caller owns the context. `RunAsync` reuses it (627–648). |
| Owned fallback context | 32–35, 685–687 | Service creates `new PersonnelDbContext()` and disposes it. |
| Factory | 43–46, 627–647 | Fresh context per call, disposed after the call. |
| Production login UI | `HR/Pages/LoginWindow.xaml.cs` 13–16 | Factory. |
| Production user-admin UI | `HR/Pages/UsersPage.xaml.cs` 109, 132, 154, 175, 196, 240 | Factory per click. |
| Parameterless `AuthService()` | 30–35 | Owned SQL Server context through `OnConfiguring`. |

Borrowed-context writes park caller pending `Added` / `Modified` / `Deleted` entries before `SaveChangesAsync` and restore them afterwards (`ExecuteBorrowedContextWriteAsync` 374–397; `ExecuteAdminSensitiveMutationAsync` 338–368; `CallerPendingChanges` 517–542). Parking currently treats every pending entity the same, including the mutation target. Section 6 specifies the same-entity correction.

### 1.3 Writer table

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

### 1.4 Test-only writers (not production)

| Site | Citation | Write |
| --- | --- | --- |
| Direct `IsActive = false` after create | `HR.Tests/LastAdminInvariantTests.cs` 446–450; `HR.Tests/LastAdminTrackerIsolationTests.cs` 453–457 | `AppUser.IsActive` on the borrowed test context. |
| Pending `Added` / `Modified` / `Deleted` `AppUser` | `LastAdminTrackerIsolationTests.cs` 342–372 | Tracker-only until the test later saves. |
| SQL auth flow | `HR.Tests/AuthFlowTests.cs` 29–62 | Calls production `AuthService` methods. Skipped unless SQL opt-in is set. **NOT RUN** here. |

### 1.5 Current admin-mutation lock order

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

## 2. Deep-dive: Login versus admin mutations

### 2.1 `LoginAsync` at baseline

`LoginAsync` (`AuthService.cs` 191–233) runs through `ExecuteBorrowedContextWriteAsync`. It:

1. Seeds missing roles (`EnsureRolesCoreAsync` 194, 235–247).
2. Loads the user by trimmed username, including roles (196–198).
3. Verifies the password and calls `LoginPolicy.Evaluate` (200–207).
4. Writes `FailedAttemptCount` and `LockoutEndUtc`, and on success `LastLoginAt` (209–221).
5. Returns a localized outcome message (224–232).

`LoginPolicy` treats a currently locked account as `Locked` even if the password is correct (`LoginPolicy.cs` 29–30). Inactive users return `Inactive` and clear the lockout end in the decision (`LoginPolicy.cs` 32–33); the writer then stores that decision when the outcome is not `Locked` (`AuthService.cs` 209–216). The fifth failure locks for 15 minutes (`LoginPolicy.cs` 15–16, 36–39).

Login cannot change `IsActive` or roles. It can still:

- Lost-update lockout counters if two logins of the same user both read `FailedAttemptCount = 3` and both write `4`.
- Authenticate a user that an overlapping deactivation is about to mark inactive, if login evaluated `IsActive` before the deactivation committed and then wrote `LastLoginAt` afterwards.
- Block or deadlock with a `SERIALIZABLE` admin mutation that holds range locks on the same `AppUser` row.

### 2.2 `AssignRolesAsync` at baseline

`AssignRolesAsync` (167–179) requires Admin, then enters `ExecuteAdminSensitiveMutationAsync`. Inside the serializable transaction and last-admin applock it loads the target with roles (321–324), resolves the requested role set (304–314), and, if the user is an active Admin whose new set omits `Admin`, counts other active Admins (292–296, 329–332). A zero count throws `LastActiveAdminDemotionMessage` (13, 296). Otherwise it replaces `UserRole` rows (299–301) and saves (176).

`UpdateRolesAndDisplayNameAsync` (131–144) is the same last-admin path plus `DisplayName`. Production `UsersPage.SaveChanges_Click` uses only the combined method (144–163).

### 2.3 `SetActiveAsync` at baseline

Self-deactivation is rejected before any database work (90–91). Reactivation (93–102) writes `IsActive = true` with no last-admin gate. Deactivation (104–113) uses the admin-sensitive helper, recounts other active Admins when the target is an active Admin, throws `LastActiveAdminDeactivationMessage` (14, 108) when that count is zero, otherwise writes `IsActive = false`.

### 2.4 Interaction of `LoginAsync` with `AssignRolesAsync`

These two writers touch different columns of a possibly overlapping row set:

| Concern | Login | AssignRoles |
| --- | --- | --- |
| `AppUser` lockout / last-login columns | Writes | Does not write |
| `UserRole` | Reads to build `CurrentUser` on success (668–682) | Replaces |
| Last-admin recount | Does not run | Runs under `LastActiveAdmin` |
| Isolation / applock today | Default, none | `SERIALIZABLE` + `LastActiveAdmin` |

Hazardous interleavings at baseline:

1. **Same user, demotion then login.** Admin demotes user U from Admin to Viewer and commits. Login of U that already loaded roles can still return `CurrentUser` with the old Admin role if it read before the demotion committed. Session roles are a snapshot (`AuthSession.SignIn`, `LoginWindow.xaml.cs` 73). That is a stale-session issue (deferred D-7), not a last-admin bypass, provided the demotion itself was legal.
2. **Same user, login write versus role replace.** Login updates `AppUser` lockout columns. Role assignment deletes and inserts `UserRole` and, under `SERIALIZABLE`, holds locks on the target `AppUser` because `RequireUserWithRolesAsync` loaded that row. Login `UPDATE` waits or deadlocks.
3. **Different users, last-two-Admin demotion versus login of the other Admin.** Recount scans active Admin `AppUser`/`UserRole` rows. Login of the remaining Admin writes `LastLoginAt` on a scanned row. Blocking or `1205` is possible. The invariant holds if the victim rolls back.

Proposed coordination: login takes `HR.Auth.AppUser.{U}` Exclusive, re-reads, then writes only lockout columns. Role assignment takes `LastActiveAdmin`, then `AppUser.{U}`, re-reads, recounts, then replaces roles. Login of a different user can proceed in parallel with role assignment except for residual `SERIALIZABLE` range-lock waits on the recount scan.

### 2.5 Interaction of `LoginAsync` with `SetActiveAsync`

Deactivation writes `IsActive`. Login reads `IsActive` and refuses inactive users (`LoginPolicy.cs` 32–33).

Hazardous interleavings at baseline:

1. Login reads `IsActive = true`, deactivation commits `IsActive = false`, login then writes `LastLoginAt` and returns Success. The session is created for a now-inactive account. Subsequent requests still depend on `AuthSession` rather than a fresh `IsActive` check. This is an authentication-freshness hazard. It does not by itself delete the last Admin, but it can admit a user the administrator just disabled.
2. Login of the last Admin concurrent with deactivation of that Admin: deactivation is rejected by the last-admin rule if it is the sole active Admin. Login can still block on the `SERIALIZABLE` row lock.
3. Reactivation (`SetActiveAsync(..., true)`) has no applock. Login can read `IsActive = false`, reactivation commits true, login returns Inactive from the stale read. Fail-closed for that attempt; the next login succeeds.

Proposed coordination: both login and both `SetActiveAsync` branches take `HR.Auth.AppUser.{id}` Exclusive and re-read. If deactivation commits first, login re-reads `IsActive = false` and returns Inactive. If login commits first, deactivation waits, then recounts and writes. Reactivation uses the same per-user lock so login cannot evaluate a stale active flag after the lock is granted.

### 2.6 Last-Admin deletion and deactivation

**Deactivation** (`SetActiveAsync(..., false)`, 104–113):

- Guard: current session cannot deactivate itself (90–91).
- Inside last-admin helper: load user with roles; if active Admin and `CountOtherActiveAdminsAsync == 0`, throw `LastActiveAdminDeactivationMessage`.
- Write `IsActive = false`. Inactive Admins do not satisfy the invariant, so deactivation of the last active Admin is equivalent to removing that Admin from the active set.

**Deletion** (`DeleteUserAsync`, 146–165):

- Guard: current session cannot delete itself (151–152).
- Inside last-admin helper: if the target is an active Admin and no other active Admin exists, throw `LastActiveAdminDeletionMessage` (15, 158).
- Remove `UserRole` rows then the `AppUser` (160–161). Cascade delete on `FK_UserRole_User` (`DbScript.sql` 3356–3358) is a second barrier if application code omitted the `UserRole` delete.

**Two-Admin races the baseline already serializes for last-admin mutations:**

- Process 1 demotes Admin A, Process 2 deactivates Admin B, only two active Admins exist. Both take `HR.Auth.LastActiveAdmin`. The winner commits. The loser recounts, sees one remaining Admin, and rejects if its target is that remaining Admin. Offline SQLite tests cover the in-process form (`LastAdminInvariantTests.cs` concurrent demotion / deactivation). Cross-process SQL Server remains **NOT RUN**.

**What baseline last-admin locking does not cover:**

- Login, reset, rename, create, and reactivation do not take `LastActiveAdmin`. They cannot reduce the active-Admin count through those APIs. They can still block or deadlock the last-admin transaction.
- A borrowed caller who joins a non-`SERIALIZABLE` transaction makes the recount use that isolation (348–351).
- A later caller `SaveChangesAsync` can persist a parked pending delete of an Admin after a successful unrelated mutation (section 6).

Proposed rule: last-admin deletion and deactivation keep `AdminMutationGate`, `SERIALIZABLE`, and `HR.Auth.LastActiveAdmin`, then additionally take `HR.Auth.AppUser.{id}` and re-read the target before the recount. Login of that user waits on the per-user lock and cannot evaluate `IsActive` or roles from a torn snapshot.

---

## 3. Deep-dive: `SERIALIZABLE` and `sp_getapplock`

### 3.1 Shipped isolation

`HR/DB/DbScript.sql` 55 and 59 disable snapshot isolation and read-committed snapshot. Default `READ COMMITTED` therefore uses locking reads. A login `SELECT` takes shared locks; a login `UPDATE` takes exclusive row locks. A `SERIALIZABLE` last-admin recount takes range locks that last until commit.

### 3.2 Why admin-reducing mutations use `SERIALIZABLE` today

`READ COMMITTED` without a serializer would let two sessions both count two active Admins and both commit a demotion. Baseline protection is the combination of:

1. Process `AdminMutationGate` (in-process only).
2. `IsolationLevel.Serializable` (350).
3. Transaction-owned exclusive `sp_getapplock` on `HR.Auth.LastActiveAdmin` (406–415).

`SERIALIZABLE` is defense in depth. The applock is the cross-process queue. SQLite offline tests rely on the semaphore plus serializable transactions because `IsSqlServer()` skips the applock (401–402).

### 3.3 `sp_getapplock` contract used by this design

SQL Server `sp_getapplock` is database-scoped. Two connections to one database that request the same `@Resource` coordinate. Return codes:

| Code | Meaning | Design treatment |
| --- | --- | --- |
| `0` | Granted immediately | Success |
| `1` | Granted after wait | Success |
| `-1` | Timeout | Fail closed, retryable lock error |
| `-2` | Canceled | Rethrow cancel |
| `-3` | Chosen as deadlock victim | Retryable transient |
| `-999` | Parameter or other error | Fail closed, non-retry or classified SQL failure |

Baseline capture pattern (`AuthService.cs` 406–415): declare `@lockResult`, `EXEC @lockResult = sp_getapplock ...`, `IF @lockResult < 0 THROW 50001`. Keep that pattern. Add distinct `THROW` numbers per resource class so mapping can distinguish last-admin lock failure from login lock failure without exposing SQL text.

`@LockOwner = N'Transaction'` releases the lock on commit, rollback, and deadlock-victim rollback. Session ownership is forbidden: pooled connections can return a session lock to the pool.

`@LockMode = N'Exclusive'` is required for every writer lock. `Shared` is used only for `HR.Auth.RoleCatalog` reads.

### 3.4 Why login does not need `SERIALIZABLE`

After `HR.Auth.AppUser.{id}` Exclusive is held, one auth writer owns that row. Login then re-reads and writes lockout columns under `READ COMMITTED`. Putting login in `SERIALIZABLE` would take range locks on `AppUser` and `UserRole` that collide with the last-admin recount and recreate the current deadlock class. Login cannot reduce the active-Admin count, so it does not need the last-admin range locks.

### 3.5 SNAPSHOT / RCSI

Enabling RCSI would make default reads non-locking and reduce some blocking. It would not replace applocks: two `READ COMMITTED` writers can still lost-update lockout counters, and last-admin recount still needs a serializer. `SERIALIZABLE` continues to take range locks when RCSI is on. Snapshot isolation for last-admin mutations would drop those range locks and surface write conflicts instead of waits. This design does not require enabling RCSI or snapshot, and it does not move last-admin mutations to snapshot.

### 3.6 Transaction ownership

| Caller state | Behavior |
| --- | --- |
| No active transaction | Service begins the isolation in §4.4, takes applocks, writes, commits. |
| Caller already owns a transaction | Service joins it (348–351). It does not begin, commit, roll back, or dispose the caller transaction. Applocks live until the caller completes the outer transaction. |

A long caller transaction extends applock hold time. Production factory callers open no outer transaction.

---

## 4. Recommended lock catalog, order, transactions, and writer sequences

### 4.1 Goals

1. Keep the Last Active Admin invariant at least as strong as `92915033`.
2. Coordinate Login and every administrative `AppUser` mutation across processes on one SQL Server database.
3. Stop lost updates on lockout, password, `IsActive`, `DisplayName`, and role rows.
4. Stop `CreateInitialAdminAsync` from inserting two first Admins.
5. Stop a later caller `SaveChangesAsync` from overwriting an admin mutation on the same tracked `AppUser`.
6. Avoid schema changes. `sp_getapplock` is a SQL Server built-in.
7. Keep production factory callers on service-owned transactions.

In-process `SemaphoreSlim` remains an optimization. It is not the cross-process guarantee.

### 4.2 Application-lock catalog

All auth applocks use `@LockOwner = N'Transaction'`, constant resource names or `AppUserId` formatted as 32 hex digits, and a captured integer return code. Usernames never enter the resource string.

| Resource | Mode | Who takes it | Timeout | Purpose |
| --- | --- | --- | --- | --- |
| `HR.Auth.InitialAdmin` | Exclusive | `CreateInitialAdminAsync` only | 15000 ms | Serialize empty-table bootstrap across processes. |
| `HR.Auth.RoleCatalog` | Shared if the catalog is already complete; Exclusive if this transaction may insert `Role` | Login, create, initial admin, `EnsureRolesAsync`; Shared for admin mutations that read `Role` | 5000 ms login/ensure; 15000 ms admin | Serialize `RoleId = max+1` inserts without forcing every completed-catalog login through an exclusive catalog lock. |
| `HR.Auth.LastActiveAdmin` | Exclusive | `AssignRolesAsync`, `UpdateRolesAndDisplayNameAsync`, `SetActiveAsync(..., false)`, `DeleteUserAsync` | 15000 ms (unchanged) | Serialize recount-and-write of admin-reducing mutations. Keep the current resource name. |
| `HR.Auth.AppUserCreate` | Exclusive | `CreateUserAsync`, `CreateInitialAdminAsync` | 15000 ms | Serialize inserts so a `SERIALIZABLE` recount does not interleave with a new Admin insert. `UQ_AppUser_Username` remains the uniqueness barrier. |
| `HR.Auth.AppUser.{AppUserId:N}` | Exclusive | Every update or delete of an existing user, including `LoginAsync` | 5000 ms for login; 15000 ms for admin mutations | Serialize writers of one user row and its `UserRole` set. Two logins of different users proceed together. |

A Shared login lock on the user row would still allow two lockout writers to lost-update `FailedAttemptCount`. Login stays off `HR.Auth.LastActiveAdmin` so authentication is not queued behind the 15-second admin wait.

### 4.3 Strict lock acquisition order

Acquire only the locks the operation needs, always in this numeric order. Never acquire a lower-numbered lock after a higher-numbered lock.

| Order | Resource |
| --- | --- |
| 1 | `HR.Auth.InitialAdmin` |
| 2 | `HR.Auth.RoleCatalog` |
| 3 | `HR.Auth.LastActiveAdmin` |
| 4 | `HR.Auth.AppUserCreate` |
| 5 | `HR.Auth.AppUser.{id}` |
| 6 | Engine row / range / table locks from DML |

If a caller already holds a higher lock and then calls an auth mutation that needs a lower lock, refuse the nested call with a domain error. Production UI does not nest auth writes.

### 4.4 Isolation by operation

| Operation | Service-owned isolation |
| --- | --- |
| Admin-reducing mutations | `SERIALIZABLE` (keep 350) |
| `LoginAsync` | `READ COMMITTED` |
| `ResetPasswordAsync`, `UpdateDisplayNameAsync`, `SetActiveAsync(..., true)` | `READ COMMITTED` |
| `CreateUserAsync`, `CreateInitialAdminAsync`, `EnsureRolesAsync` | `READ COMMITTED` |
| Joined admin-reducing mutation | Caller's isolation |

Every coordinated write begins an explicit transaction when the caller has none.

### 4.5 Per-operation sequences

**LoginAsync**

1. Same-entity conflict check after the username lookup knows the id (section 6).
2. Begin `READ COMMITTED` if needed.
3. Coordinate `RoleCatalog`; insert missing roles only under Exclusive catalog lock after re-read.
4. Look up `AppUser` by trimmed username, including roles.
5. If no row, return invalid credentials. No user lock.
6. Take `HR.Auth.AppUser.{id}` Exclusive, 5000 ms.
7. Re-read the row and roles. If the row disappeared, return invalid credentials.
8. Evaluate `LoginPolicy` on the re-read values. Keep `LoginPolicy` unchanged.
9. Write only `FailedAttemptCount`, `LockoutEndUtc`, and, on success, `LastLoginAt` when the current policy says to write (209–221).
10. Commit if the service owns the transaction.

**Admin-reducing mutation**

1. Same-entity conflict check. Fail before the process gate if the target has a conflicting pending change.
2. Keep `AdminMutationGate`.
3. Park unrelated pending changes; park same-entity non-conflicting changes.
4. Begin `SERIALIZABLE` if needed.
5. `RoleCatalog` Shared, then `LastActiveAdmin` Exclusive, then `AppUser.{id}` Exclusive.
6. Re-read the target. Recount other active Admins. Reject or write. Keep messages 13–15.
7. Commit if owned. Rebase-restore parked changes. Release the gate.

**SetActiveAsync(..., true), ResetPasswordAsync, UpdateDisplayNameAsync**

1. Conflict check, park, begin `READ COMMITTED` if needed.
2. `AppUser.{id}` Exclusive, re-read, write, commit, rebase-restore.

**CreateUserAsync**

1. Begin `READ COMMITTED` if needed.
2. `RoleCatalog` as required, then `AppUserCreate` Exclusive.
3. Re-check username. Insert user and roles. Unique constraint maps to the existing duplicate-username message.
4. Commit.

**CreateInitialAdminAsync** — section 7.

**EnsureRolesAsync**

1. Begin `READ COMMITTED` if needed.
2. Read catalog. If complete, return.
3. If incomplete, `RoleCatalog` Exclusive, re-read, insert missing, commit.
4. Map `UQ_Role_Name` or primary-key collisions to a retryable catalog error, then fail closed.

**Employee hard delete** stays unchanged in the first implementation. Section 12 records the leftover `EmployeeId` writer.

### 4.6 Why this does not weaken Last Active Admin

- Admin-reducing mutations still recount after `AdminMutationGate` and after `HR.Auth.LastActiveAdmin`.
- They additionally re-read the target user under `HR.Auth.AppUser.{id}`.
- Login, reset, rename, create, and reactivation still cannot clear the last Admin role or deactivate the last Admin through those APIs.
- Reactivation stays outside `LastActiveAdmin`. A recount that misses a concurrent reactivation can reject conservatively. Demotion still holds `LastActiveAdmin`, so two demotions cannot both observe two Admins and both commit.
- Direct SQL remains out of scope.

### 4.7 Multi-process independent behavior on SQL Server

Each HR desktop process has its own `AdminMutationGate`. Two processes that share one SQL Server database are independent OS processes with independent connection pools. Cross-process safety therefore depends only on database-scoped mechanisms:

- `sp_getapplock` on the catalog in §4.2.
- `SERIALIZABLE` range locks on last-admin recounts.
- Unique constraints `UQ_AppUser_Username` and `UQ_Role_Name`.
- Transaction rollback of the deadlock victim or timeout loser.

A process crash drops connections; SQL Server releases transaction-owned applocks and rolls back uncommitted work. Committed work stays committed. SQLite offline tests cannot prove this topology. Live two-process SQL Server execution remains **NOT RUN**.

---

## 5. Sequence diagrams

### 5.1 Login success (single caller, recommended design)

```mermaid
sequenceDiagram
    participant UI as LoginWindow
    participant L as LoginAsync
    participant DB as SQL Server

    UI->>L: username, password
    L->>DB: BEGIN READ COMMITTED
    L->>DB: RoleCatalog Shared or Exclusive seed
    L->>DB: SELECT AppUser by Username
    alt user not found
        L->>DB: COMMIT
        L-->>UI: InvalidCredentials
    else user found
        L->>DB: applock AppUser.{id} Exclusive
        L->>DB: re-read AppUser and roles
        L->>L: LoginPolicy.Evaluate
        L->>DB: UPDATE FailedAttemptCount, LockoutEndUtc, LastLoginAt
        L->>DB: COMMIT
        L-->>UI: Success + CurrentUser
    end
```

### 5.2 Admin role assignment (single caller, recommended design)

```mermaid
sequenceDiagram
    participant UI as UsersPage
    participant A as AssignRolesAsync
    participant DB as SQL Server

    UI->>A: userId, roles
    A->>A: AccessGuard.RequireAdmin
    A->>A: wait AdminMutationGate
    A->>DB: BEGIN SERIALIZABLE
    A->>DB: RoleCatalog Shared
    A->>DB: applock LastActiveAdmin Exclusive
    A->>DB: applock AppUser.{id} Exclusive
    A->>DB: re-read target and roles
    A->>DB: COUNT other active Admins
    alt last active Admin demotion
        A->>DB: ROLLBACK
        A->>A: release AdminMutationGate
        A-->>UI: LastActiveAdminDemotionMessage
    else allowed
        A->>DB: replace UserRole rows
        A->>DB: COMMIT
        A->>A: release AdminMutationGate
        A-->>UI: success
    end
```

### 5.3 Last-Admin deactivation rejected

```mermaid
sequenceDiagram
    participant UI as UsersPage
    participant S as SetActiveAsync(false)
    participant DB as SQL Server

    UI->>S: lastAdminId, false
    S->>S: reject self-deactivation if same session user
    S->>S: wait AdminMutationGate
    S->>DB: BEGIN SERIALIZABLE
    S->>DB: RoleCatalog Shared
    S->>DB: LastActiveAdmin Exclusive
    S->>DB: AppUser.{id} Exclusive
    S->>DB: re-read target
    S->>DB: COUNT other active Admins
    S->>DB: ROLLBACK
    S->>S: release AdminMutationGate
    S-->>UI: LastActiveAdminDeactivationMessage
```

### 5.4 Last-Admin deletion allowed when another Admin remains

```mermaid
sequenceDiagram
    participant UI as UsersPage
    participant D as DeleteUserAsync
    participant DB as SQL Server

    UI->>D: adminId
    D->>D: reject self-delete if same session user
    D->>D: wait AdminMutationGate
    D->>DB: BEGIN SERIALIZABLE
    D->>DB: RoleCatalog Shared
    D->>DB: LastActiveAdmin Exclusive
    D->>DB: AppUser.{id} Exclusive
    D->>DB: re-read target
    D->>DB: COUNT other active Admins
    D->>DB: DELETE UserRole then AppUser
    D->>DB: COMMIT
    D->>D: release AdminMutationGate
    D-->>UI: success
```

### 5.5 Concurrent Login versus deactivation of the same user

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
    L->>DB: COMMIT
    Note over L,DB: AppUser.{id} released
    A->>DB: AppUser.{id} granted
    A->>DB: re-read, recount, UPDATE IsActive = 0
    A->>DB: COMMIT
```

Login never waits on `LastActiveAdmin`. The admin mutation waits on the per-user lock. There is no applock cycle. After this order, a later login re-reads `IsActive = false` and returns Inactive.

### 5.6 Concurrent Login versus AssignRoles of the same user

```mermaid
sequenceDiagram
    participant L as LoginAsync
    participant R as AssignRolesAsync
    participant DB as SQL Server

    R->>DB: BEGIN SERIALIZABLE
    R->>DB: LastActiveAdmin Exclusive
    R->>DB: AppUser.{id} Exclusive
    L->>DB: BEGIN READ COMMITTED
    L->>DB: SELECT AppUser by Username
    L->>DB: wait AppUser.{id}
    R->>DB: re-read, recount, replace UserRole
    R->>DB: COMMIT
    L->>DB: AppUser.{id} granted
    L->>DB: re-read roles and lockout fields
    L->>DB: UPDATE lockout / LastLoginAt
    L->>DB: COMMIT
    L-->>L: CurrentUser built from re-read roles
```

### 5.7 Concurrent two-Admin demotion and deactivation across two processes

```mermaid
sequenceDiagram
    participant P1 as Process 1 AssignRoles(AdminA to Viewer)
    participant P2 as Process 2 SetActive(AdminB, false)
    participant DB as SQL Server

    Note over P1,P2: Two active Admins. AdminMutationGate is process-local and does not coordinate P1 with P2.
    P1->>DB: BEGIN SERIALIZABLE
    P1->>DB: LastActiveAdmin Exclusive
    P2->>DB: BEGIN SERIALIZABLE
    P2->>DB: wait LastActiveAdmin
    P1->>DB: AppUser.{A} Exclusive
    P1->>DB: recount other active Admins = 1
    P1->>DB: demote A, COMMIT
    P2->>DB: LastActiveAdmin granted
    P2->>DB: AppUser.{B} Exclusive
    P2->>DB: recount other active Admins = 0
    P2->>DB: ROLLBACK
    P2-->>P2: LastActiveAdminDeactivationMessage
```

Exactly one of the two last Admins is reduced. One active Admin remains.

### 5.8 Concurrent two-Admin deactivation across two processes

```mermaid
sequenceDiagram
    participant P1 as Process 1 SetActive(AdminA, false)
    participant P2 as Process 2 SetActive(AdminB, false)
    participant DB as SQL Server

    P1->>DB: LastActiveAdmin Exclusive
    P2->>DB: wait LastActiveAdmin
    P1->>DB: AppUser.{A} Exclusive
    P1->>DB: recount = 1, deactivate A, COMMIT
    P2->>DB: LastActiveAdmin granted
    P2->>DB: AppUser.{B} Exclusive
    P2->>DB: recount = 0, ROLLBACK
    P2-->>P2: LastActiveAdminDeactivationMessage
```

### 5.9 Admin mutation SaveChanges failure and rollback

```mermaid
sequenceDiagram
    participant A as AssignRolesAsync
    participant DB as SQL Server
    participant T as Borrowed tracker

    A->>A: wait AdminMutationGate
    A->>T: park pending changes
    A->>DB: BEGIN SERIALIZABLE
    A->>DB: applocks
    A->>DB: replace UserRole in tracker
    A->>DB: SaveChanges fails
    A->>DB: ROLLBACK
    A->>T: restore pre-call snapshot
    A->>A: release AdminMutationGate
    A-->>A: throw mapped failure
    Note over DB: roles unchanged
    Note over T: caller pending work restored
```

### 5.10 Login applock timeout

```mermaid
sequenceDiagram
    participant L as LoginAsync
    participant A as SetActiveAsync(false)
    participant DB as SQL Server

    A->>DB: BEGIN SERIALIZABLE
    A->>DB: LastActiveAdmin Exclusive
    A->>DB: AppUser.{id} Exclusive
    L->>DB: BEGIN READ COMMITTED
    L->>DB: wait AppUser.{id} up to 5000 ms
    L->>DB: sp_getapplock returns -1
    L->>DB: ROLLBACK
    L-->>L: login lock-failed domain error
    A->>DB: deactivation continues and COMMITs
```

### 5.11 CreateInitialAdmin race across two processes

```mermaid
sequenceDiagram
    participant P1 as Process 1 CreateInitialAdmin
    participant P2 as Process 2 CreateInitialAdmin
    participant DB as SQL Server

    P1->>DB: BEGIN READ COMMITTED
    P1->>DB: InitialAdmin Exclusive
    P2->>DB: BEGIN READ COMMITTED
    P2->>DB: wait InitialAdmin
    P1->>DB: RoleCatalog / AppUserCreate
    P1->>DB: re-check AppUsers empty
    P1->>DB: INSERT Admin AppUser and UserRole
    P1->>DB: COMMIT
    P2->>DB: InitialAdmin granted
    P2->>DB: re-check AppUsers empty
    P2->>DB: ROLLBACK
    P2-->>P2: users already exist
```

### 5.12 Same-entity pending conflict, caller transaction stays open

```mermaid
sequenceDiagram
    participant C as Borrowed caller
    participant A as SetActiveAsync(false)
    participant DB as SQL Server

    C->>DB: BEGIN caller transaction
    C->>C: mark target IsActive modified
    C->>A: SetActiveAsync(id, false)
    A->>A: detect overlapping pending IsActive
    A-->>C: same-entity conflict error
    Note over DB: no mutation write
    Note over C: caller transaction still open
    Note over C: pending IsActive still Modified
```

---

## 6. Lock acquisition diagram

```mermaid
flowchart TD
    start[Writer starts] --> conflict{Same-entity conflict?}
    conflict -->|yes| reject[Throw conflict. No applock. Caller pending unchanged.]
    conflict -->|no| ownTx{Caller already owns a transaction?}
    ownTx -->|no| begin[BEGIN explicit transaction at the operation isolation]
    ownTx -->|yes| join[Join caller transaction. Do not commit it.]
    begin --> which{Which writer?}
    join --> which

    which -->|CreateInitialAdminAsync| l1[1 InitialAdmin Exclusive]
    l1 --> l2a[2 RoleCatalog Shared or Exclusive]
    l2a --> l4a[4 AppUserCreate Exclusive]
    l4a --> recheck[Re-check AppUsers empty]
    recheck --> dml1[6 INSERT AppUser and UserRole]
    dml1 --> endTx[COMMIT or ROLLBACK owned transaction]
    endTx --> release[Transaction-owned applocks release]

    which -->|EnsureRoles / Login seed / CreateUser seed| l2b[2 RoleCatalog]
    which -->|LoginAsync after lookup| l2c[2 RoleCatalog if needed]
    l2c --> lookup[SELECT by Username]
    lookup --> found{Row found?}
    found -->|no| endTx
    found -->|yes| l5login[5 AppUser.id Exclusive]
    l5login --> rereadL[Re-read and LoginPolicy]
    rereadL --> dmlL[6 UPDATE lockout columns]
    dmlL --> endTx

    which -->|CreateUserAsync| l2d[2 RoleCatalog]
    l2d --> l4b[4 AppUserCreate Exclusive]
    l4b --> dmlC[6 INSERT AppUser and UserRole]
    dmlC --> endTx

    which -->|Admin-reducing mutation| gate[AdminMutationGate in-process]
    gate --> l2e[2 RoleCatalog Shared]
    l2e --> l3[3 LastActiveAdmin Exclusive]
    l3 --> l5admin[5 AppUser.id Exclusive]
    l5admin --> recount[Re-read, recount, reject or write]
    recount --> dmlA[6 UPDATE or DELETE AppUser / UserRole]
    dmlA --> endTx

    which -->|Reset / Rename / Reactivate| l5row[5 AppUser.id Exclusive]
    l5row --> dmlR[6 UPDATE AppUser columns]
    dmlR --> endTx

    l2b --> seedCheck{Catalog complete?}
    seedCheck -->|yes, Shared readers| maybeNext[Continue to later locks the writer needs]
    seedCheck -->|no| l2x[2 RoleCatalog Exclusive then INSERT Role]
    l2x --> maybeNext
```

Acquisition is strictly top-down by resource number. Release is reverse order and happens only when the owning transaction commits or rolls back. `AdminMutationGate` is acquired before the SQL transaction on admin-reducing mutations and released after commit or rollback; it is not an applock and does not cross processes.

---

## 7. Same-`AppUser` pending-change resolution

### 7.1 Defect at `92915033`

Tracker isolation parks **every** pending `Added`, `Modified`, and `Deleted` entry (`CallerPendingChanges.Park` 523–533; `TrackedEntrySnapshot.Park` 589–602), including the mutation target.

1. Caller loads `AppUser` U and modifies properties, marks U `Deleted`, or stages `UserRole` changes for U.
2. Caller invokes an admin mutation for U.
3. Park reverts U to original values and `Unchanged`.
4. Mutation `SaveChangesAsync` persists the admin write.
5. Restore puts parked current values, original values, state, and modified flags back (604–623).
6. A later caller `SaveChangesAsync` writes the restored pending values.

If the caller modified a column the mutation wrote, step 6 overwrites the mutation. If the caller marked U `Deleted`, step 6 deletes the user after a successful rename, role change, or deactivation. Isolation tests at this baseline cover unrelated pending entities (`LastAdminTrackerIsolationTests.cs` 36–104), not this same-entity case.

Parking a pending delete as `Unchanged` also makes the last-admin recount see the still-persisted row. That matches database state, because the delete is unsaved. The later caller save can still remove that Admin.

### 7.2 Mutation write sets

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

### 7.3 Rule: conflict-fail-closed, rebase the rest

**Conflict — reject before any mutation write, leave caller pending state untouched:**

1. Pending `Deleted` on the target `AppUser` or any of its `UserRole` rows, for every mutation of that user, including `DeleteUserAsync`.
2. Pending `Modified` on any `AppUser` column in that mutation's write set.
3. Pending `Added`, `Modified`, or `Deleted` `UserRole` for the target user when the mutation writes `UserRole` or deletes the user.
4. Pending `Added` `AppUser` whose `Username` equals the username being inserted.
5. `DeleteUserAsync` plus any pending change on that user or its roles.

Throw a stable domain error, for example: `این کاربر روی همین زمینه تغییرات ذخیره‌نشده دارد. ابتدا ذخیره یا لغو کنید.`

**Non-conflict — preserve** unrelated pending entities, and same-target `Modified` only on columns the mutation does not write.

**Rebase restore after a successful non-conflicting mutation:** set original values to post-mutation values; re-apply only the caller's non-conflicting modified properties; leave mutation-written properties unmodified.

**Failure path:** restore the pre-call `ChangeTrackerSnapshot` (481–511, 358–361).

**Transaction ownership:** conflict detection runs before `BeginTransactionAsync`. A caller-owned transaction stays open.

Factory contexts used by production UI have no caller pending target. The rule protects the public borrowed-context constructor and tests.

### 7.4 Behavioral scenarios P1–P15

| Id | Setup | Action | Expected |
| --- | --- | --- | --- |
| P1 | Caller modifies target `DisplayName`. | `AssignRolesAsync` on that user | Roles persist. Tracker still has caller `DisplayName` modified. Later caller save writes the name and does not revert roles. |
| P2 | Caller modifies target `DisplayName`. | `UpdateDisplayNameAsync` | Conflict. Database name unchanged. |
| P3 | Caller modifies target `IsActive`. | `SetActiveAsync(..., false)` | Conflict. Persisted active state unchanged. |
| P4 | Caller modifies target `FailedAttemptCount`. | `ResetPasswordAsync` | Conflict. Password hash unchanged. |
| P5 | Caller modifies target `LastLoginAt`. | `LoginAsync` success | Conflict. Database `LastLoginAt` unchanged. |
| P6 | Caller modifies target `DisplayName` only. | `LoginAsync` success | Login persists lockout/last-login. Later caller save writes `DisplayName` and does not revert `LastLoginAt`. |
| P7 | Caller marks target `Deleted`. | `UpdateDisplayNameAsync` | Conflict. User still exists. |
| P8 | Caller marks target `Deleted`. | `DeleteUserAsync` | Conflict. User still exists until the caller saves or discards. |
| P9 | Caller stages `UserRole` delete for the target. | `AssignRolesAsync` | Conflict. Persisted roles unchanged. |
| P10 | Caller pending `Modified` on a different user. | Any admin mutation | Existing unrelated-isolation tests still pass. |
| P11 | Same-entity non-conflict, mutation `SaveChanges` fails. | `AssignRolesAsync` | Pre-call snapshot restored. Roles unchanged. |
| P12 | Same-entity conflict, caller owns a transaction. | `SetActiveAsync(..., false)` | Error. Caller transaction still open. |
| P13 | Same-entity non-conflict, caller owns a transaction. | `AssignRolesAsync` | Mutation visible in the open transaction. Service does not commit. |
| P14 | Caller pending `Added` user with the same username. | `CreateUserAsync` | Conflict. Caller `Added` remains. |
| P15 | After P1, caller discards the pending name. | Save after discard | Database keeps mutation roles and original display name. |

---

## 8. Initial-admin race resolution

### 8.1 Defect

`CreateInitialAdminAsync` (53–61) checks `AppUsers.AnyAsync()` and then inserts. Two in-process callers, or two processes, can both observe an empty table and both insert. Different usernames succeed twice because `UQ_AppUser_Username` does not enforce "at most one bootstrap." `LoginWindow.PrepareAsync` (`LoginWindow.xaml.cs` 26) uses a separate `HasUsersAsync` read; that read is advisory.

This race can create two Admins. It cannot remove the last Admin.

### 8.2 Invariant

At most one successful `CreateInitialAdminAsync` can insert into an empty `AppUser` table. A second caller observes a non-empty table and throws the existing message (57).

No schema change is required.

### 8.3 Sequence

1. Begin `READ COMMITTED` if the caller has no transaction.
2. `HR.Auth.InitialAdmin` Exclusive, 15000 ms.
3. `RoleCatalog` as required.
4. `HR.Auth.AppUserCreate` Exclusive.
5. Re-read `AppUsers.AnyAsync()`. If any row exists, throw the existing message and roll back the service-owned transaction.
6. Insert the Admin through `CreateUserCoreAsync`.
7. Commit if the service owns the transaction.

SQLite offline tests take no SQL applock (401–402). Use a process-wide bootstrap gate analogous to `AdminMutationGate`, and still run the empty-table check inside the explicit transaction.

### 8.4 Tests A1–A5

| Id | Case | Expected |
| --- | --- | --- |
| A1 | Two concurrent `CreateInitialAdminAsync` calls, different usernames, empty SQLite file | Exactly one success. One `AppUser`. One Admin. |
| A2 | Same as A1, same username | Exactly one success. One Admin. |
| A3 | Call after a user already exists | Existing error. Count unchanged. |
| A4 | Isolated SQL Server, two processes, empty disposable catalog, **NOT RUN** until authorized | Same as A1. |
| A5 | Applock timeout while another session holds `InitialAdmin`, SQL Server **NOT RUN** | Lock domain error. Table unchanged. |

---

## 9. Deadlock and blocking analysis

These interleavings are reasoned from the baseline code and SQL Server lock rules. They were **not** executed on SQL Server.

Notation: `X` exclusive applock, `S` shared applock.

### 9.1 Baseline hazards still present at `92915033`

**B1.** Login updates the same row an admin mutation is writing. Admin holds `SERIALIZABLE` locks (106, 321–324). Login updates lockout columns (209–221) with no applock. Wait or `1205`.

**B2.** Login updates a different Admin that the recount scans (329–332).

**B3.** `ResetPasswordAsync` (71–83) races login lockout. Last writer wins.

**B4.** Reactivation (93–102) races deactivation (104–113) of the same user. Lost update on `IsActive`.

**B5.** Display-name or password write races delete (160–161). Possible `UserRole` / `AppUser` lock-order inversion.

**B6.** User insert (274–278) races a serializable recount. Duplicate username collides on `UQ_AppUser_Username`.

**B7.** Two `EnsureRolesCoreAsync` callers compute the same `nextId` (238).

**B8.** Two HR processes. `AdminMutationGate` does not cross processes. Login and non-gated writers take neither last-admin lock.

**B9.** Caller-owned non-serializable transaction weakens a joined recount (348–351).

### 9.2 After the recommended design

**D1.** Login holds `AppUser.{id}` X. Admin holds `LastActiveAdmin` X and waits on `AppUser.{id}`. Login does not request `LastActiveAdmin`. Blocking, no cycle.

**D2.** Login of Admin B while Admin A is demoted. Admin holds recount range locks. Login of B waits on the row lock. No applock cycle. Residual engine blocking lasts until the admin transaction commits.

**D3.** Complete-catalog login and admin mutations take `RoleCatalog` Shared. Shared locks are compatible. A seeder that needs Exclusive waits. No Shared-to-Exclusive upgrade occurs inside one transaction.

**D4.** Two creates of the same username take `AppUserCreate` X. The loser re-checks. `UQ_AppUser_Username` remains the barrier.

**D5.** Create Admin concurrent with last-admin deactivation. Create does not take `LastActiveAdmin`. Deactivation does not take `AppUserCreate`. At least one Admin remains. Conservative rejection of a sole-Admin deactivation is allowed.

**D6.** Reset versus login of the same user. Both take `AppUser.{id}` X. The second re-reads.

**D7.** Delete versus display-name update. Both take `AppUser.{id}` X before DML. The waiter re-reads and finds no row or the updated name.

**D8.** Engine deadlocks can still occur if `HardDeleteAsync` or direct SQL takes row locks in another order. Auth code retries a bounded number of times on `1205` and applock `-3`, then fails closed. Last-admin domain rejections are not retried.

Login timeout is 5 seconds. Admin timeout stays 15 seconds.

---

## 10. Complete race condition matrix

| Id | Writers | Processes | Baseline behavior / hazard | Proposed mitigation | Lock / isolation | Verification test |
| --- | --- | --- | --- | --- | --- | --- |
| R01 | `LoginAsync` ×2 same user | 1 or 2 | Both read the same `FailedAttemptCount`; last writer wins; lockout can be skipped or doubled. | Per-user Exclusive lock, re-read, write. | `AppUser.{id}` X; `READ COMMITTED` | Offline two-context login storm; SQL two-process login storm **NOT RUN** |
| R02 | `LoginAsync` ×2 different users | 1 or 2 | Independent rows; usually succeed; can still collide on role seed. | No shared user lock. Catalog lock only if seed needed. | `RoleCatalog` as needed | Offline parallel logins of two users |
| R03 | `LoginAsync` + `AssignRolesAsync` same user | 1 or 2 | Login lockout `UPDATE` versus `SERIALIZABLE` role replace; wait or `1205`; stale `CurrentUser` roles possible. | Both take `AppUser.{id}`; login re-reads roles after the lock. | Login: `AppUser.{id}` X. Admin: `LastActiveAdmin` X then `AppUser.{id}` X; `SERIALIZABLE` | SQL login vs demotion same user **NOT RUN**; offline serial order |
| R04 | `LoginAsync` + `AssignRolesAsync` different users | 1 or 2 | Recount scan versus login `LastLoginAt` write; wait or `1205`. | Login stays off `LastActiveAdmin`. Residual range-lock wait accepted. | Admin `SERIALIZABLE` + `LastActiveAdmin`; login `READ COMMITTED` | SQL login of remaining Admin during demotion **NOT RUN** |
| R05 | `LoginAsync` + `SetActiveAsync(false)` same user | 1 or 2 | Login can succeed from a stale `IsActive = true` after deactivation commits; wait/`1205`. | Per-user lock and re-read. Deactivation after login sees committed lockout fields. | Same as R03 | SQL login vs deactivate same user **NOT RUN** |
| R06 | `LoginAsync` + `SetActiveAsync(false)` last Admin | 1 or 2 | Deactivation rejected; login may block on serializable locks. | Last-admin rule unchanged. Per-user lock orders the two writers. | `LastActiveAdmin` + `AppUser.{id}` | Offline last-admin deactivation still rejected; SQL wait recorded **NOT RUN** |
| R07 | `LoginAsync` + `SetActiveAsync(true)` same user | 1 or 2 | Login can return Inactive from a stale inactive read after reactivation. | Per-user lock and re-read. | `AppUser.{id}` X | Offline reactivate then login |
| R08 | `LoginAsync` + `DeleteUserAsync` same user | 1 or 2 | Login can write lockout columns on a row delete is removing; wait/`1205`. | Per-user lock. Loser re-reads missing row and returns invalid credentials or not-found. | `LastActiveAdmin` + `AppUser.{id}` | SQL login vs delete **NOT RUN** |
| R09 | `LoginAsync` + `ResetPasswordAsync` same user | 1 or 2 | Lost update: reset clears lockout, login writes stale failure count, or the reverse. | Per-user lock and re-read. | `AppUser.{id}` X | Offline two-context reset vs login; SQL **NOT RUN** |
| R10 | `LoginAsync` + `UpdateDisplayNameAsync` same user | 1 or 2 | Login full-entity save could theoretically clobber name if all columns were written; EF modified-property updates reduce this. Still a row-lock wait. | Targeted lockout update plus per-user lock. | `AppUser.{id}` X | Offline login preserves concurrent display name after serial completion |
| R11 | `LoginAsync` + `UpdateRolesAndDisplayNameAsync` same user | 1 or 2 | Combination of R03 and R10. | Admin path writes name and roles under last-admin and per-user locks. Login re-reads. | `LastActiveAdmin` + `AppUser.{id}` | SQL combined save vs login **NOT RUN** |
| R12 | `LoginAsync` + `CreateUserAsync` | 1 or 2 | Insert can block recount; login role seed can race create role seed. | `RoleCatalog` coordination; create takes `AppUserCreate`. Login of existing user does not take create lock. | `RoleCatalog`; `AppUserCreate` | Offline create during login of another user |
| R13 | `LoginAsync` + `EnsureRolesAsync` | 1 or 2 | Duplicate `RoleId` / `UQ_Role_Name` failure surfaces as raw login error. | Exclusive catalog lock when inserting; unique constraint last barrier. | `RoleCatalog` X | Offline empty-catalog parallel ensure/login |
| R14 | `LoginAsync` + `CreateInitialAdminAsync` | 2 | Bootstrap UI uses `HasUsersAsync`; concurrent initial admin can insert while a login is attempted on empty table. Login of missing user returns invalid credentials. | Initial-admin lock; login of missing user takes no user lock. | `InitialAdmin` X | Offline empty table: one bootstrap winner, login before insert fails closed |
| R15 | `AssignRolesAsync` ×2 last two Admins | 1 or 2 | Baseline last-admin lock serializes; loser rejects. Cross-process depends on applock. | Keep `LastActiveAdmin` + `SERIALIZABLE`; add per-user lock. | `LastActiveAdmin` X | Existing offline concurrent demotion; SQL two-process **NOT RUN** |
| R16 | `AssignRolesAsync` + `SetActiveAsync(false)` last two Admins | 1 or 2 | Same as R15. | Same as R15. | `LastActiveAdmin` X | Existing offline mixed test; SQL two-process **NOT RUN** |
| R17 | `SetActiveAsync(false)` ×2 last two Admins | 1 or 2 | Same as R15. | Same as R15. | `LastActiveAdmin` X | Existing offline concurrent deactivation; SQL two-process **NOT RUN** |
| R18 | `DeleteUserAsync` + `AssignRolesAsync` last two Admins | 1 or 2 | Both are last-admin mutations; baseline applock serializes. | Keep last-admin lock; add per-user locks on each target. | `LastActiveAdmin` X then each `AppUser.{id}` | Offline delete vs demotion; SQL **NOT RUN** |
| R19 | `DeleteUserAsync` + `SetActiveAsync(false)` last two Admins | 1 or 2 | Same as R18. | Same as R18. | `LastActiveAdmin` X | Offline; SQL **NOT RUN** |
| R20 | `DeleteUserAsync` ×2 last two Admins | 1 or 2 | Same as R15. Self-delete still blocked per session. | Same last-admin serialization. | `LastActiveAdmin` X | Offline; SQL **NOT RUN** |
| R21 | `UpdateRolesAndDisplayNameAsync` + any last-admin mutation | 1 or 2 | Combined save is already inside the last-admin helper. | Keep helper; add per-user lock. | `LastActiveAdmin` X | Existing atomic save tests plus concurrent last-admin |
| R22 | `SetActiveAsync(true)` + `SetActiveAsync(false)` same user | 1 or 2 | Lost update on `IsActive`. | Per-user lock and re-read. | `AppUser.{id}` X | Offline two-context toggle race |
| R23 | `SetActiveAsync(true)` + last-admin deactivation of a different Admin | 1 or 2 | Recount may miss uncommitted reactivation and reject conservatively, or see committed reactivation and allow. Never zero Admins. | Reactivation stays off `LastActiveAdmin`. Conservative reject allowed. | Deactivation: `LastActiveAdmin`; reactivation: `AppUser.{id}` | Existing offline concurrent reactivation and demotion |
| R24 | `SetActiveAsync(true)` + `DeleteUserAsync` same user | 1 or 2 | Reactivation can write a row delete is removing. | Per-user lock. Loser sees missing row or committed active flag. | `AppUser.{id}` X; delete also `LastActiveAdmin` | Offline; SQL **NOT RUN** |
| R25 | `ResetPasswordAsync` + `SetActiveAsync(false)` same user | 1 or 2 | Row-lock wait; possible lost update if both load-modify-save without refresh. | Per-user lock and re-read. Password reset does not change `IsActive`. | `AppUser.{id}` X | Offline reset vs deactivate |
| R26 | `ResetPasswordAsync` + `DeleteUserAsync` same user | 1 or 2 | Reset can update a row being deleted. | Per-user lock. | `AppUser.{id}` X | Offline; SQL **NOT RUN** |
| R27 | `UpdateDisplayNameAsync` + `AssignRolesAsync` same user | 1 or 2 | Production UI uses combined save; separate APIs can still interleave. Role replace does not write `DisplayName`. | Per-user lock. Combined save remains atomic. | `AppUser.{id}` X; roles path also `LastActiveAdmin` | Offline separate rename vs assign |
| R28 | `UpdateDisplayNameAsync` + `DeleteUserAsync` same user | 1 or 2 | Baseline B5 lock-order inversion possible. | Both take `AppUser.{id}` before DML. | `AppUser.{id}` X | Offline; SQL deadlock probe **NOT RUN** |
| R29 | `CreateUserAsync` ×2 same username | 1 or 2 | Check-then-insert; unique index fails one. | `AppUserCreate` X plus unique index. | `AppUserCreate` X; `UQ_AppUser_Username` | Offline duplicate create |
| R30 | `CreateUserAsync` Admin + last-admin deactivation | 1 or 2 | Insert versus recount. Can allow deactivation if create committed first; can conservative-reject if recount ran first. Never zero Admins. | `AppUserCreate` serializes inserts; last-admin lock serializes reductions. | `LastActiveAdmin`; `AppUserCreate` | Offline create Admin concurrent with deactivation |
| R31 | `CreateUserAsync` + `LoginAsync` of the new username | 1 or 2 | Login before insert commit returns invalid credentials. | Acceptable fail-closed. Next login succeeds. | Create `AppUserCreate`; login lookup | Offline |
| R32 | `CreateInitialAdminAsync` ×2 different usernames | 1 or 2 | Both can insert. Two Admins. | `InitialAdmin` X and empty re-check. | `InitialAdmin` X | A1 offline; A4 SQL **NOT RUN** |
| R33 | `CreateInitialAdminAsync` ×2 same username | 1 or 2 | One unique-index failure; one Admin. | Same as R32; unique index extra barrier. | `InitialAdmin` X; `UQ_AppUser_Username` | A2 |
| R34 | `CreateInitialAdminAsync` + `CreateUserAsync` | 2 | CreateUser requires an Admin session, so production UI cannot do this on empty table. A borrowed test caller could. | Initial-admin empty check under lock; create user still inserts if called. After first user exists, initial admin fails. | `InitialAdmin`; `AppUserCreate` | Offline: initial admin after any insert fails |
| R35 | `EnsureRolesAsync` ×2 empty catalog | 1 or 2 | Duplicate `RoleId` race. | `RoleCatalog` X. | `RoleCatalog` X | Offline parallel ensure |
| R36 | `EnsureRolesAsync` + `AssignRolesAsync` | 1 or 2 | Role insert versus serializable role read. | Catalog Shared on admin path; Exclusive on seed. | `RoleCatalog` S then `LastActiveAdmin` | Offline seed then assign |
| R37 | Last-admin mutation + borrowed pending delete of another Admin | 1 | Park hides the unsaved delete; recount sees persisted Admin; later caller save can delete that Admin. | Same-entity / pending-delete conflict if the pending delete is the mutation target; unrelated pending delete remains parked and is the caller's later responsibility. Document that a caller must not save a pending last-Admin delete without the last-admin API. | Tracker conflict rules | P8; new test: pending delete of last Admin on borrowed context is not flushed by unrelated mutation, and caller save of that delete is outside AuthService |
| R38 | Last-admin mutation + same-entity pending `IsActive` | 1 | Restore overwrites mutation on later save. | Conflict fail-closed. | Tracker rule §7 | P3 |
| R39 | `LoginAsync` + same-entity pending `DisplayName` | 1 | Restore can leave stale lockout originals; later save writes name. | Non-conflict rebase. | Tracker rule §7 | P6 |
| R40 | Admin mutation joins caller `READ COMMITTED` transaction | 1 | Recount not serializable. | Document; production factory path opens no outer transaction. Nested join still takes applocks. | Caller isolation | Existing joined-transaction tracker test; new test records isolation warning |
| R41 | `HardDeleteAsync` + any `AppUser` writer of the linked user | 1 or 2 | FK sets `EmployeeId` null; row-lock wait or deadlock with login/admin write. Roles and `IsActive` unchanged. | First implementation leaves employee delete unchanged. Follow-up: take `AppUser.{id}` before employee delete if that user is linked. | None today | Unresolved; SQL probe **NOT RUN** |
| R42 | Direct SQL deactivate last Admin | any | Bypasses AuthService. Invariant broken. | Out of scope. | None | Unresolved D-1 |
| R43 | Two processes, last-admin mutations, applock timeout | 2 | Baseline maps timeout to last-admin lock message. | Keep mapping; bounded retry then fail closed. | `LastActiveAdmin` 15 s | SQL timeout **NOT RUN** |
| R44 | Two processes, login holds per-user lock, admin waits past 15 s | 2 | N/A at baseline (login has no applock). | Admin times out, fail closed, last-admin state unchanged. | `AppUser.{id}` 15 s on admin path | SQL **NOT RUN** |
| R45 | `LoginAsync` + `AssignRolesAsync` + `SetActiveAsync(false)` three-way, last two Admins | 2 | Login can deadlock with either admin mutation; last-admin pair is serialized. | Last-admin pair queues on `LastActiveAdmin`. Login queues on per-user locks. | Hierarchy §4.3 | SQL three-way **NOT RUN** |
| R46 | Process crash after applock, before commit | 2 | Connection drop rolls back; applock releases. | Same. | Transaction-owned applock | SQL kill-session **NOT RUN** |
| R47 | `UsersPage` overlapping clicks, factory contexts | 1 | Baseline last-admin clicks serialize on `AdminMutationGate`. Login is a different window/process start. | Keep process gate as optimization. | Gate + applocks | Existing offline concurrent tests |
| R48 | `LoginWindow` bootstrap `HasUsersAsync` false, then another process inserts Admin, then `CreateInitialAdminAsync` | 2 | Second bootstrap must fail. Baseline check-then-insert can still double-insert. | Re-check under `InitialAdmin`. | `InitialAdmin` X | A1 / A4 |

---

## 11. Alternatives considered

### 11.1 Comparison

| Alternative | Cross-process last-admin | Login vs admin same user | Login throughput | Schema change | Last-admin strength | Verdict |
| --- | --- | --- | --- | --- | --- | --- |
| **A. Global single Exclusive applock** `HR.Auth.AllUserWrites` for login and every admin write | Yes | Yes | Poor: every login queues behind every other auth write | No | Strong | Rejected |
| **B. Row-level `UPDLOCK, HOLDLOCK` only** on the target `AppUser` / recount query, no applock | Weak for phantoms unless every recount uses `HOLDLOCK` and every writer uses the same hints | Partial: same-row writers serialize | Good | No | Easy to miss a writer; EF LINQ does not emit these hints by default | Rejected as the sole mechanism |
| **C. Optimistic concurrency / `rowversion`** on `AppUser` | No for last-admin phantoms: two demotions update two different rows | Detects same-row lost updates after the fact | Good | Yes: add `rowversion` | Does not serialize a predicate recount | Rejected |
| **D. Database triggers or indexed views** that reject a last-Admin delete/update | Yes, if correctly written | Triggers do not serialize login lockout | Good | Yes: trigger/view plus deployment | Can enforce last-admin even for some direct SQL | Rejected for this task |
| **E. Process `SemaphoreSlim` only** | No | In-process only | Good | No | Fails across processes | Rejected as the guarantee |
| **F. Recommended hierarchical applocks + scoped isolation** | Yes | Yes, per-user | Good: different users login in parallel | No | Strong, keeps current last-admin lock | **Selected** |

### 11.2 Why A was rejected

A global Exclusive lock would make login wait behind admin maintenance and behind every other login. Desktop use might tolerate that. A future second process or web host would stall authentication for the full admin timeout. Login cannot reduce the active-Admin count, so it does not belong on the last-admin or global writer lock.

### 11.3 Why B was rejected as the sole mechanism

`UPDLOCK, HOLDLOCK` on one user row serializes writers of that row. The last-admin invariant is a predicate over many rows. Two sessions can lock two different Admin rows and both commit. Protecting the predicate requires range locks (`SERIALIZABLE` or `HOLDLOCK` on the recount query) **and** a guarantee that every reducing writer uses that query. EF Core LINQ `CountAsync` does not add those hints unless the transaction is `SERIALIZABLE` or the SQL is hand-written. A missed hint reopens the last-two-Admin race. Applocks give a named, reviewable queue that does not depend on every query hint.

`SERIALIZABLE` plus last-admin applock is retained. Per-user applocks replace the need to hand-hint every login update.

### 11.4 Why C was rejected

`AppUser` has no `rowversion` (`AuthEntities.cs` 6–23). Adding one is a schema change, which this task forbids and the recommended design avoids. Even with `rowversion`, last-admin demotion of user A and deactivation of user B update different rows; both succeed; zero Admins remain. Optimistic concurrency detects same-row collisions after work is done and still needs a retry loop. It does not replace a predicate lock.

### 11.5 Why D was rejected

A trigger or indexed view could refuse a last-Admin delete even for some direct SQL. That is a schema and deployment change. Triggers also fire for login lockout updates unless carefully filtered, adding hidden write cost and error mapping. Indexed views on SQL Server need `SCHEMABINDING` and specific `SET` options. This task requires no migrations or schema changes. Application-level last-admin checks plus applocks already protect supported paths. Direct SQL remains an explicit unresolved risk.

### 11.6 Why E was rejected as the guarantee

`AdminMutationGate` (`AuthService.cs` 24) cannot coordinate two desktop processes that share one database. It stays as an in-process optimization only.

### 11.7 Why F is selected

Hierarchical transaction-owned applocks give a total order, cross-process scope, automatic release, and no schema change. Per-user locks keep login parallel across users. `SERIALIZABLE` remains defense in depth for the recount. Unique constraints remain last barriers for username and role name. The Last Active Admin recount and rejection messages stay in place.

---

## 12. Retry, failure behavior, and `EnableRetryOnFailure`

Current SQL Server configuration does not call `EnableRetryOnFailure` (`PersonnelDbContext.cs` 17–25; `AppComposition.cs` 28–31).

| Condition | Domain result | Retry? |
| --- | --- | --- |
| Applock timeout `-1` | Stable lock-failed message for that operation class. Last-admin text stays `LastActiveAdminLockFailedMessage` (16). Login gets its own retry text. | Bounded retry, then fail closed. |
| Applock `-3` or SQL `1205` | Same retryable lock/transient message. Preserve inner exception. | Bounded retry with jitter. |
| Applock `-2` or `OperationCanceledException` | Rethrow cancel (418–420). | No. |
| Last-admin domain rejection | Existing messages 13–15. | No. |
| Same-entity conflict | New conflict message. | No. |
| Initial-admin table not empty | Existing message 57. | No. |
| Unrelated SQL failure | `AdminMutationSqlFailedMessage` (17) for admin mutations; equivalent generic failure for login. | No, unless retry is enabled later and the strategy classifies the error as transient. |
| Success then commit | Durable. | Never retry after successful commit. |

If `EnableRetryOnFailure` is enabled later, every `BeginTransactionAsync` path must run inside `Database.CreateExecutionStrategy().ExecuteAsync`.

---

## 13. Required behavioral test plan

### 13.1 Offline tests (SQLite `OfflineAuthDbContext`)

These prove process gates, tracker rules, and last-admin recount. They do not prove `sp_getapplock`.

1. Existing last-admin, lock-mapping, and unrelated tracker-isolation tests stay green.
2. Same-entity scenarios P1–P15.
3. Initial-admin scenarios A1–A3.
4. Two-context login versus reset of the same user: final password and lockout fields match one serial order.
5. Two-context login versus deactivation of the same user: final `IsActive` and login outcome match one serial order.
6. Reactivation concurrent with last-admin deactivation still never leaves zero active Admins.
7. Duplicate `CreateUserAsync` username still fails closed.
8. Source-order tests assert the new lock order. They do not replace behavioral tests.
9. Last-admin rejection messages remain exactly the baseline strings 13–15.

### 13.2 Isolated SQL Server integration tests — **NOT RUN** in this task

Use a disposable catalog, never `Personnel`. Required before treating the implementation as production-ready:

1. Live `sp_getapplock` grant `0`/`1`, timeout `-1`, and release on commit and rollback for every new resource.
2. Two processes demote or deactivate the last two Admins. Exactly one succeeds. One active Admin remains.
3. Two processes deactivate the last two Admins. Same assertion.
4. Login concurrent with deactivation of the same user. Final `IsActive` and lockout fields match a serial order.
5. Login concurrent with `AssignRolesAsync` of the same user. Roles and lockout fields match a serial order. `CurrentUser` roles match the re-read.
6. Login concurrent with last-admin recount of a different Admin. Record wait versus deadlock. Invariant holds.
7. Reset password concurrent with login lockout. No lost update.
8. Delete concurrent with display-name update of the same user. No deadlock cycle; one serial outcome.
9. Applock timeout on `LastActiveAdmin` and on `AppUser.{id}`.
10. Deadlock victim retry, then fail closed.
11. Two processes call `CreateInitialAdminAsync` on an empty table.
12. Rollback leaves lockout fields and roles unchanged.
13. Kill a session that holds `LastActiveAdmin`. The waiter proceeds. Uncommitted work is gone.
14. Three-way login + demotion + deactivation of the last two Admins. At least one active Admin remains.

SQL opt-in remains off until that environment is authorized.

### 13.3 What this design commit did not run

- SQL Server, LocalDB, `Personnel`
- Live applocks
- Two OS processes
- WPF `LoginWindow` / `UsersPage`
- `dotnet test` (docs-only change)

---

## 14. Staged implementation steps and rollback plan

Implementation is a later task. This design commit changes no source. Each stage below is a separate future commit so rollback can revert one stage without rewriting history of unrelated work.

### Stage 0 — Design only (this branch)

- Deliverable: this document.
- Rollback: revert the docs commit. No runtime effect.

### Stage 1 — Applock helper and explicit transactions, last-admin path unchanged in meaning

- Add a helper that accepts resource, mode, and timeout, captures `@lockResult`, and throws a classified failure.
- Keep `HR.Auth.LastActiveAdmin` acquisition exactly as strong as baseline.
- Begin explicit transactions on writers that currently rely on implicit `SaveChanges`, still without new resources if needed for a smaller first cut. Prefer adding transactions and the helper together.
- Tests: existing last-admin and lock-mapping tests; source proof that last-admin still takes `LastActiveAdmin` inside `SERIALIZABLE`.
- **Rollback:** revert the stage commit. Baseline last-admin helper remains. No data rewrite. Invariant unchanged.

### Stage 2 — Per-user lock and login re-read

- `LoginAsync`, reset, rename, reactivation, deactivation, delete, and role assignment take `HR.Auth.AppUser.{id}` in order after any higher locks.
- Login re-reads after the lock and writes only lockout columns.
- Tests: offline R01, R05, R09; SQL items 4, 5, 7 when authorized.
- **Rollback:** revert Stage 2 only. Last-admin Stage 1 protection remains. Login returns to baseline lost-update / blocking behavior. No schema to undo. Persisted rows stay valid.

### Stage 3 — Role catalog and create locks

- `RoleCatalog` and `AppUserCreate` as specified.
- Tests: R13, R29, R35.
- **Rollback:** revert Stage 3. Unique constraints still protect username and role name. Last-admin and per-user locks from earlier stages remain if those commits stay.

### Stage 4 — Initial-admin lock

- `HR.Auth.InitialAdmin`, empty re-check, SQLite bootstrap gate.
- Tests: A1–A3; A4–A5 when SQL is authorized.
- **Rollback:** revert Stage 4. Empty-table race returns. Existing users are untouched. Last-admin invariant is unaffected because this path only inserts.

### Stage 5 — Same-entity pending-change rule

- Conflict detection and rebase restore on both borrowed-write helpers.
- Tests: P1–P15.
- **Rollback:** revert Stage 5. Tracker isolation returns to baseline unrelated-only behavior. Database rows written by successful mutations stay written. Callers must again avoid pending writes on the mutation target.

### Stage 6 — Error mapping, timeouts, optional retry wrapping

- Distinct login lock messages; bounded retry for timeout and `1205`.
- Do not enable `EnableRetryOnFailure` until execution-strategy wrapping exists.
- **Rollback:** revert Stage 6. Earlier locks remain. Messages return to the previous mapping.

### Stage 7 — Isolated SQL Server proof

- Run §13.2 on a disposable catalog. Never `Personnel`.
- **Rollback:** no production deploy until this stage passes. If a deployed build fails these tests, roll the application back to the last build that still contains Stage 1 last-admin protection. Do not roll back past Stage 1.

### Rollback rules that apply to every stage

1. Revert application code only. No down-migration is required because the recommended design adds no schema.
2. Never disable `HR.Auth.LastActiveAdmin` or the last-admin recount as part of a rollback of a later stage.
3. Transaction-owned applocks disappear when the process stops; no lock-cleanup script is required.
4. A failed mutation already rolls back its transaction. Rollback of a stage does not need a data-repair script for auth tables.
5. If a stage must be backed out after deploy, restore the previous application binaries and confirm at least one active Admin still exists before allowing further admin mutations.

---

## 15. Explicitly unresolved risks

1. **SQL Server runtime is unproven.** Cross-process applocks, login-versus-admin waits, and initial-admin races remain **NOT RUN**.
2. **This document is unimplemented.** Baseline `92915033` still has the writer gaps in §1 and §9.1.
3. **`EmployeeService.HardDeleteAsync`** (`EmployeeService.cs` 502–596) still sets `AppUser.EmployeeId` null through the FK without auth applocks. It cannot change roles or `IsActive`. It can still block or deadlock with an auth writer of that row.
4. **Direct SQL** can still remove the last active Admin or insert extra users.
5. **Caller-owned non-`SERIALIZABLE` transactions** still weaken the service-owned serializable recount when a borrowed admin mutation joins them.
6. **`EnableRetryOnFailure` remains off.** Enabling it later without an execution strategy would break user-initiated transactions.
7. **C# ordinal `Admin` matching versus SQL collation** can still diverge on non-canonical `Role.Name` values.
8. **`AdminMutationGate` wait has no timeout** at baseline.
9. **Session roles are not refreshed** after a successful self-demotion or after login raced a demotion.
10. **A borrowed caller can still `SaveChangesAsync` a pending delete of an Admin** after parking hid that delete from an unrelated mutation. The last-admin API is not on that save path.
11. **`LastPersonnel.sql`** is named by `LoginWindow.xaml.cs` 30 and `README.md`, but this repository tree contains `HR/DB/DbScript.sql`. Catalog settings cited here come from `DbScript.sql`.
12. **WPF interactive runtime** was not executed.
13. **Manual `Role` rename or delete** remains outside the application.

None of these unresolved items is a reason to weaken the Last Active Admin recount, the last-admin applock, or the fail-closed rejection messages.
