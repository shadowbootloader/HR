# P0-6 tracker isolation — implementation report

| Field | Value |
| --- | --- |
| Task | `TASK-MASTER-P0-6-TRACKER-ISOLATION-003` |
| Repository | `https://github.com/shadowbootloader/HR` |
| Branch | `p0/p0-6-tracker-isolation-003` |
| Exact parent | `3c44a1aba4414793f6623710e841646145e1232f` |
| Baseline parent (verified) | `eb42c4641a7a4ca4f36fddbb59dffb6153057599` |
| Implementation commit | The single commit on this branch whose parent is `3c44a1aba4414793f6623710e841646145e1232f`. Resolve with `git rev-parse HEAD` after checkout. |
| SQL Server / LocalDB / `Personnel` | **NOT RUN**. Not connected. |
| Schema migration | None. |
| Pull request / merge | Not opened. Not merged. |
| Broad locking redesign | **Not implemented.** Part B is design only and awaits approval. |

This report is part of the single implementation commit. `git rev-parse HEAD^` on that commit is exactly `3c44a1aba4414793f6623710e841646145e1232f`.

---

## 1. What changed

### Files changed

- `HR.Core/Services/Auth/AuthService.cs`
- `HR.Tests/LastAdminTrackerIsolationTests.cs` (new)
- `docs/p0/p0-6-tracker-isolation-003/IMPLEMENTATION-REPORT.md` (this report)

Not changed: schema scripts, migrations, Recovery, `FeatureEnabled`, `UsersPage`, `LoginWindow`, SQL opt-in variables, production `PersonnelDbContext` mapping, last-admin recount rules, `sp_getapplock` resource, or process-gate semantics.

---

## 2. Part A — I-4 borrowed-context tracker isolation

### 2.1 Defect

`AuthService` can be constructed with a caller-owned `PersonnelDbContext`. Every write path eventually called `SaveChangesAsync` on that borrowed context. EF Core `SaveChangesAsync` persists **every** tracked `Added`, `Modified`, and `Deleted` entry, not only the entities the auth mutation intended to write.

On a successful admin mutation this flushed unrelated caller-owned pending work to the database and marked those entries `Unchanged`. The caller could no longer save or discard that work independently.

The previous corrections commit restored the tracker only on the **failure** path of `ExecuteAdminSensitiveMutationAsync`. The success path still flushed the borrowed tracker. Non-sensitive borrowed writes (`SetActiveAsync(..., true)`, `UpdateDisplayNameAsync`, `ResetPasswordAsync`, `CreateUserAsync`, `CreateInitialAdminAsync`, `EnsureRolesAsync`, `LoginAsync`) had neither success isolation nor failure restoration.

### 2.2 Correction

Caller-owned pending work is parked before the mutation writes, then restored after a successful save.

Parking rules (`CallerPendingChanges.Park`):

- `Added` entries are detached so `SaveChangesAsync` cannot insert them.
- `Modified` entries are reverted to original values and `Unchanged` so `SaveChangesAsync` cannot update them.
- `Deleted` entries are set `Unchanged` so `SaveChangesAsync` cannot delete them.

The parked snapshot keeps the original entity state, current values, original values, and modified-property flags. After a successful mutation those values and states are put back on the same context. The caller can then `SaveChangesAsync` or discard the pending work.

Failure restoration is unchanged in intent and still uses the pre-mutation `ChangeTrackerSnapshot`:

- Failed `SaveChangesAsync`
- Failed commit
- Rejected last-admin mutation
- Any other exception after parking

On those paths the snapshot restore detaches mutation-only entities and puts caller-owned entries back to their pre-call state, current values, and original values. Dirty admin-mutation entities are not left reusable on the borrowed context.

The last-active-Admin recount still runs after the process gate and, on SQL Server, after the application lock. Demotion, deactivation, and deletion of the last active Admin still throw the existing domain messages.

### 2.3 Transaction ownership

`ExecuteAdminSensitiveMutationAsync` now inspects `db.Database.CurrentTransaction`:

