# P0-6 concurrency design review 001

| Field | Value |
| --- | --- |
| Task | `TASK-MORGAN-P0-6-CONCURRENCY-DESIGN-REVIEW-001` |
| Repository | `https://github.com/shadowbootloader/HR` |
| Target design commit | `803636dc76a6cc5b3f8e07f5298dd7752ad6a908` |
| Design document | `docs/p0/p0-6-concurrency-design-004/CONCURRENCY-DESIGN.md` |
| Design parent | `1dab08cf7903896947a8060af6e2c5193e2ae3f0` |
| Implementation baseline | `92915033ad5bf699eaaa616f8bfa21f594017a5e` |
| Baseline parent | `3c44a1aba4414793f6623710e841646145e1232f` |
| Review branch parent | `master` at `a246f36e0b40e6f2ba54ddb741b2808ed51f9045` |
| Reviewer | Independent architecture review (read-only) |
| Date | Saturday 19 December 2026 |
| Scope | Hierarchical `sp_getapplock` design versus baseline auth, employee, `PersonnelDbContext`, DI, transaction, FK, and schema facts |
| Source / tests / schema | Not modified |
| SQL Server / LocalDB / Production DB | **NOT RUN**. Not connected. |
| Pull request / merge | Not opened. Not merged. |

Every baseline citation below is from `92915033ad5bf699eaaa616f8bfa21f594017a5e`. Every design citation is from `docs/p0/p0-6-concurrency-design-004/CONCURRENCY-DESIGN.md` at `803636dc76a6cc5b3f8e07f5298dd7752ad6a908`. The design commit is docs-only: `git diff --name-only 92915033 803636d` is exactly that one markdown file. The actual EF context type in this repository is `PersonnelDbContext` (`HR.Core/Data/PersonnelDbContext.cs`). There is no `HrDbContext`. There are no EF migrations; schema facts come from `OnModelCreating` and `HR/DB/DbScript.sql`.

---

## Executive Verdict

**REJECT**

| Severity | Count |
| --- | --- |
| Blocker | 2 |
| Important | 11 |
| Deferred | 8 |

The recommended catalog (transaction-owned `sp_getapplock`, per-user exclusive locks, last-admin lock retained, no schema change) is a coherent direction. It is not implementation-ready. Two blockers break the design’s own correctness claims against the baseline EF Core tracker and against the production `AppUser` writer that the catalog leaves out. Several Important findings show that the written sequences, lock-mode rules, timeout mapping, and borrowed-context rules cannot be implemented as specified without further design decisions.

The Last Active Admin invariant on the current last-admin helper is stronger than the rest of the writer set. This review does not recommend weakening `HR.Auth.LastActiveAdmin`, `SERIALIZABLE` recounts, or the fail-closed rejection messages at `HR.Core/Services/Auth/AuthService.cs` 13–16.

---

## 1. Hierarchical `sp_getapplock` correctness

### 1.1 What the baseline actually does

`AcquireSqlServerAdminMutationLockAsync` (`AuthService.cs` 399–416) is the only production applock:

- Resource `HR.Auth.LastActiveAdmin`
- `@LockMode = N'Exclusive'`
- `@LockOwner = N'Transaction'`
- `@LockTimeout = 15000`
- Any `@lockResult < 0` becomes `THROW 50001`
- Skipped when `!db.Database.IsSqlServer()` (401–402)

The helper runs only after `ExecuteAdminSensitiveMutationAsync` has either begun `SERIALIZABLE` or joined `CurrentTransaction` (348–352). `LastAdminInvariantSourceTests.cs` 22–32 asserts gate → begin → applock → action → commit → release.

SQL Server configuration does not call `EnableRetryOnFailure` (`PersonnelDbContext.cs` 17–25; `HR/Composition/AppComposition.cs` 28–31). Offline last-admin tests use SQLite (`LastAdminInvariantTests.cs` 513; `OfflineAuthDbContext` 606). `HR.Core.csproj` ships only the SQL Server provider; SQLite exists only in `HR.Tests`.

### 1.2 Resource names, modes, owner, timeout

The proposed catalog (`CONCURRENCY-DESIGN.md` 282–291) uses constant names plus `AppUserId` as 32 hex digits. That is compatible with `sp_getapplock`’s 255-character resource limit and keeps usernames out of the resource string.

Modes used are only `Shared` and `Exclusive`. SQL Server also allows `Update`, `IntentShared`, and `IntentExclusive`. The design does not need those modes if every writer lock is Exclusive and catalog readers are Shared. Compatibility is then the simple S/S compatible, X exclusive matrix. The document never states the unused modes or the conversion rules for S→X on the same resource.

`@LockOwner = N'Transaction'` is the correct owner for this WPF + pooled-connection topology (`PersonnelConnection.cs` 12 enables pooling defaults and `MultipleActiveResultSets=True`). Session ownership would leak locks back into the pool. Transaction ownership is valid only while a transaction is open. Baseline login and the other non-gated writers have no `BeginTransactionAsync` (`LoginAsync` 191–233; `ExecuteBorrowedContextWriteAsync` 381–397). The design correctly requires an explicit transaction before any new applock (`CONCURRENCY-DESIGN.md` 120, 320).