| Caller state | Behavior |
| --- | --- |
| No active transaction | `AuthService` begins `IsolationLevel.Serializable`, takes the SQL Server application lock when the provider is SQL Server, runs the mutation, and commits. |
| Caller already owns a transaction | `AuthService` joins that transaction. It does not begin, commit, roll back, or dispose the caller transaction. The application lock, when used, is still transaction-owned and therefore lives until the caller completes the outer transaction. |

Joining is required for borrowed-context callers that already opened a unit of work. Previously `BeginTransactionAsync` would throw because the connection was already in a transaction.

If the joined caller transaction is not `SERIALIZABLE`, the last-admin recount uses the caller's isolation level. Production `UsersPage` still uses the factory constructor, which creates a fresh context with no ambient transaction, so the service-owned `SERIALIZABLE` path remains the production path.

### 2.4 Paths covered

Protected last-admin mutations, all through `ExecuteAdminSensitiveMutationAsync`:

| Method | File / lines |
| --- | --- |
| `AssignRolesAsync` | `HR.Core/Services/Auth/AuthService.cs` 167–179 |
| `UpdateRolesAndDisplayNameAsync` | `HR.Core/Services/Auth/AuthService.cs` 131–144 |
| `SetActiveAsync(..., false)` | `HR.Core/Services/Auth/AuthService.cs` 104–113 |
| `DeleteUserAsync` | `HR.Core/Services/Auth/AuthService.cs` 146–165 |

Other borrowed-context write paths, through `ExecuteBorrowedContextWriteAsync`:

| Method | File / lines |
| --- | --- |
| `EnsureRolesAsync` | `HR.Core/Services/Auth/AuthService.cs` 50–51 |
| `CreateInitialAdminAsync` | `HR.Core/Services/Auth/AuthService.cs` 53–61 |
| `CreateUserAsync` | `HR.Core/Services/Auth/AuthService.cs` 63–69 |
| `ResetPasswordAsync` | `HR.Core/Services/Auth/AuthService.cs` 71–83 |
| `SetActiveAsync(..., true)` | `HR.Core/Services/Auth/AuthService.cs` 93–102 |
| `UpdateDisplayNameAsync` | `HR.Core/Services/Auth/AuthService.cs` 116–125 |
| `LoginAsync` | `HR.Core/Services/Auth/AuthService.cs` 191–233 |

`HasUsersAsync` and `ListUsersAsync` are reads and do not call `SaveChangesAsync`.

Factory construction still creates and disposes a fresh context per call (`RunAsync`, lines 627–648). Production UI is unchanged.

### 2.5 Behavioral proof

New tests are in `HR.Tests/LastAdminTrackerIsolationTests.cs`. They construct `AuthService` with a borrowed SQLite `OfflineAuthDbContext`, stage unrelated pending work, call the real service, then assert both database state from a second context and `ChangeTracker` state on the borrowed context. They are not source-string assertions.

| Required case | Test |
| --- | --- |
| Successful mutation preserves unrelated `Modified` on every admin write path | `SuccessfulAdminMutation_PreservesUnrelatedPendingModified` (`AssignRoles`, `UpdateRolesAndDisplayName`, `SetActiveFalse`, `SetActiveTrue`, `DeleteUser`, `UpdateDisplayName`, `ResetPassword`, `CreateUser`) |
| Successful protected mutation preserves unrelated `Added` | `SuccessfulProtectedMutation_PreservesUnrelatedPendingAdded` |
| Successful protected mutation preserves unrelated `Deleted` | `SuccessfulProtectedMutation_PreservesUnrelatedPendingDeleted` |
| Failed `SaveChanges` preserves `Added` / `Modified` / `Deleted` | `FailedSaveChanges_PreservesUnrelatedPendingChanges` |
| Failed commit preserves `Added` / `Modified` / `Deleted` | `FailedCommit_PreservesUnrelatedPendingChanges` |
| Rejected last-admin demotion preserves `Added` / `Modified` / `Deleted` | `RejectedLastAdminMutation_PreservesUnrelatedPendingChanges` |
| Caller-owned transaction stays open; pending work is not flushed | `SuccessfulMutation_LeavesCallerOwnedTransactionOpen_AndDoesNotFlushPendingChanges` |
| Service-owned transaction still begins and commits | `SuccessfulMutation_StartsAndCommitsItsOwnTransaction_WhenCallerHasNone` |
| Caller can discard restored pending work | `SuccessfulMutation_LetsCallerDiscardUnrelatedPendingChanges` |
| Failed non-sensitive borrowed write restores tracker | `FailedSaveChanges_OnBorrowedWrite_DoesNotLeaveDirtyAdminEntities` |