`@LockTimeout` 5000 / 15000 is a legal non-negative wait. The design does not specify `@DbPrincipal` (default `public`) or resource-name collation. `DbScript.sql` never sets a database `COLLATE`; `CREATE DATABASE` uses `CATALOG_COLLATION = DATABASE_DEFAULT` (line 10). `sp_getapplock` compares resource names with the database collation. Constant ASCII names plus a single `Guid.ToString("N")` format avoid a practical collision if every caller uses that format. The design should freeze the format (`N`, invariant, lowercase) rather than leave “32 hex digits” open to `D`/`B`/`P` variants.

### 1.3 Return codes versus the baseline capture pattern

Design §3.3 (`CONCURRENCY-DESIGN.md` 231–245) lists distinct treatments for `0`, `1`, `-1`, `-2`, `-3`, and `-999`, then says to keep the baseline pattern `IF @lockResult < 0 THROW 50001`. Those two statements contradict each other. Baseline `THROW 50001` plus `MapAdminMutationLockFailure` (`AuthService.cs` 433–475) collapses timeout, cancel, deadlock victim, and parameter error into `LastActiveAdminLockFailedMessage`. `LastAdminLockMappingTests.cs` 26–41 locks that collapse in for error 50001.

§12 (`CONCURRENCY-DESIGN.md` 986–992) again wants `-1` retryable, `-2` rethrown as cancel, `-3` retried, `-999` classified. Implementation cannot both keep `THROW 50001` for every negative code and honor §3.3 / §12.

Baseline rethrows `OperationCanceledException` (418–420). `AuthService` public methods take no `CancellationToken` (48–191). A cancelled `ExecuteSqlRawAsync` on SQL Server commonly surfaces as `SqlException`, which the current mapper treats as a lock or SQL domain failure, not as cancel.

### 1.4 SQLite / test provider

`IsSqlServer()` skip is mandatory. SQLite has no `sp_getapplock`. Design §8.3 correctly adds a process bootstrap gate for SQLite. Offline tests can prove tracker and last-admin recount behavior. They cannot prove applock grant, timeout, or cross-process release. The design states that limit (`CONCURRENCY-DESIGN.md` 1003–1004, 1038–1044). That part is accurate.

### 1.5 Applock is not a row lock

After `HR.Auth.AppUser.{id}` Exclusive is granted, the design says “one auth writer owns that row” (`CONCURRENCY-DESIGN.md` 250). That is true only among callers that take the same applock. SQL Server row, key, range, and FK locks are independent. `EmployeeService.HardDeleteAsync` and any direct SQL `UPDATE` of `AppUser` proceed without the applock. See §4 and finding I-01.

---

## 2. Lock acquisition order and deadlock cycles

### 2.1 Proposed numeric order

`CONCURRENCY-DESIGN.md` 296–306:

1. `HR.Auth.InitialAdmin`
2. `HR.Auth.RoleCatalog`
3. `HR.Auth.LastActiveAdmin`
4. `HR.Auth.AppUserCreate`
5. `HR.Auth.AppUser.{id}`
6. Engine row / range / table locks from DML

Among cooperating auth writers that always take the subset they need in this order, there is no applock cycle:

| Writer | Applocks in order |
| --- | --- |
| `CreateInitialAdminAsync` | InitialAdmin → RoleCatalog → AppUserCreate |
| `CreateUserAsync` | RoleCatalog → AppUserCreate |
| `EnsureRolesAsync` | RoleCatalog |
| `LoginAsync` | RoleCatalog → AppUser.{id} |
| Admin-reducing mutation | RoleCatalog S → LastActiveAdmin → AppUser.{id} |
| Reset / rename / reactivate | AppUser.{id} |

Login never takes `LastActiveAdmin`. Admin never takes `AppUserCreate`. Reset does not take `RoleCatalog`. Those omissions match the stated hierarchy.

### 2.2 Sequence diagrams that drop required locks

Diagram 5.2 (`CONCURRENCY-DESIGN.md` 428–432) and 5.6 (527–529) show `AssignRolesAsync` taking `LastActiveAdmin` then `AppUser.{id}` and omit `RoleCatalog` Shared. §4.5 step 5 (343) requires `RoleCatalog` Shared first. Diagram 5.5 includes `RoleCatalog` Shared on both login and deactivation (501–506). An implementer following the diagrams can invert RoleCatalog versus LastActiveAdmin relative to login, which already holds RoleCatalog before waiting on `AppUser.{id}`.

Login sequence §4.5 (324–334) and flowchart §6 (689–696) look up the user, then take `AppUser.{id}`. That is required because the resource name is the id, not the username. It is safe only if the post-lock re-read actually refreshes tracker state. See §6 and blocker B-01.

### 2.3 RoleCatalog Shared versus Exclusive

§4.2 says RoleCatalog is Shared if the catalog is already complete and Exclusive if the transaction may insert (`CONCURRENCY-DESIGN.md` 288). D3 claims “No Shared-to-Exclusive upgrade occurs inside one transaction” (870). The login sequence only says “Coordinate RoleCatalog; insert missing roles only under Exclusive catalog lock after re-read” (328). It does not say whether login first takes Shared, reads, releases, then takes Exclusive, or reads unlocked and then takes one mode.

If a transaction holds RoleCatalog Shared and then requests Exclusive on the same resource, SQL Server treats that as a conversion. Two converters deadlock. D3 is an implementation constraint the sequences do not freeze.

`EnsureRolesCoreAsync` (`AuthService.cs` 235–247) computes `nextId = max(RoleId)+1` and inserts. `Role.RoleId` is `ValueGeneratedNever` (`PersonnelDbContext.cs` 715). `UQ_Role_Name` exists (`PersonnelDbContext.cs` 717; `DbScript.sql` 2644–2648). Exclusive catalog lock plus unique name is a valid no-schema serializer. The mode-selection protocol is still incomplete.

### 2.4 Engine locks versus applocks

On shipped SQL Server, snapshot isolation and RCSI are off (`DbScript.sql` 55, 59). Default `READ COMMITTED` login reads take shared locks released after the statement. `SERIALIZABLE` last-admin recount (`CountOtherActiveAdminsAsync` 329–332) holds range locks until commit. Design D2 (868) correctly accepts residual blocking when login of a different Admin waits on those range locks. That is blocking, not an applock cycle.

`SERIALIZABLE` recount versus `CreateUserAsync` insert is likewise blocking: the insert does not take `LastActiveAdmin`, and deactivation does not take `AppUserCreate` (D5, 874). The last-admin invariant can survive that pair. Conservative rejection remains possible.

### 2.5 Proven cycles versus residual engine risk

No applock cycle exists in the cooperating catalog if every writer follows §4.3 and never upgrades RoleCatalog in place.

A concrete engine deadlock cycle between `LoginAsync` and `HardDeleteAsync` is **not** proven: login does not lock `Employee`, and `HardDeleteAsync` does not take auth applocks. The proven defect is a **serialization gap**, not a demonstrated cycle. See §4.

Direct SQL remains outside the catalog (design unresolved risk 4). That is accepted as out of scope for supported APIs.

---

## 3. Login versus administrative mutations

### 3.1 Baseline login

`LoginAsync` (`AuthService.cs` 191–233) runs in `ExecuteBorrowedContextWriteAsync`. It seeds roles, loads the user by trimmed username with roles (196–198), evaluates `LoginPolicy` (200–207), and writes `FailedAttemptCount`, `LockoutEndUtc`, and on success `LastLoginAt` (209–221). There is no explicit transaction, no applock, and no process gate.

`LoginPolicy` (`LoginPolicy.cs` 29–39) returns `Locked` even when the password matches, returns `Inactive` for inactive users, and locks for 15 minutes on the fifth failure. Login cannot change `IsActive` or roles. It can lost-update lockout counters, authenticate from a stale `IsActive = true`, and block or deadlock with a `SERIALIZABLE` admin mutation. Design §2.1 (138–142) states those baseline hazards correctly.

Production login uses a factory `AuthService` (`LoginWindow.xaml.cs` 13–16, 66). Production user administration uses a factory `AuthService` per click (`UsersPage.xaml.cs` 109, 132, 154, 175, 196).

### 3.2 Same-user login versus deactivation / role change / reset / delete

Proposed same-user coordination is: both writers take `HR.Auth.AppUser.{id}` Exclusive, the waiter re-reads, then writes (`CONCURRENCY-DESIGN.md` 171, 183, 209). Login stays off `LastActiveAdmin` (293). That split is the right throughput choice.

The freshness claim fails on the baseline tracker unless re-read means `Reload` or an untracked first lookup. See B-01. With a real refresh:

- Deactivation commits first → login sees `IsActive = false` → `Inactive`.
- Login commits first → deactivation waits, recounts, writes `IsActive = false`.
- Reset versus login serializes password and lockout columns.
- Delete versus login: loser sees a missing row.

Without a real refresh, login can still evaluate the pre-lock snapshot after the applock wait, which is exactly the baseline hazard the design claims to close (R05, R09, 894, 898).

### 3.3 Different-user login versus last-admin recount

Login of Admin B while Admin A is demoted can still wait on `SERIALIZABLE` range locks (D2). The design accepts that wait. Login timeout is 5 seconds; admin timeout stays 15 seconds (882). A long recount can therefore fail a concurrent login closed. That is acceptable if the login error is distinct and retryable. §3.3 / §12 still disagree on how timeout is classified (I-04).

### 3.4 Reactivation, rename, reset

Baseline `SetActiveAsync(..., true)` (93–102), `ResetPasswordAsync` (71–83), and `UpdateDisplayNameAsync` (116–125) use only the borrowed-write helper. Design §4.5 puts them on the per-user lock with `READ COMMITTED` (347–350). That closes B3/B4 lost updates **if** the first tracking load happens after the lock, or if the loaded entity is reloaded. `RequireUserAsync` (317–319) currently loads inside the helper action. The design must keep that first tracking load after the lock, or reload after the lock.

### 3.5 Session snapshot

Successful login builds `CurrentUser` from loaded roles (`ToCurrent` 667–682) and `LoginWindow` stores that snapshot (`LoginWindow.xaml.cs` 73). Design D-7 / unresolved risk 9 correctly leaves session refresh out of scope. A later demotion does not rewrite `AuthSession.Current`. That is a stale-session issue, not a last-admin bypass, provided the demotion itself was legal (`CONCURRENCY-DESIGN.md` 166).

---

## 4. `EmployeeService.HardDeleteAsync` and FK `SET NULL`

### 4.1 Exact FK configuration