Each success and failure case that stages pending work asserts:

1. The unrelated change is **not** in the database after the mutation.
2. The borrowed tracker still holds the original `Added`, `Modified`, or `Deleted` state and the caller's values.
3. A later caller `SaveChangesAsync` persists that pending work.
4. The intended admin mutation **is** persisted on the success path, and is **not** persisted on the failure or rejection path.

Existing last-admin tests, including the earlier shared-context failure tests, still pass. The last-active-Admin invariant is unchanged.

---

## 3. Part B — I-2 architecture investigation (design only)

This section inspects `LoginAsync` and every `AppUser` write path. It does **not** change locking, isolation, or retry behavior. Implementation of this design requires explicit approval.

### 3.1 Inventory of `AppUser` writers

Production writes go through `AuthService`. No other production service inserts, updates, or deletes `AppUser` or `UserRole` rows.

| Writer | File / method / lines | What it writes | Isolation / lock today |
| --- | --- | --- | --- |
| Login success / failure / lockout refresh | `HR.Core/Services/Auth/AuthService.cs` `LoginAsync` 191–233; writes at 209–221; `SaveChangesAsync` 215 and 221 | `FailedAttemptCount`, `LockoutEndUtc`, `LastLoginAt` | Provider default. No process gate. No `sp_getapplock`. Also calls `EnsureRolesCoreAsync` 194 / 235–247. |
| Login policy inputs | `HR.Core/Services/Auth/LoginPolicy.cs` `Evaluate` 18–45 | Decision only | No database access. |
| Initial admin | `AuthService.CreateInitialAdminAsync` 53–61 → `CreateUserCoreAsync` 249–281; insert 274–278 | New active Admin `AppUser` + `UserRole` | Default isolation. Empty-table check 57 is not serialized. |
| Create user | `AuthService.CreateUserAsync` 63–69 → `CreateUserCoreAsync` 249–281 | New `AppUser` + `UserRole` | Default isolation. Username uniqueness is check-then-insert 257–278 plus `UQ_AppUser_Username`. |
| Reset password | `AuthService.ResetPasswordAsync` 71–83 | Password hash/salt/iterations, clears `FailedAttemptCount` and `LockoutEndUtc` | Default isolation. |
| Reactivate | `AuthService.SetActiveAsync(..., true)` 93–102 | `IsActive = true` | Default isolation. Intentionally outside the last-admin gate. |
| Deactivate | `AuthService.SetActiveAsync(..., false)` 104–113 | `IsActive = false` | Process gate, `SERIALIZABLE`, SQL Server `HR.Auth.LastActiveAdmin`. |
| Display name | `AuthService.UpdateDisplayNameAsync` 116–125 | `DisplayName` | Default isolation. |
| Roles + display name | `AuthService.UpdateRolesAndDisplayNameAsync` 131–144 → `ApplyRoleAssignmentAsync` 289–302 | `UserRole` replace and `DisplayName` | Process gate, `SERIALIZABLE`, application lock. |
| Delete user | `AuthService.DeleteUserAsync` 146–165 | Deletes `UserRole` then `AppUser` | Process gate, `SERIALIZABLE`, application lock. |
| Assign roles | `AuthService.AssignRolesAsync` 167–179 → `ApplyRoleAssignmentAsync` 289–302 | `UserRole` replace | Process gate, `SERIALIZABLE`, application lock. |
| Role catalog seed | `AuthService.EnsureRolesCoreAsync` 235–247 | Inserts missing `Role` rows; does not write `AppUser` | Called from login and user creation. |
| UI login / bootstrap | `HR/Pages/LoginWindow.xaml.cs` `SubmitButton_Click` 46–84; `CreateInitialAdminAsync` 60; `LoginAsync` 66 | Calls the service methods above | Factory context per `AuthService`. |
| UI user administration | `HR/Pages/UsersPage.xaml.cs` `DeleteRow_Click` 110, `Create_Click` 133, `SaveChanges_Click` 155, `Reset_Click` 176, `ToggleActive_Click` 197 | Calls delete, create, combined save, reset, set-active | Factory context per click. |
| Employee hard delete | `HR.Core/Services/Data/EmployeeService.cs` `HardDeleteAsync` 502–596; FK `HR.Core/Data/PersonnelDbContext.cs` 729; `HR/DB/DbScript.sql` 2808–2810 | Sets `AppUser.EmployeeId` null | Does not change roles or `IsActive`. Separate factory context and default transaction. |