| Fact | Evidence |
| --- | --- |
| EF delete behavior | `PersonnelDbContext.cs` 729: `HasOne(e => e.Employee).WithMany().HasForeignKey(e => e.EmployeeId).OnDelete(DeleteBehavior.SetNull)` |
| Database FK | `DbScript.sql` 2808–2810: `FK_AppUser_Employee` … `ON DELETE SET NULL` |
| `AppUser.EmployeeId` | nullable `Guid?` (`AuthEntities.cs` 14; `DbScript.sql` 178) |
| Unique `AppUser.EmployeeId` | **None**. `OnModelCreating` unique `EmployeeId` indexes at 177 and 241 belong to other entities. `DbScript.sql` has no `IX_AppUser_*` besides `PK_AppUser` and `UQ_AppUser_Username`. |
| Multiple users per employee | Allowed |

`HardDeleteAsync` (`EmployeeService.cs` 502–596) enters factory `OperationScope` (504, 913–921), begins a default transaction (507), loads the employee graph **without** `AppUser` (508–534), deletes children, removes the employee (593), `SaveChangesAsync` (594), commits (595). Because linked `AppUser` rows are not tracked, EF Core leaves `SET NULL` to SQL Server. The engine updates every `AppUser` whose `EmployeeId` matches.

Design §1.3 (96) correctly identifies this as the only other production path that changes an `AppUser` column. Roles and `IsActive` stay intact.

### 4.2 Lock graph

`HardDeleteAsync` lock order, simplified:

1. Default transaction (`READ COMMITTED`).
2. Reads and deletes of employee children, departments, documents, assessments.
3. `DELETE Employee` → exclusive lock on the `Employee` row.
4. `FK_AppUser_Employee` `ON DELETE SET NULL` → exclusive lock on each matching `AppUser` row (and the `EmployeeId` lookup path; there is no dedicated `AppUser.EmployeeId` index in `DbScript.sql`).

Proposed login / admin lock order:

1. Auth applocks, including `HR.Auth.AppUser.{id}` when the writer participates.
2. `UPDATE`/`DELETE` of that `AppUser` row.

`HardDeleteAsync` takes no auth applock. Design §4.5 (368) leaves it unchanged in the first implementation. R41 (930) and unresolved risk 3 (1115) record the leftover.

### 4.3 Cycle versus gap

**No applock cycle** exists, because hard delete takes no applock.

**No login–hard-delete engine cycle is proven** from the baseline methods: `LoginAsync` never reads or locks `Employee`. Typical outcome is blocking on the `AppUser` row.

**The serialization gap is proven:**

- Login holds `HR.Auth.AppUser.{U}` and still does not own the row against hard delete.
- Hard delete can `SET NULL` `EmployeeId` while login or reset holds the per-user applock.
- Two `AppUser` rows can share one `EmployeeId`. The follow-up in R41 (“take `AppUser.{id}` … if that user is linked”) is singular and does not define a multi-row lock order.

EF Core default updates only modified properties. Baseline login marks lockout / last-login properties (211–214), so a concurrent `SET NULL` is not rewritten by login’s `SaveChanges`. The remaining production hazards are wait, timeout, and `1205`, plus any future full-row update.

`CreateUserCoreAsync` can set `EmployeeId` after `Employees.AnyAsync` (260, 269). Production `UsersPage.Create_Click` passes `null` (133). A borrowed caller can still insert a link while hard delete runs; the FK check then fails closed if the employee is already gone.

Finding I-01: the catalog does not cover a production `AppUser` writer, while §0 claims a per-user exclusive lock for every existing-row `AppUser` writer (`CONCURRENCY-DESIGN.md` 25).

---

## 5. `InitialAdmin` race

### 5.1 Baseline defect

`CreateInitialAdminAsync` (`AuthService.cs` 53–61) checks `AppUsers.AnyAsync()` and then calls `CreateUserCoreAsync`. The empty check is outside a serializing transaction. `CreateUserCoreAsync` (249–281) may `SaveChanges` once for missing roles (245–246) and again for the user insert (278). `UQ_AppUser_Username` (`PersonnelDbContext.cs` 728; `DbScript.sql` 2299–2303) stops two inserts of the same username. Two different usernames both succeed. Design §8.1 (802–806) states this correctly.

`LoginWindow.PrepareAsync` (`LoginWindow.xaml.cs` 26) uses `HasUsersAsync` only to choose bootstrap UI. That read is advisory. Submit calls `CreateInitialAdminAsync` (60). Two processes can both observe an empty table.

`DbScript.sql` seeds one Admin (1595, 2197–2199, 2271). The race matters for an empty `AppUser` table: tests, a catalog created without that seed, or `EnsureCreated` SQLite.

### 5.2 Proposed lock

§8.3 (`CONCURRENCY-DESIGN.md` 814–822): begin `READ COMMITTED`, `InitialAdmin` Exclusive, RoleCatalog, `AppUserCreate`, re-read emptiness, insert, commit. SQLite uses a process bootstrap gate. `AnyAsync` is a database predicate query, so the post-lock re-check is not defeated by the identity map.

This closes the two-username double insert without a schema change. `UQ_AppUser_Username` remains the same-username barrier.

### 5.3 Remaining bootstrap holes