Test-only `AppUser` writes, not production paths:

- `HR.Tests/LastAdminInvariantTests.cs` 448–450 and `HR.Tests/LastAdminTrackerIsolationTests.cs` 455–457 set `IsActive` on a seed user.
- `HR.Tests/LastAdminTrackerIsolationTests.cs` stages pending `Added` / `Modified` / `Deleted` `AppUser` rows to prove tracker isolation.

`HasUsersAsync` (`AuthService.cs` 48) and `ListUsersAsync` (181–188) read `AppUser` and do not write.

Shipped SQL Server catalog settings that affect these writers:

- `HR/DB/DbScript.sql` 55: `ALLOW_SNAPSHOT_ISOLATION OFF`
- `HR/DB/DbScript.sql` 59: `READ_COMMITTED_SNAPSHOT OFF`

Default reads are locking `READ COMMITTED`. `SERIALIZABLE` admin mutations take range locks. Login and the non-gated writers do not.

Current admin-mutation lock order (`ExecuteAdminSensitiveMutationAsync` 338–368; `AcquireSqlServerAdminMutationLockAsync` 399–416):

1. Process-wide `AdminMutationGate` (`SemaphoreSlim(1,1)`, line 24)
2. `SERIALIZABLE` transaction, unless the caller already owns a transaction
3. SQL Server `sp_getapplock` resource `HR.Auth.LastActiveAdmin`, `Exclusive`, `Transaction` owner, 15 second timeout
4. Last-admin recount and write
5. Commit if `AuthService` owns the transaction

`PersonnelDbContext.OnConfiguring` (`HR.Core/Data/PersonnelDbContext.cs` 17–25) and `HR/Composition/AppComposition.cs` 28–31 call `UseSqlServer` with `UseHierarchyId` only. `EnableRetryOnFailure` is not enabled.

### 3.2 SERIALIZABLE blocking and deadlock scenarios

These scenarios are availability and lost-update risks. They do not by themselves bypass the last-admin invariant if the victim transaction rolls back. None of them were executed on SQL Server in this environment. **NOT RUN.**

**S1. Login updates the same `AppUser` row an admin mutation is reading or writing.**  
Admin deactivation, deletion, role assignment, or combined save loads the target user under `SERIALIZABLE` and holds key-range / update locks until commit. Concurrent `LoginAsync` for that username reads the row, then updates lockout fields (`AuthService.cs` 196–221). With locking `READ COMMITTED`, the login write waits. If the login already holds a lock the admin transaction needs, SQL Server can choose a deadlock victim (`1205`). The victim fails closed; the winner commits.

**S2. Login updates a different `AppUser` that the last-admin recount scans.**  
`CountOtherActiveAdminsAsync` (`AuthService.cs` 329–332) scans active Admin `UserRole` / `AppUser` rows under `SERIALIZABLE`. A concurrent login that updates `LastLoginAt` on another Admin can block behind those range locks or participate in a deadlock cycle with the recount.

**S3. Reset password races login lockout.**  
`ResetPasswordAsync` (`AuthService.cs` 71–83) clears `FailedAttemptCount` and `LockoutEndUtc` with no gate. Concurrent `LoginAsync` can write a stale failure count after the reset, or the reset can clear a lockout that login just stored. Last writer wins. This is a lost-update hazard, not a last-admin bypass.

**S4. Reactivation races last-admin deactivation or deletion.**  
`SetActiveAsync(..., true)` (`AuthService.cs` 93–102) is outside the gate. Concurrent reactivation of a second Admin can make a deactivation succeed or, if the deactivation counted first, reject conservatively. Neither outcome produces zero active Admins. The two transactions can still block or deadlock on `AppUser` / `UserRole`.

**S5. Display-name or password write races a `SERIALIZABLE` delete or role change of the same user.**  
`UpdateDisplayNameAsync` and `ResetPasswordAsync` take row locks at default isolation. `DeleteUserAsync` deletes `UserRole` then `AppUser` under `SERIALIZABLE`. Lock-order inversion between `AppUser` and `UserRole` is possible if one session writes `AppUser` first and the other deletes `UserRole` first.

**S6. User creation races login or admin mutation.**  
`CreateUserCoreAsync` inserts a new `AppUser` (`AuthService.cs` 274–278). Insert locks can block a `SERIALIZABLE` recount that is scanning `AppUser`. Two creations of the same username collide on `UQ_AppUser_Username` (`PersonnelDbContext.cs` 728; `DbScript.sql` 2299–2300). `CreateInitialAdminAsync` can still insert two initial Admins if two processes both observe an empty table (`AuthService.cs` 57). That creates extra Admins; it does not remove the last Admin.

**S7. Employee hard delete races any `AppUser` writer.**  
`HardDeleteAsync` (`EmployeeService.cs` 502–596) deletes the employee; SQL Server sets `AppUser.EmployeeId` null (`DbScript.sql` 2808–2810). A concurrent login or admin write of that user can block on the `AppUser` row. Roles and `IsActive` stay intact.

**S8. Two HR processes.**  
`AdminMutationGate` is process-local. Two desktop processes share one `Personnel` database (`PersonnelConnection` fallback). Cross-process last-admin safety depends on `SERIALIZABLE` plus `sp_getapplock`. Login and the non-gated writers take neither, so S1–S7 apply across processes as well as across threads.

**S9. Caller-owned non-serializable transaction.**  
After this commit, a borrowed-context caller that already opened a default transaction causes the admin mutation to join that transaction. Cross-session `SERIALIZABLE` protection then depends on the caller. Production factory callers do not open an outer transaction.

### 3.3 Shared coordination between login and admin mutations

Recommended coordination, awaiting approval:

1. Keep the last-admin exclusive application lock for mutations that can reduce the active-Admin count: `AssignRolesAsync`, `UpdateRolesAndDisplayNameAsync`, `SetActiveAsync(..., false)`, `DeleteUserAsync`.
2. Add a second, narrower exclusive application lock for every `AppUser` **row write**, including `LoginAsync`, `ResetPasswordAsync`, `UpdateDisplayNameAsync`, `SetActiveAsync(..., true)`, `CreateUserAsync`, and `CreateInitialAdminAsync`.
3. Do **not** put login behind the last-admin exclusive lock. Login cannot reduce the active-Admin count, and serializing every login behind admin maintenance would stall authentication during a 15-second lock wait.
4. Use a per-user resource `HR.Auth.AppUser.{AppUserId:N}` so two logins of different users can proceed together, while two writers of the same user cannot lost-update lockout or password fields.
5. Login does not know `AppUserId` until after the username lookup. The approved sequence should be: read by username, acquire the per-user lock, **re-read** the row, evaluate `LoginPolicy`, write. The re-read closes the gap between the unlocked lookup and the locked write.
6. Creation has no existing `AppUserId`. Use `HR.Auth.AppUserCreate` exclusive for inserts, and keep `UQ_AppUser_Username` as the final uniqueness barrier. `CreateInitialAdminAsync` should take `HR.Auth.InitialAdmin` exclusive, then re-check that `AppUsers` is empty.
7. `EnsureRolesCoreAsync` should take `HR.Auth.RoleCatalog` exclusive before inserting missing role names, because login and create both seed roles.