- `CreateUserAsync` requires `AccessGuard.RequireAdmin` (65). Production UI cannot create a user on an empty table. A borrowed test caller can. R34 acknowledges that.
- `CreateInitialAdminAsync` still delegates to `CreateUserCoreAsync`. The design must wrap both implicit saves in the service-owned transaction. §8.3 says “Insert the Admin through `CreateUserCoreAsync`” and does not say that the inner `EnsureRolesCoreAsync` save must join the outer transaction. Baseline `ExecuteBorrowedContextWriteAsync` begins no transaction (381–397).
- `HasUsersAsync` stays advisory. That is fine if the locked re-check is authoritative.
- Cross-process proof is **NOT RUN** (A4/A5).

The lock granularity (one database-wide Exclusive bootstrap resource) matches the invariant “at most one successful insert into an empty table.”

---

## 6. Same-`AppUser` pending `ChangeTracker` behavior

### 6.1 Baseline at `92915033`

Both write helpers park **every** `Added` / `Modified` / `Deleted` entry:

- Admin path: `ExecuteAdminSensitiveMutationAsync` 341–343, park implementation 523–533, `Park` 589–602
- Borrowed path: `ExecuteBorrowedContextWriteAsync` 383–385

Parking a pending target `AppUser`:

- `Added` → `Detached`
- `Modified` / `Deleted` → original values, `Unchanged`

After a successful mutation, `Restore` (604–623) puts caller current values, original values, state, and modified flags back. A later caller `SaveChangesAsync` can overwrite the mutation or delete the user. Design §7.1 (727–740) describes this defect accurately.

Isolation tests cover unrelated pending entities (`LastAdminTrackerIsolationTests.cs` 36–104). Same-entity overwrite is not covered. Direct test writes of `IsActive` exist (`LastAdminInvariantTests.cs` 446–450; `LastAdminTrackerIsolationTests.cs` 453–457).

Failure restore uses `ChangeTrackerSnapshot` (358–361, 393–395, 496–510).

### 6.2 Proposed same-entity rule

§7.3 fail-closed conflict plus rebase of non-conflicting columns is the right borrowed-context rule. P1–P15 are concrete. Factory production callers have no pending target; the rule protects `AuthService(PersonnelDbContext)` and tests (`CONCURRENCY-DESIGN.md` 776).

### 6.3 EF Core re-read versus identity resolution — Blocker B-01

Login must load by username before it knows `AppUserId` (`AuthService.cs` 196–198). The design then takes `HR.Auth.AppUser.{id}` and “re-reads” the row and roles (`CONCURRENCY-DESIGN.md` 326–333, 410, 536).

On one `PersonnelDbContext`, EF Core identity resolution returns the already tracked `AppUser` / `UserRole` instances and does **not** refresh current values from the committed database row. A second `FirstOrDefaultAsync` / `Include` is not a re-read. `ReloadAsync` or an untracked first lookup plus a tracking load after the lock is required.

The same hole hits any admin path that materializes the target before the per-user lock. Baseline admin mutations load inside the helper **after** the last-admin applock (`RequireUserWithRolesAsync` 106, 138, 156, 174). The design must keep the first tracking load after all locks, or reload.

Until that is specified, these design claims are false on the baseline stack (EF Core 10, `HR.Core.csproj` 16):

- “login re-reads `IsActive = false` and returns Inactive” (183, 517)
- “Login re-reads roles after the lock” (R03, 892)
- “The second re-reads” after reset versus login (D6, 876)
- `CurrentUser` roles match the re-read (1025)

Borrowed contexts make this worse: the caller may already track the target before `LoginAsync` runs.

### 6.4 Park versus conflict-check order

Admin sequence §4.5 checks conflict, then parks (338–340). Login sequence checks conflict after username lookup (326) and never mentions park. Baseline helpers park **before** the action body. If implementation keeps that order, park reverts the target to `Unchanged` and the conflict check misses pending `IsActive` / `DisplayName` / `Deleted`. Conflict detection must run on the caller’s live tracker, before `CallerPendingChanges.Park`.

### 6.5 Stage order

Stage 2 adds login re-read and per-user locks (`CONCURRENCY-DESIGN.md` 1065–1070). Stage 5 adds the same-entity rule (1084–1088). A Stage 2 deployment still restores parked same-entity values after a successful login or admin write. The design’s own P3/P5 hazards remain until Stage 5.

---

## 7. Cross-process correctness

Each HR process has its own `AdminMutationGate` (`AuthService.cs` 24). Two desktop processes sharing one SQL Server database do not share that semaphore. Design §4.7 (378–387) is correct: cross-process safety depends on database-scoped applocks, `SERIALIZABLE` recounts, unique constraints, and transaction rollback.

Production composition registers `AddDbContextFactory<PersonnelDbContext>` (`AppComposition.cs` 15–16) and removes the shared scoped context (17–19). `App.xaml.cs` 34–37 builds that factory once per process. Each factory `AuthService` call creates and disposes a context (`AuthService.cs` 629–633). Connection pooling can reuse sessions. Transaction-owned applocks release on commit/rollback, including deadlock-victim rollback. That is the right owner.

`EnableRetryOnFailure` is off. User-initiated transactions are therefore legal today. If retry is enabled later, every `BeginTransactionAsync` path must run inside `CreateExecutionStrategy().ExecuteAsync` (`CONCURRENCY-DESIGN.md` 997). Design §12 states that.

SQLite offline tests cannot prove two-process SQL Server behavior. Live two-process execution remains **NOT RUN**. That is a verification gap, not a design contradiction.

`CreateInitialAdminAsync` and last-admin mutations need the new / existing applocks to be cross-process safe. Login needs the per-user applock **and** a real re-read (B-01). Hard delete remains outside the cross-process auth catalog (I-01).

---

## 8. Transaction ownership and borrowed contexts

### 8.1 Baseline ownership

| Path | Transaction today | Evidence |
| --- | --- | --- |
| Admin-reducing mutation, no ambient tx | Service begins `SERIALIZABLE`, commits | `AuthService.cs` 348–355 |
| Admin-reducing mutation, ambient tx | Join; no begin/commit/rollback | 348–351; tracker report §2.3 |
| Login and other borrowed writes | Implicit `SaveChanges` transaction only | 381–397, 215, 278 |
| `HardDeleteAsync` | Service-owned default transaction | `EmployeeService.cs` 507, 595 |
| `EmployeeService` factory lifetime | `OperationScope` creates a context per operation | 913–921 |

`AuthService` has no `OperationScope`. Factory `RunAsync` is the production auth lifetime (627–647). Borrowed `AuthService(PersonnelDbContext)` reuses the caller context (30–41, 650–651). Parameterless `AuthService()` owns a `new PersonnelDbContext()` (32–35).

EF Core throws if `BeginTransactionAsync` is called while `CurrentTransaction` is set. Baseline join is required. SQL Server has no true nested transactions.

### 8.2 Design ownership table

§3.6 (`CONCURRENCY-DESIGN.md` 256–263) matches the baseline join rule and correctly notes that a long caller transaction extends applock hold time. Production factory callers open no outer transaction.

Every coordinated write must begin an explicit transaction when the caller has none (320), because `@LockOwner = N'Transaction'` requires an open transaction. Login, reset, create, and bootstrap currently lack that transaction.

### 8.3 Joined isolation

If a borrowed admin mutation joins a caller `READ COMMITTED` transaction, the recount is not `SERIALIZABLE` (348–351; R40; unresolved risk 5). Applocks still serialize cooperating last-admin writers, so the invariant can hold. The design documents the weakening and relies on the production factory path. That is a remaining borrowed-context hole, not a production UI hole.

### 8.4 `OperationScope` interaction

Production `EmployeeService.HardDeleteAsync` and production `AuthService` use separate factory contexts. They meet only in SQL Server. A test or future caller that shares one `PersonnelDbContext` across both services can create an ambient transaction that auth then joins. Hard delete’s default isolation would then become the auth isolation. The design does not specify that mixed-service borrowed case.

Rollback ownership: the service may roll back only a transaction it began. On join, a failed mutation must not roll back the caller transaction. Baseline admin catch restores the tracker and rethrows (358–361); `await using` of a null joined transaction does not dispose the caller transaction. The design must keep that rule when login and the other writers gain explicit transactions.

---

## 9. Timeout, cancellation, and lock failure handling

| Topic | Baseline | Design | Gap |
| --- | --- | --- | --- |
| Last-admin timeout | 15000 ms, `THROW 50001` | Keep 15000; add per-resource `THROW` numbers | Compatible if mapping stays distinct |
| Login timeout | none | 5000 ms | New |
| Negative codes | all `< 0` → 50001 | §3.3 classifies; §3.3 also says keep `< 0 THROW` | I-04 |
| Cancel | rethrow `OperationCanceledException` | `-2` or cancel rethrow | No `CancellationToken` on APIs |
| `1205` / `-3` | not retried as such | bounded retry then fail closed | Needs execution-strategy-safe transactions |
| Last-admin domain reject | messages 13–15, no retry | unchanged | Correct |
| Partial state | failed admin mutation rolls back owned tx and restores tracker | same | Must extend to new login transactions |
| `EnableRetryOnFailure` | off | keep off until strategy wrapping | Correct |

`AdminMutationGate.WaitAsync()` (340) has no timeout (unresolved risk 8). Design keeps the gate as an in-process optimization (278). A stuck admin mutation can block later admin mutations in-process indefinitely. Login does not take the gate, so login is not queued on that semaphore; it queues on the per-user applock instead.

Applock timeout on login must roll back the new login transaction and leave lockout fields unchanged (diagram 5.10). That requires the explicit transaction the baseline login does not have.

---

## 10. Implementation without schema changes

Verified against baseline `92915033`:

| Assumption | Result | Evidence |
| --- | --- | --- |
| `sp_getapplock` needs no table | True | SQL Server built-in; already used at `AuthService.cs` 409–413 |
| Unique username exists | True | `PersonnelDbContext.cs` 728; `DbScript.sql` 2299–2303 |
| Unique role name exists | True | `PersonnelDbContext.cs` 717; `DbScript.sql` 2644–2648 |
| `Role.RoleId` is application-assigned | True | `PersonnelDbContext.cs` 715; `AuthService.cs` 238 |
| No `AppUser` concurrency token / `rowversion` | True | `AuthEntities.cs` 6–23; `PersonnelDbContext.cs` 720–730 |
| `UserRole` cascade delete | True | `PersonnelDbContext.cs` 736; `DbScript.sql` 3356–3358 |
| `AppUser.EmployeeId` `SET NULL` | True | `PersonnelDbContext.cs` 729; `DbScript.sql` 2808–2810 |
| No unique `AppUser.EmployeeId` | True | no such index in model or script |
| Snapshot / RCSI off | True | `DbScript.sql` 55, 59 |
| No EF migrations in tree | True | schema is `DbScript.sql` + `OnModelCreating` |
| Retry not enabled | True | `PersonnelDbContext.cs` 17–25; `AppComposition.cs` 28–31 |