This keeps last-admin serialization and adds row-writer serialization without forcing every login through the last-admin gate.

### 3.4 Cross-process safety

Process `SemaphoreSlim` instances do not cross process or machine boundaries. Multi-instance SQL Server deployments therefore need database-scoped coordination:

- `sp_getapplock` is database-scoped. The same resource name on two connections to one `Personnel` database serializes those sessions.
- `@LockOwner = N'Transaction'` releases the lock on commit or rollback, including deadlock victim rollback.
- `@LockMode = N'Exclusive'` is required for writers. A shared login lock would still allow two writers of the same row.
- `@LockTimeout` should stay bounded. The current last-admin timeout is 15 seconds (`AuthService.cs` 413). Per-user login locks should use a shorter timeout so a stuck admin mutation cannot freeze authentication for the full admin wait.
- SQLite offline tests cannot prove this. Live two-process SQL Server execution remains **NOT RUN**.

A future web or multi-desktop deployment must not rely on `AdminMutationGate` alone.

### 3.5 Lock ordering, isolation, applock scope, retry

**Recommended lock order** (acquire only the locks the operation needs, always in this order):

1. `HR.Auth.InitialAdmin` — only `CreateInitialAdminAsync`
2. `HR.Auth.RoleCatalog` — only when `EnsureRolesCoreAsync` may insert
3. `HR.Auth.LastActiveAdmin` — only admin-reducing mutations
4. `HR.Auth.AppUserCreate` — only inserts of a new `AppUser`
5. `HR.Auth.AppUser.{AppUserId}` — every update or delete of an existing user, including login
6. Row operations on `Role`, `AppUser`, `UserRole`

Never acquire a lower-numbered lock after a higher-numbered lock. Login must not take `LastActiveAdmin`. Admin-reducing mutations that also write a specific user take `LastActiveAdmin` first, then `AppUser.{id}`.

**Transaction boundaries**

- Every coordinated write runs inside an explicit transaction so `@LockOwner = N'Transaction'` is valid.
- Admin-reducing mutations keep `IsolationLevel.Serializable`.
- Login and other single-row writers can use `ReadCommitted` **after** the per-user exclusive applock is held, because the applock already serializes writers of that row. `SERIALIZABLE` on login would widen range locks and increase S2 deadlocks.
- If a caller already owns a transaction, join it and take applocks inside that transaction. Do not commit the caller transaction. Document that the caller must use a compatible isolation level when the joined work is an admin-reducing mutation.
- Keep application locks transaction-owned. Session-owned locks can leak across pooled connections.

**`sp_getapplock` scope**

- Database scope, constant resource names, no user input concatenated into the batch.
- Capture the integer return code in T-SQL, as the current last-admin batch does (`AuthService.cs` 406–415).
- Map timeout / deadlock-victim / cancel to a stable retryable domain error; keep unrelated SQL failures on a different message, matching the current I-3 mapping.

**Retry and execution strategy**

- Current SQL Server configuration does not enable `EnableRetryOnFailure`, so user-initiated transactions remain legal.
- If retry-on-failure is enabled later, every `BeginTransactionAsync` path, including login after this design, must run inside `Database.CreateExecutionStrategy().ExecuteAsync`. Otherwise EF Core rejects the user transaction.
- Deadlock victim `1205` and applock timeout should retry a small bounded number of times with jitter, then fail closed with the domain message. Do not retry last-admin domain rejections.
- Do not retry after a successful commit.

**Recommended concrete next steps, awaiting approval**

1. Approve or amend the two-level lock design: last-admin exclusive lock plus per-user exclusive `AppUser` lock.
2. Implement login re-read after the per-user lock; keep `LoginPolicy` unchanged.
3. Put `ResetPasswordAsync`, `UpdateDisplayNameAsync`, `SetActiveAsync(..., true)`, create, and initial-admin on the same lock order.
4. Add isolated SQL Server tests, never `Personnel`: login concurrent with deactivation of the same user; two processes demoting the last two Admins; applock timeout; deadlock victim retry; rollback leaving lockout fields unchanged. **NOT RUN** until that environment exists.
5. Only after those tests pass, consider enabling `EnableRetryOnFailure` together with execution-strategy wrapping.
6. Do not implement this locking redesign in code until that approval is given.