Optimistic `rowversion` is unnecessary for same-row writer serialization if per-user applocks and a real re-read are implemented. Last-admin phantoms still need the existing last-admin applock plus `SERIALIZABLE` recount. Neither requires a schema change.

Hard-delete participation also needs no schema change: `HardDeleteAsync` can take `AppUser.{id}` locks for every linked user before `DELETE Employee`.

**Schema-change feasibility: YES**, with the conditions in the Schema-Change Feasibility Verdict below. The current design text is not sufficient to implement those conditions.

---

## Concrete Contradictions & Findings Table

| ID | Severity | Focus Area | Design Claim vs Baseline / SQL Server Reality | Exact Evidence | Required Resolution |
| --- | --- | --- | --- | --- | --- |
| B-01 | Blocker | 3, 6, 7 | Design: after `AppUser.{id}` is held, login/admin “re-read” and evaluate committed `IsActive`, lockout, password, and roles. Reality: baseline login loads the user before the id is known; EF Core identity resolution returns the tracked instance and ignores committed column/role changes. A second LINQ query is not a re-read. | Design 183, 326–333, 410, 517, 536, 892; `AuthService.cs` 196–198, 627–647; `AuthEntities.cs` 6–22 | Specify untracked id lookup or `ReloadAsync` after the lock, including `UserRole`/`Role`. Forbid evaluating `LoginPolicy` or last-admin target state from a pre-lock tracked instance. |
| B-02 | Blocker | 2, 4, 7 | Design §0: per-user exclusive lock for every existing-row `AppUser` writer. Reality: `HardDeleteAsync` updates `AppUser.EmployeeId` through `FK_AppUser_Employee` `ON DELETE SET NULL` and takes no auth applock. Applock grant does not block that `UPDATE`. | Design 25, 96, 368, 930, 1115; `EmployeeService.cs` 502–596; `PersonnelDbContext.cs` 729; `DbScript.sql` 2808–2810 | Either include hard delete in the first implementation (lock every linked `AppUser.{id}` in a fixed order before `DELETE Employee`) or retract the “every writer” claim and treat residual waits/`1205` as an accepted production hole. |
| I-01 | Important | 4 | R41 follow-up speaks of “that user”. Reality: `AppUser.EmployeeId` is non-unique, so one employee delete can `SET NULL` many users. | `AuthEntities.cs` 14; `PersonnelDbContext.cs` 720–729; `DbScript.sql` 178; no `IX_AppUser` in script | If hard delete joins the catalog, load all linked `AppUserId` values and acquire those applocks in sorted order. |
| I-02 | Important | 1, 2 | D3: no Shared-to-Exclusive RoleCatalog upgrade. Sequences never freeze how completeness is observed or how the mode is chosen. | Design 288, 328, 361–366, 870; `AuthService.cs` 235–247 | Read catalog without a Shared hold, or take Exclusive only when insert is possible. Never convert Shared to Exclusive on the same resource in one transaction. |
| I-03 | Important | 2 | §4.5 requires RoleCatalog Shared on admin-reducing mutations. Diagrams 5.2 and 5.6 omit that lock. | Design 343, 428–432, 527–529 vs 501–506 | Make every sequence and diagram match §4.3. |
| I-04 | Important | 1, 9 | §3.3 classifies `-1`/`-2`/`-3`/`-999`, then says keep `IF @lockResult < 0 THROW 50001`. Baseline mapping collapses every 50001 into one last-admin message. | Design 231–245, 986–992; `AuthService.cs` 406–415, 433–475; `LastAdminLockMappingTests.cs` 26–41 | Capture `@lockResult` in the client or `THROW` distinct numbers per resource and code. Do not collapse cancel and timeout. |
| I-05 | Important | 9 | Design handles `CancellationToken` and applock `-2`. Baseline `AuthService` methods accept no token. SQL cancel often surfaces as `SqlException`, not `OperationCanceledException`. | Design 240, 990; `AuthService.cs` 48–191, 418–420 | Add tokens or define cancel solely from `@lockResult = -2` / SQL cancel classification. |
| I-06 | Important | 6, 8 | Same-entity conflict must see caller pending state. Baseline helpers park every pending entry before the action body. Login sequence never states conflict-before-park. | Design 326, 339–341, 756–765; `AuthService.cs` 341–343, 383–385, 523–533, 589–602 | Run conflict detection on the live tracker before `Park`. Apply that order to login and every borrowed write. |
| I-07 | Important | 6 | Stage 2 ships login/per-user locks before Stage 5 same-entity rules. Park/restore can still overwrite a successful mutation on a later caller save. | Design 1065–1088, 727–740 | Ship same-entity conflict/rebase with or before the first writer that reloads and saves a tracked `AppUser`. |
| I-08 | Important | 8 | Joined caller `READ COMMITTED` still weakens a last-admin recount. Design documents this and relies on factory UI. | Design 318, 929, 1117; `AuthService.cs` 348–351 | Either refuse a joined non-`SERIALIZABLE` last-admin mutation or keep the documented production-only guarantee and a failing/warning test. |
| I-09 | Important | 5, 8 | `CreateInitialAdminAsync` still calls `CreateUserCoreAsync`, which can `SaveChanges` roles and then the user. Baseline borrowed helper opens no transaction. | Design 818–822; `AuthService.cs` 53–61, 235–247, 278, 381–397 | One explicit transaction must cover emptiness re-check, role seed, user insert, and `UserRole` insert. |
| I-10 | Important | 2, 3 | Design §3.4: after the per-user applock, “one auth writer owns that row.” Reality: applocks coordinate only participating sessions. Hard delete and direct SQL still take engine locks on `AppUser`. | Design 250; `EmployeeService.cs` 593–594; `DbScript.sql` 2808–2810 | Restate the ownership claim as “participating auth writers” and list non-participants. |
| I-11 | Important | 8 | Mixed borrowed `OperationScope` / shared `PersonnelDbContext` between `EmployeeService` and `AuthService` is unspecified. Hard delete can open a default transaction that auth then joins. | `EmployeeService.cs` 507, 913–921; `AuthService.cs` 348–351 | Specify join/isolation rules when `CurrentTransaction` was opened by employee hard delete or another service. |
| D-01 | Deferred | 7 | Cross-process applocks, two-process bootstrap, and login-versus-admin waits are unproven. | Design 387, 1016–1035, 1113 | Run §13.2 on a disposable catalog. Never `Personnel`. |
| D-02 | Deferred | 1, 10 | C# ordinal `Admin` matching versus SQL collation can diverge. Script does not pin database collation. | Design 1119; `AppRoles.cs` 5; `AuthService.cs` 306, 327, 332; `DbScript.sql` 10 | Pin or document collation; keep role seed canonical. |
| D-03 | Deferred | 3 | Session roles stay stale after demotion or a raced login. | Design 166, 1121; `LoginWindow.xaml.cs` 73; `AppRoles.cs` 40–44 | Separate session-refresh task. |
| D-04 | Deferred | 2, 10 | Direct SQL can still remove the last Admin or insert users. | Design 1116, 971 | Out of scope for supported APIs. |
| D-05 | Deferred | 10 | `LoginWindow` names `LastPersonnel.sql`; tree contains `DbScript.sql`. | Design 1123; `LoginWindow.xaml.cs` 30 | Align operator docs with the shipped script. |
| D-06 | Deferred | 9 | `EnableRetryOnFailure` remains off. Enabling it without strategy wrapping breaks user transactions. | Design 981–997, 1118; `PersonnelDbContext.cs` 17–25 | Keep off until every explicit transaction is strategy-wrapped. |
| D-07 | Deferred | 9 | `AdminMutationGate.WaitAsync` has no timeout. | Design 1120; `AuthService.cs` 24, 340 | Optional later gate timeout; not required for cross-process safety. |
| D-08 | Deferred | 1 | Resource-name format and database collation for `sp_getapplock` are not frozen. | Design 283; `DbScript.sql` 10 | Freeze `Guid` format `N` and document collation comparison. |

---

## Schema-Change Feasibility Verdict

**Yes. The recommended coordination can be implemented without schema changes**, under these conditions:

1. Keep using SQL Server `sp_getapplock` and the existing unique constraints `UQ_AppUser_Username` and `UQ_Role_Name`. Do not add `rowversion`, triggers, or indexed views for this task.
2. Keep `FK_AppUser_Employee` `ON DELETE SET NULL` and `FK_UserRole_User` `ON DELETE CASCADE` as they are.
3. Do not treat schema stability as proof that the current design text is implementable. B-01 and B-02 must be closed in application code: real EF re-read, and either hard-delete lock participation or an explicit retraction of the every-writer claim.
4. SQLite test providers must continue to skip `sp_getapplock` and use process gates.
5. No migration is required for applock resources, lock modes, timeouts, or tracker rebase.

If those conditions are rejected, the alternative that still avoids schema change is a smaller last-admin-only applock plus accepted login lost-update races. Optimistic concurrency would require a schema change and still would not serialize the last-admin predicate (`CONCURRENCY-DESIGN.md` 948, 964–966).

---

## What the design gets right

- Last-admin resource name, Exclusive mode, Transaction owner, and 15-second timeout match the baseline helper.
- Login stays off `HR.Auth.LastActiveAdmin`, which avoids queueing authentication behind admin maintenance.
- Transaction owner is the correct choice for pooled WPF connections.
- `CreateInitialAdminAsync` needs a database-wide serializer; unique username is not that serializer.
- Baseline same-entity park/restore overwrite is real and correctly described.
- `SERIALIZABLE` plus last-admin applock remains the right last-admin pair; `rowversion` cannot replace a predicate lock.
- Production factory callers open no outer transaction.
- SQL Server proof is correctly marked **NOT RUN**.

Those strengths do not overcome B-01 and B-02.

---

## Review method

- Fetched `803636dc76a6cc5b3f8e07f5298dd7752ad6a908` and `92915033ad5bf699eaaa616f8bfa21f594017a5e`.
- Read the design document in full, plus baseline `AuthService`, `LoginPolicy`, `AppRoles`, `EmployeeService.HardDeleteAsync`, `PersonnelDbContext` auth mappings, `AuthEntities`, `AppComposition`, `LoginWindow`, `UsersPage`, last-admin / tracker tests, and `DbScript.sql` isolation, table, unique, and FK sections.
- Did not modify source, tests, schema, or existing branches other than adding this review file.
- Did not connect to SQL Server, LocalDB, or Production DB.
- Did not open a pull request and did not merge.