---

## 4. Validation

SQL opt-in variables were unset: `HR_TEST_SQL`, `HR_TEST_SQL_OPT_IN`, `HR_TEST_SQL_SERVER_IDENTITY`, and `HR_DI_LIFETIME_SQL_OPT_IN`. No SQL Server, LocalDB, or `Personnel` connection was opened.

### Release build, warnings as errors

```text
dotnet build HR.slnx -c Release -p:EnableWindowsTargeting=true -p:TreatWarningsAsErrors=true
```

Result: Build succeeded. **0 Warning(s). 0 Error(s).** Projects built: `HR.Core`, `HR` (`net10.0-windows` with Windows targeting), `HR.Tests`.

### Full offline suite

```text
dotnet test HR.slnx -c Release --no-build
```

Result: **Failed 0, Passed 333, Skipped 35, Total 368.**

Parent `3c44a1aba4414793f6623710e841646145e1232f` reported Passed 304, Skipped 35, Total 339. This commit adds 29 tests. The 35 skipped tests remain the existing SQL-backed cases.

### Focused LastAdmin tests

```text
dotnet test HR.Tests/HR.Tests.csproj -c Release --no-build --filter FullyQualifiedName~LastAdmin
```

Result: **Failed 0, Passed 53, Skipped 0, Total 53.**

That filter includes `LastAdminInvariantTests`, `LastAdminInvariantSourceTests`, `LastAdminLockMappingTests`, and `LastAdminTrackerIsolationTests`. Parent focused count was 24. This commit adds 29 tracker-isolation tests.

### SQL tests — NOT RUN

The following remain **NOT RUN** in this environment, as required:

- SQL Server cross-process integration tests
- Live `sp_getapplock` acquisition, timeout, and release
- Live SQL Server `SERIALIZABLE` recount-and-write
- Login concurrent with a `SERIALIZABLE` admin mutation
- Two OS processes against one SQL Server database
- `AuthFlowTests.InitialAdmin_Login_Lockout_AndViewerCannotMutate` (skipped; SQL fixture opt-in unset)
- All other `HR_TEST_SQL` / DI lifetime SQL Server cases (35 skipped)

SQLite offline tests exercise tracker parking, restore, borrowed-context success and failure, caller-owned versus service-owned transactions, and the last-admin invariant. They do not execute `sp_getapplock` or SQL Server lock waits.

WPF interactive runtime was not executed.

---

## 5. Schema migration status

No schema migration. No Recovery changes. No `FeatureEnabled` changes.

---

## 6. Remaining risks

- **SQL Server runtime is unproven.** Cross-process last-admin safety, live `sp_getapplock`, and login-versus-admin blocking/deadlock remain **NOT RUN**.
- **Part B locking is unimplemented.** Login and the non-gated `AppUser` writers can still block, deadlock, or lost-update against `SERIALIZABLE` admin mutations. That is an availability and lost-update risk. The last-admin invariant stays intact if the victim rolls back.
- **Caller-owned transactions.** A borrowed caller that joins a non-`SERIALIZABLE` transaction does not get the service-owned serializable recount. Production factory callers do not open an outer transaction.
- **Same-entity pending work.** Isolation is specified for *unrelated* pending entities. If the caller already has pending changes on the same `AppUser` the mutation writes, restore puts the caller values back after the mutation; a later caller `SaveChangesAsync` can overwrite the mutation. Callers should not share pending writes on the mutation target.
- **Parked `Deleted` recount.** A caller-owned pending delete is parked as `Unchanged` for the duration of the mutation, so the last-admin recount sees the still-persisted row. That matches database state, because the delete has not been saved.
- **`CreateInitialAdminAsync` empty-table race** can still insert two initial Admins.
- **Direct SQL** can still remove the last active Admin.
- **`EnableRetryOnFailure`** remains off. Enabling it later without an execution strategy would break user-initiated transactions.
- **WPF UsersPage / LoginWindow runtime** was not executed in this environment.
